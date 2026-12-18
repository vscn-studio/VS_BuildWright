using Buildwright.Core;
using Buildwright.Api;
using Buildwright.Protocol;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Buildwright.Client;

internal sealed class BuildwrightTracker : IDisposable
{
    private const uint Mask = 0x3ff;
    private readonly ICoreClientAPI capi;
    private readonly BlockSchematic schematic;
    private readonly Int3 anchorOffset;
    private readonly BlockPos origin;
    private readonly int rotation;
    private readonly MirrorAxis mirror;
    private readonly MatchingMode mode;
    private readonly List<(Int3 Position, string? ExpectedCode)> expected = new();
    private readonly List<(Int3 Position, string? ExpectedCode)> expectedFluids = new();
    private readonly List<(Int3 Position, string Code, int Count)> groundMaterials = new();
    private readonly Dictionary<string, ItemStack> materialIcons = new(StringComparer.OrdinalIgnoreCase);
    internal ItemStack? MaterialPreview(string code) => materialIcons.GetValueOrDefault(code);
    internal ItemStack MaterialStack(Block block) =>
        BlockEntityCapture.CreateDisplayStack(capi, block, schematic, ResolveExpectedCode);
    private readonly Dictionary<(int X, int Y, int Z), string> expectedCodesByWorld = new();
    private readonly Dictionary<(int X, int Y, int Z), string> expectedEntities = new();
    private readonly Dictionary<(int X, int Y, int Z), ChiselVoxelData> expectedChisel = new();
    private readonly Dictionary<(int X, int Y, int Z), ChiselVoxelComparer.Snapshot> expectedChiselSnapshots = new();
    private readonly Dictionary<(int X, int Y, int Z), ChiselComparison> chiselComparisons = new();
    private readonly BuildwrightChiselDiffRenderer chiselDiffRenderer;
    private readonly BuildwrightDiffOutlineRenderer diffOutlineRenderer;
    private readonly HashSet<(int X, int Y, int Z)> unavailableCarvings = [];
    private ChiselGuide? guide;
    private ChiselVoxelData? lastSource;
    private ChiselVoxelData? portfolioSource;
    private ChiselPortfolio? portfolio;
    private (int X, int Y, int Z)? lastTarget;
    internal BuildwrightControlHudSnapshot? GuideHint => chiselDiffRenderer.Hint;
    internal bool HasCarvings => expectedChisel.Count > 0;
    internal int LegendMask { get; private set; }
    internal GhostDisplayMode DisplayMode { get; set; }
    internal System.Func<int, int, int, bool>? Clip { get; set; }
    private int visibleLayers = int.MaxValue;
    private readonly Dictionary<(int X, int Y, int Z), (Block Block, IReadOnlyList<BuildwrightCompatPayload> Payloads)> expectedCompat = new();
    private readonly Int3 dimensions;
    private readonly DiffEngine engine = new();
    private readonly IReadOnlyList<MaterialRequirement> requiredMaterials;
    private bool disposed;
    private IEnumerator<Int3>? scanEnumerator;
    private Dictionary<(int X, int Y, int Z), string?>? pendingActual;

    public DiffResult Current { get; private set; } = new();
    public IReadOnlyList<MaterialRequirement> Materials { get; private set; } = Array.Empty<MaterialRequirement>();
    public bool HasScanResult { get; private set; }
    public string BlueprintName { get; }
    internal ChiselVoxelData? ChiselPreview => expectedChisel.Values.FirstOrDefault(data =>
        data.BlockIds.Length > 0 && data.VoxelCuboids.Length > 0);
    public int RecommendedScanIntervalMs
    {
        get
        {
            var interval = expected.Count switch
            {
                <= 4096 => 250,
                <= 16384 => 350,
                <= 65536 => 700,
                <= 262144 => 1500,
                _ => 2500
            };
            if (mode != MatchingMode.Strict) return interval;
            var specialCount = expectedEntities.Count + expectedCompat.Count * 4;
            if (specialCount > 2048 || expectedChisel.Count > 256) return Math.Max(interval, 1200);
            if (specialCount > 512 || expectedChisel.Count > 64) return Math.Max(interval, 750);
            if (specialCount > 128 || expectedChisel.Count > 16) return Math.Max(interval, 500);
            return interval;
        }
    }

    public BuildwrightTracker(ICoreClientAPI capi, BlockSchematic schematic, string blueprintName,
        Int3 anchorOffset, BlockPos origin, int rotation, MirrorAxis mirror, MatchingMode mode,
        IEnumerable<ChiselVoxelData>? chiselData = null, IEnumerable<BlockEntityRecord>? blockEntities = null)
    {
        this.capi = capi;
        this.schematic = schematic;
        BlueprintName = blueprintName;
        this.anchorOffset = anchorOffset;
        this.origin = origin.Copy();
        this.rotation = rotation;
        this.mirror = mirror;
        this.mode = mode;
        chiselDiffRenderer = new BuildwrightChiselDiffRenderer(capi);
        diffOutlineRenderer = new BuildwrightDiffOutlineRenderer(capi);
        dimensions = new Int3(schematic.SizeX, schematic.SizeY, schematic.SizeZ);
        BuildExpected();
        requiredMaterials = MaterialCounter.CountStacks(expected.Concat(expectedFluids).Select(item => (item.ExpectedCode, 1))
            .Concat(groundMaterials.Select(item => ((string?)item.Code, item.Count))), mode);
        foreach (var data in Carvings(chiselData ?? []))
        {
            var world = BlueprintTransforms.CellToWorld(data.Position, anchorOffset,
                new Int3(origin.X, origin.Y, origin.Z), rotation, mirror);
            var resolved = BlockEntityCapture.ResolveChiselBlockIds(capi, schematic, data);
            var transformed = ChiselTransforms.Transform(resolved, rotation, mirror);
            var key = (world.X, world.Y, world.Z);
            expectedChisel[key] = transformed;
            if (transformed.BlockIds.Any(id => id <= 0 || id >= capi.World.Blocks.Count) ||
                data.BlockIds.Any(id => schematic.BlockCodes.TryGetValue(id, out var code) &&
                    capi.World.GetBlock(code) is not { Id: > 0 }))
            {
                unavailableCarvings.Add(key);
                continue;
            }
            if (mode == MatchingMode.Strict) expectedChiselSnapshots[key] = ChiselVoxelComparer.CreateSnapshot(transformed);
        }
        if (blockEntities != null)
        {
            foreach (var record in blockEntities)
            {
                if (record.CompatData.Count == 0) continue;
                var local = record.Position;
                var world = BlueprintTransforms.CellToWorld(local, anchorOffset,
                    new Int3(origin.X, origin.Y, origin.Z), rotation, mirror);
                var packed = RegionCapture.Pack(local.X, local.Y, local.Z);
                if (!schematic.BlockEntities.TryGetValue(packed, out _) || !TryGetBlockAtPacked(packed, out var block)) continue;
                expectedCompat[(world.X, world.Y, world.Z)] = (block, record.CompatData);
            }
        }
        capi.Event.BlockChanged += OnBlockChanged;
        // The first scan is scheduled by the client tick after the HUD and
        // ghost are visible. Large blueprints must not block HUD composition.
    }

    public bool IsComplete => HasScanResult
        && Current.MissingCount == 0 && Current.WrongCount == 0
        && Current.ExtraCount == 0 && Current.UnknownCount == 0;
    public bool IsScanning => scanEnumerator != null;
    public int ScanSliceBudget => mode switch
    {
        MatchingMode.Strict when expectedChisel.Count > 0 || expectedEntities.Count > 0 || expectedCompat.Count > 0 => 512,
        MatchingMode.Strict => 1024,
        MatchingMode.Medium => 2048,
        _ => 4096
    };

    private IEnumerable<Int3> ScanPositions()
    {
        // Small footprints can also check intended air. Keep very large sparse schematics bounded.
        if ((long)dimensions.X * dimensions.Y * dimensions.Z <= 32768)
        {
            var anchor = new Int3(origin.X, origin.Y, origin.Z);
            for (int x = 0; x < dimensions.X; x++)
            for (int y = 0; y < dimensions.Y; y++)
            for (int z = 0; z < dimensions.Z; z++)
                yield return BlueprintTransforms.CellToWorld(new Int3(x, y, z), anchorOffset, anchor, rotation, mirror);
            yield break;
        }
        foreach (var p in expected.Concat(expectedFluids).Select(item => item.Position).DistinctBy(p => (p.X, p.Y, p.Z)))
            yield return p;
    }

    public bool Scan(int budget = 2048)
    {
        if (disposed) return true;
        scanEnumerator ??= ScanPositions().GetEnumerator();
        pendingActual ??= new Dictionary<(int X, int Y, int Z), string?>();
        var processed = 0;
        while (processed++ < Math.Max(256, budget) && scanEnumerator.MoveNext())
        {
            var local = scanEnumerator.Current;
            var world = local;
            var pos = new BlockPos(world.X, world.Y, world.Z, origin.dimension);
            var block = capi.World.BlockAccessor.GetBlock(pos, BlockLayersAccess.Solid);
            pendingActual[(world.X, world.Y, world.Z)] = block == null || block.Id == 0 || BlueprintBlockFilter.IsTransient(block)
                ? null
                : block.Code?.ToString();
        }

        if (scanEnumerator.MoveNext())
        {
            // We advanced once past the budget while checking completion. Keep
            // the current cell for the next slice by rebuilding a small wrapper
            // enumerator that yields it before continuing the original stream.
            var next = scanEnumerator.Current;
            scanEnumerator = Prepend(next, scanEnumerator);
            return false;
        }

        scanEnumerator.Dispose();
        scanEnumerator = null;
        var actual = pendingActual;
        pendingActual = null;
        Current = engine.Compare(expected, actual, mode);
        CompareFluids();
        CompareSpecialData();
        RefreshMaterials();
        RefreshHighlights();
        HasScanResult = true;
        return true;
    }

    private static IEnumerator<Int3> Prepend(Int3 first, IEnumerator<Int3> rest)
    {
        yield return first;
        while (rest.MoveNext()) yield return rest.Current;
        rest.Dispose();
    }

    public string ToPlainText()
    {
        var current = Current;
        return $"Buildwright: {BlueprintName}\n" +
            $"Progress: {current.Progress:P0} ({current.MatchedCount}/{current.ExpectedCount})\n" +
            $"Missing: {current.MissingCount}  Wrong: {current.WrongCount}  Extra: {current.ExtraCount}";
    }

    private void BuildExpected()
    {
        for (var i = 0; i < schematic.Indices.Count && i < schematic.BlockIds.Count; i++)
        {
            if (!schematic.BlockCodes.TryGetValue(schematic.BlockIds[i], out var code)) continue;
            var packed = schematic.Indices[i];
            var local = new Int3((int)(packed & Mask), (int)((packed >> 20) & Mask), (int)((packed >> 10) & Mask));
            var block = capi.World.GetBlock(code);
            if (BlueprintBlockFilter.IsTransient(block)) continue;
            var world = BlueprintTransforms.CellToWorld(local, anchorOffset,
                new Int3(origin.X, origin.Y, origin.Z), rotation, mirror);
            var expectedCode = ResolveExpectedCode(code);
            if (code.Domain == "game" && code.Path == "groundstorage" &&
                schematic.BlockEntities.TryGetValue(packed, out var storage))
            {
                foreach (var (_, stack, storedCode) in BlockEntityCapture.StoredStacks(schematic, BlockEntityCapture.Decode(storage)))
                {
                    string key = storedCode.ToString();
                    groundMaterials.Add((world, key, stack.StackSize));
                    // Keep attributes such as Toolsmith's modular parts on the display stack.
                    if (materialIcons.ContainsKey(key)) continue;
                    CollectibleObject? collectible = stack.Class == EnumItemClass.Item
                        ? capi.World.GetItem(storedCode) : capi.World.GetBlock(storedCode);
                    if (collectible is { Id: > 0, IsMissing: false })
                        materialIcons[key] = new ItemStack(collectible) { Attributes = stack.Attributes.Clone() };
                }
            }
            if (BlockEntityCapture.IsChiseledChest(code) && !materialIcons.ContainsKey(expectedCode)
                && schematic.BlockEntities.TryGetValue(packed, out var payload)
                && BlockEntityCapture.ReadChestCover(code, BlockEntityCapture.Decode(payload)) is { } cover
                && capi.World.GetBlock(new AssetLocation("game:chiseledblock")) is { Id: > 0 } micro)
            {
                var stack = new ItemStack(micro);
                MaterialIcon.ApplyChiselPreview(stack, BlockEntityCapture.ResolveChiselBlockIds(capi, schematic, cover));
                materialIcons[expectedCode] = stack;
            }
            if (block?.ForFluidsLayer == true) expectedFluids.Add((world, expectedCode));
            else
            {
                expected.Add((world, expectedCode));
                expectedCodesByWorld[(world.X, world.Y, world.Z)] = expectedCode;
            }
        }
        foreach (var entity in schematic.BlockEntities)
        {
            var local = new Int3((int)(entity.Key & Mask), (int)((entity.Key >> 20) & Mask), (int)((entity.Key >> 10) & Mask));
            var world = BlueprintTransforms.CellToWorld(local, anchorOffset, new Int3(origin.X, origin.Y, origin.Z), rotation, mirror);
            expectedEntities[(world.X, world.Y, world.Z)] = BlockEntityCapture.TransformPayload(capi, schematic, entity.Key,
                entity.Value, rotation, mirror);
        }
    }

    private IEnumerable<ChiselVoxelData> Carvings(IEnumerable<ChiselVoxelData> saved)
    {
        var seen = new HashSet<uint>();
        foreach (var data in saved)
        {
            seen.Add(RegionCapture.Pack(data.Position.X, data.Position.Y, data.Position.Z));
            yield return data;
        }
        foreach (var (packed, payload) in schematic.BlockEntities)
        {
            if (seen.Contains(packed)) continue;
            ChiselVoxelData? data;
            try { data = BlueprintItemModelExport.ReadChisel(payload, RegionCapture.Unpack(packed)); }
            catch (InvalidDataException) { continue; }
            if (data != null) yield return data;
        }
    }

    internal bool PrepareChiselGuide(int layers)
    {
        if (visibleLayers != layers)
        {
            visibleLayers = layers;
            if (HasScanResult) RefreshHighlights();
        }
        bool focused = TryFocus();
        diffOutlineRenderer.Hidden = focused;
        if (!focused) chiselDiffRenderer.ClearFocus();
        return focused;
    }

    internal ChiselVoxelData? CarvingAt(BlockPos? pos, int layers)
    {
        if (pos == null || pos.dimension != origin.dimension ||
            !expectedChisel.TryGetValue((pos.X, pos.Y, pos.Z), out var target)) return null;
        var local = target.Position;
        return local.Y < layers && Clip?.Invoke(local.X, local.Y, local.Z) != false ? target : null;
    }

    internal ChiselPortfolio? PortfolioFor(BlockPos pos, ChiselVoxelData target)
    {
        if (unavailableCarvings.Contains((pos.X, pos.Y, pos.Z))) return null;
        if (portfolioSource != target)
        {
            portfolio = ChiselPortfolio.Create(target, capi.World);
            portfolioSource = target;
        }
        return portfolio;
    }

    private bool TryFocus()
    {
        if (disposed || !HasCarvings || capi.World.Player is not { } player ||
            player.CurrentBlockSelection is not { Position: { } pos, Face: not null, HitPosition: not null } selection ||
            pos.dimension != origin.dimension) return false;
        if (unavailableCarvings.Contains((pos.X, pos.Y, pos.Z)) || CarvingAt(pos, visibleLayers) is not { } target ||
            ChiselBrush.Active(player, selection) is not { } brush) return false;
        var accessor = capi.World.BlockAccessor;
        var micro = accessor.GetBlockEntity(pos) as BlockEntityMicroBlock;
        if (micro == null && accessor.GetBlock(pos) is not { Id: > 0 }) return false;
        if (GuideFor(pos, target, micro) is not { } current) return false;
        Cuboidf? box = null;
        if (brush is { Paint: false, Size: > 0 } && micro is BlockEntityChisel chisel && chisel.DetailingMode)
        {
            var boxes = chisel.GetSelectionBoxes(accessor, pos, player);
            if (boxes != null && (uint)selection.SelectionBoxIndex < boxes.Length) box = boxes[selection.SelectionBoxIndex];
        }
        chiselDiffRenderer.Focus(selection, current, brush, brush.Target(selection, box));
        return true;
    }

    internal ChiselGuide? GuideFor(BlockPos pos, ChiselVoxelData target, BlockEntityMicroBlock? micro)
    {
        var key = (pos.X, pos.Y, pos.Z);
        // A chisel can mutate its block entity without replacing the block or raising BlockChanged.
        bool unchanged = lastTarget == key && lastSource != null && micro?.VoxelCuboids != null &&
            micro.BlockIds != null && lastSource.BlockIds.AsSpan().SequenceEqual(micro.BlockIds) &&
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(micro.VoxelCuboids).SequenceEqual(lastSource.VoxelCuboids);
        if (!unchanged)
        {
            var source = micro == null ? CaptureWholeBlock(pos) :
                BlockEntityCapture.TryCaptureChisel(micro, target.Position, false);
            if (source == null) return null;
            if (lastTarget != key || lastSource == null || !lastSource.BlockIds.SequenceEqual(source.BlockIds)
                || !lastSource.VoxelCuboids.SequenceEqual(source.VoxelCuboids))
            {
                var live = ChiselVoxelComparer.CreateSnapshot(source);
                if (mode != MatchingMode.Strict && !expectedChiselSnapshots.ContainsKey(key))
                {
                    expectedChiselSnapshots.Clear();
                    expectedChiselSnapshots[key] = ChiselVoxelComparer.CreateSnapshot(target);
                }
                if (!expectedChiselSnapshots.TryGetValue(key, out var wanted)) return null;
                if (!live.IsValid || !wanted.IsValid) return null;
                guide = new ChiselGuide(wanted, live);
                lastTarget = key;
                lastSource = source;
                chiselComparisons.Remove(key);
            }
        }
        return guide;
    }

    private void CompareSpecialData()
    {
        if (mode != MatchingMode.Strict) return;
        foreach (var pair in expectedEntities)
        {
            // Chiseled entities use the cached semantic voxel comparison below.
            if (expectedChisel.ContainsKey(pair.Key)) continue;
            var pos = new BlockPos(pair.Key.X, pair.Key.Y, pair.Key.Z, origin.dimension);
            var entity = capi.World.BlockAccessor.GetBlockEntity(pos);
            if (entity == null)
            {
                MarkSpecialWrong(new Int3(pair.Key.X, pair.Key.Y, pair.Key.Z), "Missing BlockEntity data");
                continue;
            }
            var tree = new Vintagestory.API.Datastructures.TreeAttribute();
            try
            {
                entity.ToTreeAttributes(tree);
                var expectedTree = BlockEntityCapture.Decode(pair.Value);
                if (expectedTree == null)
                {
                    MarkUnknown(new Int3(pair.Key.X, pair.Key.Y, pair.Key.Z), "BlockEntity comparison unavailable");
                    continue;
                }
                var hasSupportBeams = SupportBeamDataComparer.TryCompare(capi, schematic,
                    expectedTree, tree, out var supportBeamsMatch);
                var ignoredEntityMetadata = hasSupportBeams
                    ? new[] { "beams", "posx", "posy", "posz" }
                    : new[] { "posx", "posy", "posz" };
                if ((hasSupportBeams && !supportBeamsMatch)
                    || !expectedTree.Equals(capi.World, tree, ignoredEntityMetadata))
                {
                    MarkSpecialWrong(new Int3(pair.Key.X, pair.Key.Y, pair.Key.Z), "BlockEntity data differs");
                }
            }
            catch
            {
                MarkUnknown(new Int3(pair.Key.X, pair.Key.Y, pair.Key.Z), "BlockEntity comparison unavailable");
            }
        }
        foreach (var pair in expectedCompat)
        {
            var pos = new BlockPos(pair.Key.X, pair.Key.Y, pair.Key.Z, origin.dimension);
            var actual = capi.World.BlockAccessor.GetBlockEntity(pos);
            foreach (var payload in pair.Value.Payloads)
            {
                var comparison = BuildwrightCompatApi.Compare(capi, pair.Value.Block, actual, payload,
                    new TransformState(new Int3(origin.X, origin.Y, origin.Z), rotation, mirror));
                if (comparison == BuildwrightCompatComparison.Match || comparison == BuildwrightCompatComparison.NotHandled) continue;
                if (comparison == BuildwrightCompatComparison.Unknown)
                    MarkUnknown(new Int3(pair.Key.X, pair.Key.Y, pair.Key.Z), "Compatibility comparison unavailable");
                else MarkSpecialWrong(new Int3(pair.Key.X, pair.Key.Y, pair.Key.Z), "Compatibility data differs");
                break;
            }
        }
        foreach (var pair in expectedChisel)
        {
            // Missing and incorrect block types already have their own marks.
            if (!Current.MatchedPositions.Contains(pair.Key)) continue;
            var location = new Int3(pair.Key.X, pair.Key.Y, pair.Key.Z);
            if (!expectedChiselSnapshots.TryGetValue(pair.Key, out var wanted) || !wanted.IsValid)
            {
                MarkUnknown(location, "Chisel comparison unavailable");
                continue;
            }
            var pos = new BlockPos(pair.Key.X, pair.Key.Y, pair.Key.Z, origin.dimension);
            var entity = capi.World.BlockAccessor.GetBlockEntity(pos);
            if (!chiselComparisons.TryGetValue(pair.Key, out var comparison) ||
                entity is not BlockEntityMicroBlock micro || !comparison.Unchanged(micro))
            {
                var actual = entity == null ? null : BlockEntityCapture.TryCaptureChisel(entity, pair.Value.Position, false);
                if (actual == null)
                {
                    MarkUnknown(location, "Chisel comparison unavailable");
                    continue;
                }
                bool same = ChiselVoxelComparer.HasSameVoxelMaterials(wanted, actual);
                comparison = new ChiselComparison(actual, !same, same && BlockEntityCapture.ChiselMetadataEquals(pair.Value, actual));
                chiselComparisons[pair.Key] = comparison;
            }

            if (!comparison.Matches)
                MarkSpecialWrong(new Int3(pair.Key.X, pair.Key.Y, pair.Key.Z),
                    comparison.HasVoxelDifferences ? "Chisel voxel data differs" : "Chisel metadata differs");
        }
    }

    private void OnBlockChanged(BlockPos position, Block oldBlock)
    {
        chiselComparisons.Remove((position.X, position.Y, position.Z));
    }

    private ChiselVoxelData CaptureWholeBlock(BlockPos pos)
    {
        var block = capi.World.BlockAccessor.GetBlock(pos, BlockLayersAccess.Solid);
        if (block == null || block.Id == 0 || block is BlockMicroBlock || BlueprintBlockFilter.IsTransient(block))
            return new ChiselVoxelData();
        return new ChiselVoxelData
        {
            BlockIds = new[] { block.Id },
            VoxelCuboids = new[] { 0x00fff000u }
        };
    }

    private void CompareFluids()
    {
        if (expectedFluids.Count == 0) return;
        foreach (var item in expectedFluids)
        {
            var world = item.Position;
            var pos = new BlockPos(world.X, world.Y, world.Z, origin.dimension);
            var actual = capi.World.BlockAccessor.GetBlock(pos, BlockLayersAccess.Fluid);
            var result = engine.Compare(new[] { (new Int3(world.X, world.Y, world.Z), item.ExpectedCode) },
                new Dictionary<(int X, int Y, int Z), string?>
                {
                    [(world.X, world.Y, world.Z)] = actual == null || actual.Id == 0 ? null : actual.Code?.ToString()
                }, mode);
            Current.ExpectedCount += result.ExpectedCount;
            Current.MatchedCount += result.MatchedCount;
            Current.MissingCount += result.MissingCount;
            Current.WrongCount += result.WrongCount;
            Current.ExtraCount += result.ExtraCount;
            Current.UnknownCount += result.UnknownCount;
            Current.Cells.AddRange(result.Cells);
            Current.MatchedPositions.UnionWith(result.MatchedPositions);
            foreach (var pair in result.MatchedByExpectedCode)
                Current.MatchedByExpectedCode[pair.Key] = Current.MatchedByExpectedCode.GetValueOrDefault(pair.Key) + pair.Value;
        }

        if ((long)dimensions.X * dimensions.Y * dimensions.Z > 32768)
        {
            // Extra-fluid detection over a huge sparse volume is deferred;
            // expected fluid cells above are still checked immediately.
            return;
        }

        var expectedFluidPositions = expectedFluids
            .Select(item => (item.Position.X, item.Position.Y, item.Position.Z))
            .ToHashSet();
        foreach (var local in BlueprintTransforms.EnumerateBox(dimensions))
        {
            var world = BlueprintTransforms.CellToWorld(local, anchorOffset,
                new Int3(origin.X, origin.Y, origin.Z), rotation, mirror);
            if (expectedFluidPositions.Contains((world.X, world.Y, world.Z))) continue;
            var fluid = capi.World.BlockAccessor.GetBlock(new BlockPos(world.X, world.Y, world.Z, origin.dimension), BlockLayersAccess.Fluid);
            if (fluid == null || fluid.Id == 0) continue;
            Current.ExtraCount++;
            Current.Cells.Add(new DiffCell
            {
                Position = new Int3(world.X, world.Y, world.Z),
                ActualCode = fluid.Code?.ToString(),
                Kind = DiffKind.Extra,
                Detail = "Extra fluid"
            });
        }
    }

    private string ResolveExpectedCode(AssetLocation code)
    {
        var block = capi.World.GetBlock(code);
        if (block == null) return code.ToString();
        try
        {
            block = BlueprintOrientation.ResolveBlock(capi.World, block, rotation, SupportBeamDataComparer.MirrorToAxis(mirror));
            return block.Code?.ToString() ?? code.ToString();
        }
        catch
        {
            return code.ToString();
        }
    }

    private bool TryGetBlockAtPacked(uint packed, out Block block)
    {
        block = null!;
        var index = schematic.Indices.IndexOf(packed);
        if (index < 0 || index >= schematic.BlockIds.Count
            || !schematic.BlockCodes.TryGetValue(schematic.BlockIds[index], out var code)) return false;
        block = capi.World.GetBlock(code)!;
        return block != null;
    }

    private void MarkSpecialWrong(Int3 position, string detail)
    {
        var alreadyWrong = Current.Cells.Any(cell => cell.Kind is (DiffKind.Wrong or DiffKind.Missing or DiffKind.Unknown)
            && cell.Position.X == position.X && cell.Position.Y == position.Y && cell.Position.Z == position.Z);
        if (alreadyWrong) return;
        RemoveMatched(position);
        Current.WrongCount++;
        Current.Cells.Add(new DiffCell { Position = position, Kind = DiffKind.Wrong, Detail = detail });
    }

    private void MarkUnknown(Int3 position, string detail)
    {
        var alreadyUnknown = Current.Cells.Any(cell => cell.Kind == DiffKind.Unknown
            && cell.Position.X == position.X && cell.Position.Y == position.Y && cell.Position.Z == position.Z);
        if (alreadyUnknown) return;
        RemoveMatched(position);
        Current.UnknownCount++;
        Current.Cells.Add(new DiffCell { Position = position, Kind = DiffKind.Unknown, Detail = detail });
    }

    private void RefreshMaterials()
    {
        var rows = requiredMaterials.Select(row => new MaterialRequirement
        {
            Code = row.Code,
            DisplayCode = row.DisplayCode,
            Required = row.Required
        }).ToList();
        var completedByCode = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var match in Current.MatchedByExpectedCode)
        {
            var key = MaterialCounter.Key(match.Key, mode);
            completedByCode[key] = completedByCode.GetValueOrDefault(key) + match.Value;
        }
        foreach (var (position, code, count) in groundMaterials)
        {
            if (!Current.MatchedPositions.Contains((position.X, position.Y, position.Z))) continue;
            var key = MaterialCounter.Key(code, mode);
            completedByCode[key] = (int)Math.Min(int.MaxValue, (long)completedByCode.GetValueOrDefault(key) + count);
        }
        var available = new List<(string Code, int Count)>();
        var manager = capi.World.Player?.InventoryManager;
        if (manager != null)
        {
            var inventories = new[]
            {
                manager.GetHotbarInventory(),
                manager.GetOwnInventory(Vintagestory.API.Config.GlobalConstants.backpackInvClassName)
            }.Where(inventory => inventory != null).Distinct();
            foreach (var inventory in inventories)
            foreach (var slot in inventory)
            {
                var code = slot.Itemstack?.Collectible?.Code?.ToString();
                if (!string.IsNullOrWhiteSpace(code)) available.Add((code, slot.StackSize));
            }
        }
        MaterialCounter.MergeInventory(available, rows, mode);
        foreach (var row in rows) row.Completed = Math.Min(row.Required, completedByCode.GetValueOrDefault(row.Code));
        Materials = rows;
    }

    private void RemoveMatched(Int3 position)
    {
        var key = (position.X, position.Y, position.Z);
        if (!Current.MatchedPositions.Remove(key)) return;
        Current.MatchedCount = Math.Max(0, Current.MatchedCount - 1);
        if (!expectedCodesByWorld.TryGetValue(key, out var expectedCode)) return;
        var matches = Current.MatchedByExpectedCode.GetValueOrDefault(expectedCode);
        if (matches <= 1) Current.MatchedByExpectedCode.Remove(expectedCode);
        else Current.MatchedByExpectedCode[expectedCode] = matches - 1;
    }

    private void RefreshHighlights()
    {
        var marks = new List<DiffMark>();
        int mask = 0;
        var anchor = new Int3(origin.X, origin.Y, origin.Z);
        var camera = capi.World.Player?.Entity?.CameraPos;
        foreach (var cell in Current.Cells)
        {
            var p = cell.Position;
            // Keep the full projection and counts, but limit the dense overlay on large builds.
            if (Current.Cells.Count > 8192 && camera != null &&
                (Math.Abs(p.X - camera.X) > 24 || Math.Abs(p.Y - camera.Y) > 24 || Math.Abs(p.Z - camera.Z) > 24))
                continue;
            if ((mirror == MirrorAxis.Y ? origin.Y - p.Y : p.Y - origin.Y) + anchorOffset.Y >= visibleLayers) continue;
            if (Clip != null)
            {
                var local = BlueprintTransforms.WorldToCell(p, anchorOffset, anchor, rotation, mirror);
                if (!Clip(local.X, local.Y, local.Z)) continue;
            }
            var kind = DiffMark.Classify(cell, mode);
            if (DisplayMode == GhostDisplayMode.Missing && kind != MarkKind.Missing ||
                DisplayMode == GhostDisplayMode.Wrong && kind == MarkKind.Missing) continue;
            mask |= 1 << (int)kind;
            marks.Add(new(p.X, p.Y, p.Z, kind));
        }
        LegendMask = mask;
        diffOutlineRenderer.SetBlocks(marks, origin.dimension);
    }

    public void Dispose()
    {
        disposed = true;
        scanEnumerator?.Dispose();
        scanEnumerator = null;
        pendingActual = null;
        chiselDiffRenderer.Dispose();
        diffOutlineRenderer.Dispose();
        capi.Event.BlockChanged -= OnBlockChanged;
    }

    private sealed record ChiselComparison(ChiselVoxelData Source, bool HasVoxelDifferences, bool Matches)
    {
        internal bool Unchanged(BlockEntityMicroBlock micro) =>
            Source.DecorRotations == micro.DecorRotations && Source.Rotation == BlockEntityCapture.ReadRotation(micro)
            && Source.DecorIds.AsSpan().SequenceEqual(micro.DecorIds)
            && Source.BlockIds.AsSpan().SequenceEqual(micro.BlockIds)
            && System.Runtime.InteropServices.CollectionsMarshal.AsSpan(micro.VoxelCuboids).SequenceEqual(Source.VoxelCuboids);
    }
}
