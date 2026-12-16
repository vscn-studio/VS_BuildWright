using System.Reflection;
using System.IO;
using Buildwright.Core;
using Buildwright.Api;
using Buildwright.Protocol;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Buildwright.Client;

internal static class BlockEntityCapture
{
    private static readonly Vec3f BlockCenter = new(0.5f, 0.5f, 0.5f);
    private static readonly FieldInfo? MicroBlockRotationField = typeof(BlockEntityMicroBlock)
        .GetField("rotationY", BindingFlags.Instance | BindingFlags.NonPublic);

    public static BlockEntityRecord? CaptureRecord(BlockEntity entity, Int3 position, BlockSchematic schematic)
    {
        try
        {
            var tree = new TreeAttribute();
            entity.ToTreeAttributes(tree);
            var payload = Encode(tree);
            return new BlockEntityRecord
            {
                Position = position,
                EntityClass = entity.GetType().FullName,
                TreeAscii85 = payload,
                Orientation = tree.GetString("meshAngle", null)
            };
        }
        catch { return null; }
    }

    public static ChiselVoxelData? TryCaptureChisel(BlockEntity entity, Int3 position,
        bool includeOriginalVoxelCuboids = true)
    {
        if (entity is BlockEntityMicroBlock microBlock)
        {
            return new ChiselVoxelData
            {
                Position = position,
                BlockIds = microBlock.BlockIds?.ToArray() ?? Array.Empty<int>(),
                VoxelCuboids = microBlock.VoxelCuboids?.ToArray() ?? Array.Empty<uint>(),
                OriginalVoxelCuboids = includeOriginalVoxelCuboids
                    ? microBlock.OriginalVoxelCuboids?.ToArray() ?? Array.Empty<uint>()
                    : Array.Empty<uint>(),
                DecorIds = microBlock.DecorIds?.ToArray(),
                DecorRotations = microBlock.DecorRotations,
                Rotation = ReadRotation(entity)
            };
        }

        var type = entity.GetType();
        if (!type.Name.Contains("MicroBlock", StringComparison.OrdinalIgnoreCase)
            && !type.Name.Contains("Chisel", StringComparison.OrdinalIgnoreCase)) return null;

        try
        {
            var blockIds = ReadIntArray(type, entity, "BlockIds") ?? Array.Empty<int>();
            var cuboids = ReadUIntList(type, entity, "VoxelCuboids") ?? Array.Empty<uint>();
            if (blockIds.Length == 0 && cuboids.Length == 0) return null;
            return new ChiselVoxelData
            {
                Position = position,
                BlockIds = blockIds,
                VoxelCuboids = cuboids,
                OriginalVoxelCuboids = includeOriginalVoxelCuboids
                    ? ReadUIntArray(type, entity, "OriginalVoxelCuboids") ?? Array.Empty<uint>()
                    : Array.Empty<uint>(),
                DecorIds = ReadIntArray(type, entity, "DecorIds"),
                DecorRotations = ReadInt(type, entity, "DecorRotations"),
                Rotation = ReadRotation(entity)
            };
        }
        catch { return null; }
    }

    public static bool ChiselEquals(ChiselVoxelData expected, BlockEntity entity)
    {
        var actual = TryCaptureChisel(entity, expected.Position, includeOriginalVoxelCuboids: false);
        return actual != null && ChiselEquals(expected, actual);
    }

    public static bool ChiselEquals(ChiselVoxelData expected, ChiselVoxelData actual)
    {
        return ChiselMetadataEquals(expected, actual)
            && ChiselVoxelComparer.HasSameVoxelMaterials(expected, actual);
    }

    public static bool ChiselMetadataEquals(ChiselVoxelData expected, ChiselVoxelData actual) =>
        expected.Rotation == actual.Rotation
        && expected.DecorRotations == actual.DecorRotations
        && (expected.DecorIds ?? Array.Empty<int>()).SequenceEqual(actual.DecorIds ?? Array.Empty<int>());

    public static ITreeAttribute? Decode(string ascii85)
    {
        try
        {
            var data = Ascii85.Decode(ascii85);
            var tree = new TreeAttribute();
            // 1.23 marks the BinaryReader overload obsolete (and promotes it
            // to an error), while older game APIs only expose this overload.
            // Resolve it by reflection so the same source can target both API
            // generations without binding to the obsolete member at compile time.
            var fromBytes = typeof(TreeAttribute).GetMethod(
                "FromBytes", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null, new[] { typeof(BinaryReader) }, modifiers: null);
            if (fromBytes != null)
            {
                try
                {
                    using var stream = new MemoryStream(data);
                    using var reader = new BinaryReader(stream);
                    fromBytes.Invoke(tree, new object[] { reader });
                }
                catch (TargetInvocationException) when (typeof(TreeAttribute).GetMethod(
                    "FromBytes", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    binder: null, new[] { typeof(byte[]) }, modifiers: null) != null)
                {
                    // 1.23 keeps the legacy overload but may reject payloads
                    // written with its newer binary serializer. Retry using
                    // the byte[] entry point when available.
                    tree = new TreeAttribute();
                    typeof(TreeAttribute).GetMethod(
                        "FromBytes", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                        binder: null, new[] { typeof(byte[]) }, modifiers: null)!
                        .Invoke(tree, new object[] { data });
                }
            }
            else
            {
                // Newer APIs also expose a byte[] overload. It avoids the
                // BinarySpanReader ref-struct signature, which cannot be
                // passed through reflection.
                var byteArrayFromBytes = typeof(TreeAttribute).GetMethod(
                    "FromBytes", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    binder: null, new[] { typeof(byte[]) }, modifiers: null);
                if (byteArrayFromBytes == null) return null;
                byteArrayFromBytes.Invoke(tree, new object[] { data });
            }
            return tree;
        }
        catch { return null; }
    }

    public static string EncodeTree(ITreeAttribute tree)
    {
        return Encode(tree);
    }

    public static string TransformPayload(ICoreClientAPI capi, BlockSchematic schematic, uint packed,
        string payload, int rotation, MirrorAxis mirror)
    {
        if (rotation == 0 && mirror == MirrorAxis.None) return payload;
        try
        {
            var index = schematic.Indices.IndexOf(packed);
            if (index < 0 || index >= schematic.BlockIds.Count || !schematic.BlockCodes.TryGetValue(schematic.BlockIds[index], out var code)) return payload;
            var block = capi.World.GetBlock(code);
            if (block == null || string.IsNullOrWhiteSpace(block.EntityClass)) return payload;
            var entity = capi.World.ClassRegistry.CreateBlockEntity(block.EntityClass);
            var tree = Decode(payload);
            if (tree == null) return payload;
            var axis = SupportBeamDataComparer.MirrorToAxis(mirror);
            var transformedBlock = BlueprintOrientation.ResolveBlock(capi.World, block, rotation, axis);
            var transformedSupportBeams = SupportBeamDataComparer.TransformInPlace(tree, rotation, mirror);
            if (!transformedSupportBeams)
            {
                if (entity is not IRotatable rotatable) return payload;
                entity.Pos = new BlockPos(0, 1, 0);
                entity.CreateBehaviors(transformedBlock, capi.World);
                rotatable.OnTransformed(capi.World, tree, BlueprintOrientation.NativeDegrees(rotation),
                    schematic.BlockCodes, schematic.ItemCodes ?? new Dictionary<int, AssetLocation>(), axis);
            }
            tree.SetString("blockCode", transformedBlock.Code.ToShortString());
            return Encode(tree);
        }
        catch (Exception ex)
        {
            capi.Logger.Debug("[buildwright] BlockEntity transform failed: {0}", ex.Message);
            return payload;
        }
    }

    public static MeshData? TryBuildMesh(ICoreClientAPI capi, BlockSchematic schematic, Block block, string? ascii85,
        string? entityClass = null, IEnumerable<BuildwrightCompatPayload>? compatData = null)
    {
        try
        {
            var compatMesh = BuildwrightCompatApi.BuildGhostMesh(capi, block, compatData);
            if (compatMesh != null) return compatMesh;
            if (string.IsNullOrWhiteSpace(block.EntityClass) || string.IsNullOrWhiteSpace(ascii85)) return null;
            var tree = Decode(ascii85);
            if (tree == null) return null;
            if (block is BlockGroundStorage) return GroundStorageMesh(capi, schematic, tree);
            if (IsFurrow(block.Code)) return FurrowMesh(capi, schematic, block, tree);
            // QP stores a complete replacement model on an item, already in block-local
            // coordinates. Applying the generic container's meshAngle would rotate it twice.
            if (ReadChestCover(block.Code, tree) is { } cover &&
                TryBuildChiselMesh(capi, schematic, cover) is { } coverMesh) return coverMesh;
            var containerMesh = TryBuildContainerMesh(capi, block, tree);
            if (containerMesh != null) return containerMesh;
            var trapdoorMesh = TryBuildTrapdoorMesh(capi, block, tree);
            if (trapdoorMesh != null) return trapdoorMesh;
            var doorMesh = TryBuildDoorMesh(capi, block, tree);
            if (doorMesh != null) return doorMesh;

            var shapeMesh = TryBuildShapeAttributeMesh(capi, block, tree);
            if (shapeMesh != null) return shapeMesh;
            var windmillMesh = TryBuildWindmillMesh(capi, block, tree);
            if (windmillMesh != null) return windmillMesh;

            var entity = CreateBlockEntity(capi, block.EntityClass, entityClass);
            if (entity == null) return null;
            entity.Pos = new BlockPos(0, 1, 0);
            typeof(BlockEntity).GetProperty("Block", BindingFlags.Instance | BindingFlags.Public)?.SetValue(entity, block);
            entity.CreateBehaviors(block, capi.World);

            PrepareRoofPreviewTree(block, tree);
            InvokeFromTree(entity, tree, capi.World);
            // Microblock entity trees retain numeric material IDs. Resolve them
            // through the blueprint's Block Code table before mesh generation.
            entity.OnLoadCollectibleMappings(capi.World, schematic.BlockCodes,
                schematic.ItemCodes ?? new Dictionary<int, AssetLocation>(), 0, true);
            if (block.Code?.Domain == "vsroofing") RefreshRoofVariants(entity);
            entity.Initialize(capi);

            var stoneSlabMesh = TryBuildStoneSlabMesh(capi, block, entity);
            if (stoneSlabMesh != null) return stoneSlabMesh;
            var dynamicCompositeMesh = TryBuildDynamicCompositeMesh(capi, block, entity);
            if (dynamicCompositeMesh != null) return dynamicCompositeMesh;
            var supportBeamMesh = TryBuildSupportBeamMesh(entity);
            if (supportBeamMesh != null) return supportBeamMesh;
            var direct = TryBuildEntityMesh(capi, entity);
            if (direct != null) return direct;
            var mesh = FindMesh(entity);
            return mesh?.VerticesCount > 0 ? mesh.Clone() : null;
        }
        catch (Exception ex)
        {
            capi.Logger.Debug("[buildwright] special mesh failed for {0}: {1}", block.Code, ex.GetBaseException().Message);
            return null;
        }
    }

    /// <summary>
    /// A preview must retain the saved slope, corner and ridge directions.
    /// Roofing's load migration otherwise recalculates them from live-world
    /// neighbors at the saved position, which is not the blueprint's world.
    /// Only change the decoded preview tree, never the stored blueprint payload.
    /// </summary>
    private static void PrepareRoofPreviewTree(Block block, ITreeAttribute tree)
    {
        if (!string.Equals(block.Code?.Domain, "vsroofing", StringComparison.OrdinalIgnoreCase)) return;
        // Both legacy entities and 2.x RoofData skip version migration for -1.
        tree.SetInt("BuildNumber", -1);
        // 2.x also migrates ridge geometry independently of the build number.
        tree.SetBool("RidgeShapeResolved", true);
    }

    private static void RefreshRoofVariants(BlockEntity entity)
    {
        // VS Roofing 2.x selects frame and covering models while reading the saved IDs.
        // FixMapping changes the stacks in place, leaving those selections stale. Run
        // the public setters again before Initialize loads textures for the variants.
        var data = entity.GetType().GetProperty("RoofData")?.GetValue(entity);
        if (data == null) return;
        var type = data.GetType();
        var frame = type.GetProperty("FrameStack");
        if (frame?.SetMethod?.IsPublic == true && frame.GetValue(data) is ItemStack stack)
            frame.SetValue(data, stack);
        var materials = type.GetProperty("Materials");
        if (materials?.GetValue(data) is { } mapped)
            type.GetMethod("SetMaterials", [materials.PropertyType])?.Invoke(data, [mapped]);
    }

    /// <summary>
    /// StoneQuarry stores the slab's constituent rocks in the block entity and
    /// generates its complete multi-block mesh through StoneSlabMeshCache. The
    /// ordinary block mesh only contains the placeholder shape, so delegate to
    /// the loaded mod when it is available.
    /// </summary>
    private static MeshData? TryBuildStoneSlabMesh(ICoreClientAPI capi, Block block, BlockEntity entity)
    {
        if (!IsStoneQuarrySlab(block)) return null;
        try
        {
            var cache = capi.ModLoader.GetModSystem("StoneQuarry.StoneSlabMeshCache");
            var method = cache?.GetType().GetMethod("GetMesh", BindingFlags.Instance | BindingFlags.Public,
                binder: null, types: new[] { entity.GetType(), typeof(ITesselatorAPI) }, modifiers: null);
            if (method?.Invoke(cache, new object[] { entity, capi.Tesselator }) is MeshData mesh && mesh.VerticesCount > 0)
                return mesh.Clone();
        }
        catch (Exception exception)
        {
            capi.Logger.Debug("[buildwright] StoneQuarry slab mesh failed for {0}: {1}", block.Code, exception.Message);
        }
        return null;
    }

    /// <summary>
    /// Some modded block entities assemble several meshes only from their terrain
    /// tesselation callback. VS Roofing is one such case; its ordinary block model
    /// is deliberately just a question-mark placeholder.
    /// </summary>
    private static MeshData? TryBuildDynamicCompositeMesh(ICoreClientAPI capi, Block block, BlockEntity entity)
    {
        if (!string.Equals(block.Code?.Domain, "vsroofing", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(entity.GetType().Name, "AutoRoofEntity", StringComparison.Ordinal)) return null;

        // 2.x moved generation from the entity to RoofData and made the
        // generators public. Keep the entity fallback for earlier releases.
        var source = entity.GetType().GetProperty("RoofData")?.GetValue(entity) ?? entity;
        return BuildDynamicCompositeMesh(source, capi.Tesselator);
    }

    private static MeshData? BuildDynamicCompositeMesh(object source, ITesselatorAPI tesselator)
    {
        MeshData? combined = null;
        foreach (var methodName in new[] { "GenerateRoofMesh", "GenerateFenceConnectMesh", "GeneratePlantMesh" })
        {
            var method = source.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null, types: new[] { typeof(ITesselatorAPI) }, modifiers: null);
            try
            {
                if (method?.Invoke(source, new object[] { tesselator }) is not MeshData { VerticesCount: > 0 } part)
                    continue;
                if (combined == null) combined = part.Clone();
                else combined.AddMeshData(part);
            }
            catch (TargetInvocationException) when (combined != null)
            {
                // A missing world neighbor can break an optional fence or plant without invalidating the roof.
            }
        }
        return combined;
    }

    private static MeshData? TryBuildSupportBeamMesh(BlockEntity entity)
    {
        var behavior = entity.GetBehavior<BEBehaviorSupportBeam>();
        if (behavior?.Beams is not { Length: > 0 }) return null;
        MeshData? combined = null;
        for (var index = 0; index < behavior.Beams.Length; index++)
        {
            MeshData? part = null;
            try { part = behavior.genMesh(index, null, null); }
            catch { }
            if (part == null || part.VerticesCount == 0)
            {
                part?.Dispose();
                continue;
            }
            if (combined == null) combined = part;
            else
            {
                combined.AddMeshData(part);
                part.Dispose();
            }
        }
        return combined;
    }

    public static ItemStack CreateDisplayStack(ICoreClientAPI capi, Block block,
        BlockSchematic? schematic = null, System.Func<AssetLocation, string>? placedCode = null)
    {
        var compatStack = BuildwrightCompatApi.CreateDisplayStack(capi, block);
        if (compatStack != null) return compatStack;
        var stack = new ItemStack(block);
        if (block is BlockLantern && schematic != null)
            ApplyLanternAttributes(stack, schematic, placedCode);
        if (!IsStoneQuarrySlab(block)) return stack;

        // StoneQuarry's item renderer expects the dynamic rock preset that is
        // normally persisted by its block entity. Material lists have only a
        // block code, so use a stable rock preset solely for the icon.
        var count = StoneSlabRockCount(block.Code?.Path);
        if (count <= 0) return stack;
        var rock = capi.World.GetBlock(new AssetLocation("game:rock-granite"))
            ?? capi.World.Blocks.FirstOrDefault(candidate => candidate?.Code?.Path.StartsWith("rock-", StringComparison.OrdinalIgnoreCase) == true);
        if (rock?.Code == null) return stack;
        var preset = stack.Attributes.GetOrAddTreeAttribute("preset");
        preset.SetInt("size", count);
        for (var index = 0; index < count; index++) preset.SetString(index.ToString(), rock.Code.ToString());
        return stack;
    }

    // The metal is stored on the block entity, not in the placed lantern's code.
    // A material row can group several metals. In that case keep the generic name.
    internal static void ApplyLanternAttributes(ItemStack stack, BlockSchematic schematic,
        System.Func<AssetLocation, string>? placedCode = null)
    {
        var target = stack.Block.Code.ToString();
        var ids = schematic.BlockCodes.Where(pair => pair.Value.FirstCodePart() == "lantern" &&
            (placedCode?.Invoke(pair.Value) ?? pair.Value.ToString()) == target).Select(pair => pair.Key).ToHashSet();
        ITreeAttribute? first = null;
        for (int i = 0; i < schematic.BlockIds.Count && i < schematic.Indices.Count; i++)
        {
            if (!ids.Contains(schematic.BlockIds[i])) continue;
            if (!schematic.BlockEntities.TryGetValue(schematic.Indices[i], out var payload) ||
                Decode(payload) is not { } tree || string.IsNullOrEmpty(tree.GetString("material"))) return;
            first ??= tree;
            if (tree.GetString("material") != first.GetString("material")) return;
        }
        if (first == null) return;
        foreach (var key in new[] { "material", "lining", "glass" })
            if (first.GetString(key) is { } value) stack.Attributes.SetString(key, value);
    }

    private static bool IsStoneQuarrySlab(Block block) => block.Code?.Path.StartsWith("stoneslab-", StringComparison.OrdinalIgnoreCase) == true
        && (string.Equals(block.Code.Domain, "stonequarry", StringComparison.OrdinalIgnoreCase)
            || string.Equals(block.EntityClass, "StoneSlab", StringComparison.OrdinalIgnoreCase));

    private static int StoneSlabRockCount(string? path) => path?.Split('-').Skip(1).FirstOrDefault()?.ToLowerInvariant() switch
    {
        "small" => 1,
        "medium" => 2,
        "large" => 4,
        "huge" => 8,
        "giant" => 12,
        _ => 0
    };

    internal static bool IsChiseledChest(AssetLocation? code) =>
        code?.Domain == "chiseltools" && code.FirstCodePart() is "chiseledchest" or "chiseledchestnerfed";

    internal static ChiselVoxelData? ReadChestCover(AssetLocation? code, ITreeAttribute? tree)
    {
        if (!IsChiseledChest(code) || tree?["itemstack"] is not ItemstackAttribute { value.Attributes: { } attributes }) return null;
        var cover = BlueprintItemModelExport.ReadChiselAttributes(attributes, new Int3());
        return cover is { VoxelCuboids.Length: > 0, BlockIds.Length: > 0 }
            && cover.VoxelCuboids.All(v => (v >> 24) < cover.BlockIds.Length) ? cover : null;
    }

    internal static bool IsFurrow(AssetLocation? code) =>
        code?.Domain == "primitivesurvival" && code.FirstCodePart() == "furrowedland";

    private static MeshData? FurrowMesh(ICoreClientAPI capi, BlockSchematic schematic, Block block, ITreeAttribute tree)
    {
        // Calling the live entity's Initialize would register irrigation ticks for a preview.
        // The channel base and the unconnected walls use the same soil texture source.
        capi.Tesselator.TesselateBlock(block, out var mesh);
        if (mesh == null) return null;
        var sides = block.Attributes?["renderSides"].AsString("nsew") ?? "nsew";
        var sidePath = block.Attributes?["sideShape"].AsString("block/pipe/soil/side") ?? "block/pipe/soil/side";
        var connections = tree.GetString("currentConnections", "");
        Shape? Load(string path) => Shape.TryGet(capi, AssetLocation.Create(path, block.Code.Domain)
            .WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"));
        if (sidePath.Length > 0 && Load(sidePath) is { } side)
        {
            foreach (char direction in sides)
            {
                if (connections.Contains(direction)) continue;
                capi.Tesselator.TesselateShape(block, side, out var wall);
                if (wall == null) continue;
                switch (direction)
                {
                    case 'n': wall.Rotate(BlockCenter, GameMath.PIHALF, 0, 0); break;
                    case 's': wall.Rotate(BlockCenter, -GameMath.PIHALF, 0, 0); break;
                    case 'e':
                    case 'w':
                        wall.Rotate(BlockCenter, 0, 0, direction == 'e' ? GameMath.PIHALF : -GameMath.PIHALF);
                        wall.Translate(.0015f, .0015f, .0015f);
                        break;
                    case 'u': wall.Rotate(BlockCenter, 0, 0, MathF.PI); break;
                }
                mesh.AddMeshData(wall);
                wall.Dispose();
            }
        }
        foreach (var (slot, stack, code) in StoredStacks(schematic, tree))
        {
            if (slot != 0 || code.Path is not ("rot" or "stick" or "drygrass")
                || Load("block/pipe/soil/blockage-" + code.Path) is not { } shape) continue;
            capi.Tesselator.TesselateShape(block, shape, out var debris);
            if (debris == null) continue;
            debris.Translate(0, .85f - stack.StackSize * .05f, 0);
            debris.Scale(BlockCenter, .85f, .85f, .85f);
            debris.Rotate(BlockCenter, 0, stack.StackSize * MathF.PI / 4, 0);
            mesh.AddMeshData(debris);
            debris.Dispose();
        }
        return mesh;
    }

    private static MeshData? TryBuildContainerMesh(ICoreClientAPI capi, Block block, ITreeAttribute tree)
    {
        if (block is not BlockGenericTypedContainer container) return null;
        var type = tree.GetString("type", block.Attributes?["defaultType"].AsString("normal-generic"));
        var shape = block.Attributes?["shape"][type].AsString(null);
        if (shape == null) return null;

        // Vanilla terrain generation uses a neutral shape and then applies the
        // full saved meshAngle, including cardinal and 22.5 degree rotations.
        // TesselateBlock uses the default type and may already rotate the shape.
        var mesh = container.GenMesh(capi, type, shape, capi.Tesselator, new Vec3f());
        return mesh?.VerticesCount > 0 ? mesh.Rotate(BlockCenter, 0, tree.GetFloat("meshAngle"), 0) : null;
    }

    private static MeshData? TryBuildDoorMesh(ICoreClientAPI capi, Block block, ITreeAttribute tree)
    {
        if (block.GetBehavior<BlockBehaviorDoor>() == null || block.Shape?.Base == null) return null;
        var shape = Shape.TryGet(capi, block.Shape.Base.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"));
        if (shape == null) return null;
        capi.Tesselator.TesselateShape(block, DoorPose(shape, tree.GetBool("opened")), out var mesh,
            new Vec3f(block.Shape.rotateX, block.Shape.rotateY, block.Shape.rotateZ));
        if (mesh == null || mesh.VerticesCount == 0) return null;
        // Match BEBehaviorDoor.UpdateMeshAndAnimations without creating a live animator.
        bool inverted = tree.GetBool("invertHandles");
        float angle = tree.GetFloat("rotateYRad");
        mesh.Rotate(BlockCenter, 0, inverted ? -angle : angle, 0);
        if (inverted) mesh.Scale(BlockCenter, -1, 1, 1);
        return mesh;
    }

    private static MeshData? TryBuildTrapdoorMesh(ICoreClientAPI capi, Block block, ITreeAttribute tree)
    {
        if (block.GetBehavior<BlockBehaviorTrapDoor>() == null || block.Shape?.Base == null) return null;
        var shape = Shape.TryGet(capi, block.Shape.Base.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"));
        if (shape == null) return null;
        shape = DoorPose(shape, tree.GetBool("opened"));
        // Use this block's texture source, including its wood/metal variant and
        // blended overlays, rather than an animation cache shared by style.
        capi.Tesselator.TesselateShape(block, shape, out var mesh,
            new Vec3f(block.Shape.rotateX, block.Shape.rotateY, block.Shape.rotateZ));
        return mesh?.VerticesCount > 0 ? mesh.MatrixTransform(TrapdoorTransform(tree).Values) : null;
    }

    private static Shape DoorPose(Shape source, bool opened)
    {
        var shape = source.Clone();
        if (!opened) return shape;
        // Vanilla doors and trapdoors define a single held pose for the opened animation.
        // Bake it into a private shape so previews need no live animator.
        var frame = shape.Animations?.FirstOrDefault(animation => animation.Code == "opened")?.KeyFrames?.FirstOrDefault();
        if (frame?.Elements == null) return shape;
        foreach (var (name, pose) in frame.Elements)
        {
            var element = shape.GetElementByName(name);
            if (element == null) continue;
            // 1.22 exposes nullable double fields, 1.23 nullable float properties.
            double Angle(string axis) => Convert.ToDouble(ReadMember(pose.GetType(), pose, axis));
            element.RotationX += Angle("RotationX");
            element.RotationY += Angle("RotationY");
            element.RotationZ += Angle("RotationZ");
        }
        return shape;
    }

    private static Matrixf TrapdoorTransform(ITreeAttribute tree)
    {
        var attachedFace = tree.GetInt("attachedFace");
        var facing = BlockFacing.ALLFACES[Math.Clamp(attachedFace, 0, BlockFacing.ALLFACES.Length - 1)];
        var rotation = tree.GetInt("rotDeg");
        var matrix = new Matrixf().Translate(0.5f, 0.5f, 0.5f);
        if (facing.IsVertical)
            matrix.RotateYDeg(rotation).RotateZDeg(facing.Negative ? 180 : 0);
        else
            matrix.RotateYDeg(facing.HorizontalAngleIndex * 90 + 90).RotateZDeg(rotation);
        return matrix.Translate(-0.5f, -0.5f, -0.5f);
    }

    private static BlockEntity CreateBlockEntity(ICoreClientAPI capi, string fallbackClass, string? capturedClass)
    {
        var candidates = new[]
        {
            capturedClass,
            string.IsNullOrWhiteSpace(capturedClass) ? null : capturedClass.Split('.').Last(),
            fallbackClass
        }.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.Ordinal).ToArray();

        Exception? last = null;
        foreach (var candidate in candidates)
        {
            try { return capi.World.ClassRegistry.CreateBlockEntity(candidate!); }
            catch (Exception exception) { last = exception; }
        }
        throw last ?? new InvalidOperationException("No block entity class was available.");
    }

    internal static IEnumerable<(int Slot, ItemStack Stack, AssetLocation Code)> StoredStacks(
        BlockSchematic schematic, ITreeAttribute? tree)
    {
        var slots = tree?.GetTreeAttribute("inventory")?.GetTreeAttribute("slots");
        if (slots == null) yield break;
        foreach (var pair in slots)
        {
            if (!int.TryParse(pair.Key, out int slot) || pair.Value is not ItemstackAttribute { value: { StackSize: > 0 } stack }) continue;
            var palette = stack.Class == EnumItemClass.Item ? schematic.ItemCodes : schematic.BlockCodes;
            if (palette?.TryGetValue(stack.Id, out var code) == true) yield return (slot, stack, code);
        }
    }

    internal static IEnumerable<(string? Code, int Count)> GroundMaterials(BlockSchematic schematic, uint packed)
    {
        if (!schematic.BlockEntities.TryGetValue(packed, out var payload)) yield break;
        foreach (var (_, stack, code) in StoredStacks(schematic, Decode(payload)))
            yield return (code.ToString(), stack.StackSize);
    }

    private static MeshData? GroundStorageMesh(ICoreClientAPI capi, BlockSchematic schematic, ITreeAttribute tree)
    {
        MeshData? result = null;
        foreach (var (slot, stack, code) in StoredStacks(schematic, tree))
        {
            CollectibleObject? collectible = stack.Class == EnumItemClass.Item ? capi.World.GetItem(code) : capi.World.GetBlock(code);
            if (collectible?.Id is not > 0) continue;
            var props = tree.GetBool("forceStorageProps") && tree.GetString("storageProps") is { } forced
                ? JsonUtil.FromString<GroundStorageProperties>(forced)
                : collectible.GetBehavior<CollectibleBehaviorGroundStorable>()?.StorageProps;
            var layout = (EnumGroundStorageLayout)tree.GetInt("overrideLayout",(int)(props?.Layout ?? EnumGroundStorageLayout.SingleCenter));
            MeshData mesh;
            if (layout == EnumGroundStorageLayout.Stacking && props?.StackingModel != null &&
                Shape.TryGet(capi,props.StackingModel.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json")) is { } shape)
            {
                int elements = props.CuboidsPerModel * (int)Math.Ceiling(stack.StackSize / (double)Math.Max(1,props.ItemsPerModel));
                capi.Tesselator.TesselateShape(collectible,shape,out mesh,quantityElements:elements);
            }
            else
            {
                if (collectible is Item item) capi.Tesselator.TesselateItem(item,out mesh);
                else capi.Tesselator.TesselateBlock((Block)collectible,out mesh);
                if (collectible.Attributes?["groundStorageTransform"].AsObject<ModelTransform>() is { } transform)
                { transform.EnsureDefaultValues(); mesh.ModelTransform(transform); }
                if (collectible is Item flat && (flat.Shape == null || flat.Shape.VoxelizeTexture))
                { mesh.Rotate(MathF.PI/2,0,0); mesh.Scale(.33f,.33f,.33f); mesh.Translate(0,-15f/32,0); }
            }
            if (layout == EnumGroundStorageLayout.Quadrants) mesh.Translate(slot/2*.5f-.25f,0,slot%2*.5f-.25f);
            else if (layout is EnumGroundStorageLayout.Halves or EnumGroundStorageLayout.WallHalves) mesh.Translate(slot*.5f-.25f,0,0);
            mesh.Rotate(BlockCenter,0,tree.GetFloat("meshAngle"),0);
            if (result == null) result = mesh;
            else { result.AddMeshData(mesh); mesh.Dispose(); }
        }
        return result;
    }

    private static MeshData? TryBuildShapeAttributeMesh(ICoreClientAPI capi, Block block, ITreeAttribute tree)
    {
        if (block is not BlockShapeFromAttributes shapeBlock) return null;
        var type = tree.GetString("type");
        if (string.IsNullOrWhiteSpace(type)) return null;
        var props = shapeBlock.GetTypeProps(type, null, null);
        if (props == null) return null;

        var mesh = shapeBlock.GetOrCreateMesh(props, null, tree.GetString("overrideTextureCode", null)).Clone();
        var rotateX = tree.GetFloat("rotateX");
        var rotateY = tree.GetFloat("meshAngle") + props.Rotation.Y * GameMath.DEG2RAD;
        var rotateZ = tree.GetFloat("rotateZ");
        mesh.Rotate(new Vec3f(0.5f, 0.5f, 0.5f), rotateX, rotateY, rotateZ);
        var offsetX = tree.GetFloat("offsetX");
        var offsetY = tree.GetFloat("offsetY");
        var offsetZ = tree.GetFloat("offsetZ");
        if (offsetX != 0 || offsetY != 0 || offsetZ != 0) mesh.Translate(offsetX, offsetY, offsetZ);
        return mesh.VerticesCount > 0 ? mesh : null;
    }

    private static MeshData? TryBuildWindmillMesh(ICoreClientAPI capi, Block block, ITreeAttribute tree)
    {
        if (!string.Equals(block.Code?.Path, "windmillrotor", StringComparison.OrdinalIgnoreCase)) return null;
        var sailLength = tree.GetInt("sailLength");
        if (sailLength <= 0) return null;
        var domain = block.Code?.Domain;
        if (string.IsNullOrWhiteSpace(domain)) return null;
        var wildcardPath = block.Attributes?["sailedShapes"]["wildcardPath"].AsString(null);
        if (string.IsNullOrWhiteSpace(wildcardPath)) return null;
        var location = AssetLocation.Create(wildcardPath.Replace("{length}", sailLength.ToString()), domain)
            .WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json");
        var shape = Vintagestory.API.Common.Shape.TryGet(capi, location);
        if (shape == null) return null;
        capi.Tesselator.TesselateShape(block, shape, out var mesh, new Vec3f(0, block.Shape.rotateY, 0));
        return mesh?.VerticesCount > 0 ? mesh : null;
    }

    public static MeshData? TryBuildChiselMesh(ICoreClientAPI capi, BlockSchematic schematic, ChiselVoxelData source)
    {
        var data = ResolveChiselBlockIds(capi, schematic, source);
        if (data.BlockIds.Length == 0 || data.VoxelCuboids.Length == 0 || data.OriginalVoxelCuboids.Length == 0)
            return null;
        try
        {
            var mesh = BlockEntityMicroBlock.CreateMesh(capi, data.VoxelCuboids.ToList(), data.BlockIds,
                data.DecorIds, data.DecorRotations, data.OriginalVoxelCuboids, null);
            if (mesh.VerticesCount <= 0) return null;
            PrepareChiselGhostMesh(mesh);
            return mesh;
        }
        catch (Exception exception)
        {
            capi.Logger.Debug("[buildwright] chisel mesh failed: {0}", exception.Message);
            return null;
        }
    }

    public static void RefreshSpecialMesh(ICoreClientAPI capi, BlockEntity entity)
    {
        if (entity is BlockEntityMicroBlock microBlock)
        {
            microBlock.RegenMesh(capi);
        }
    }

    /// <summary>
    /// The native microblock mesh leaves vertex colours for the terrain mesh pool to
    /// populate. Ghosts bypass that pool, so restore opaque white before applying the
    /// selected ghost opacity.
    /// </summary>
    public static void PrepareChiselGhostMesh(MeshData mesh)
    {
        if (mesh.Rgba == null || mesh.Rgba.Length == 0) return;
        Array.Fill(mesh.Rgba, byte.MaxValue);
    }

    private static void InvokeFromTree(BlockEntity entity, ITreeAttribute tree, IWorldAccessor world)
    {
        var methods = entity.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        var method = methods.FirstOrDefault(m => m.Name == "FromTreeAttributes" && m.GetParameters().Length == 2);
        method?.Invoke(entity, new object?[] { tree, world });
    }

    private static MeshData? TryBuildEntityMesh(ICoreClientAPI capi, BlockEntity entity)
    {
        for (var type = entity.GetType(); type != null; type = type.BaseType)
        {
            var parameterless = type.GetMethod("GenMesh", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null, types: Type.EmptyTypes, modifiers: null);
            if (parameterless?.Invoke(entity, null) is MeshData direct && direct.VerticesCount > 0)
                return ApplyEntityRenderTransform(entity, direct.Clone());

            var withTesselator = type.GetMethod("GenMesh", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null, types: new[] { typeof(ITesselatorAPI) }, modifiers: null);
            if (withTesselator?.Invoke(entity, new object[] { capi.Tesselator }) is MeshData generated && generated.VerticesCount > 0)
                return ApplyEntityRenderTransform(entity, generated.Clone());

            var cacheBuilder = type.GetMethod("loadOrCreateMesh", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null, types: Type.EmptyTypes, modifiers: null);
            if (cacheBuilder == null) continue;
            cacheBuilder.Invoke(entity, null);
            var cached = FindMesh(entity);
            if (cached?.VerticesCount > 0) return ApplyEntityRenderTransform(entity, cached.Clone());
        }
        return null;
    }

    private static MeshData ApplyEntityRenderTransform(BlockEntity entity, MeshData mesh)
    {
        // Generic typed containers, including the two-block trunk, keep their mesh
        // unrotated in the cache. Vanilla applies this angle from OnTesselation.
        if (entity is BlockEntityGenericTypedContainer typedContainer)
            mesh.Rotate(0, typedContainer.MeshAngle, 0);
        return mesh;
    }

    private static MeshData? FindMesh(BlockEntity entity)
    {
        for (var type = entity.GetType(); type != null; type = type.BaseType)
        foreach (var name in new[] { "Mesh", "mesh", "ownMesh" })
        {
            var field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field?.GetValue(entity) is MeshData mesh) return mesh;
            var prop = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (prop?.GetValue(entity) is MeshData propertyMesh) return propertyMesh;
        }
        return null;
    }

    public static ChiselVoxelData ResolveChiselBlockIds(ICoreClientAPI capi, BlockSchematic schematic, ChiselVoxelData source)
    {
        return new ChiselVoxelData
        {
            Position = source.Position.Copy(),
            BlockIds = ResolveBlockIds(source.BlockIds, capi, schematic),
            VoxelCuboids = source.VoxelCuboids.ToArray(),
            OriginalVoxelCuboids = source.OriginalVoxelCuboids.ToArray(),
            DecorIds = source.DecorIds == null ? null : ResolveBlockIds(source.DecorIds, capi, schematic),
            DecorRotations = source.DecorRotations,
            Rotation = source.Rotation
        };
    }

    private static int[] ResolveBlockIds(IEnumerable<int> ids, ICoreClientAPI capi, BlockSchematic schematic)
    {
        return ids.Select(id =>
        {
            if (!schematic.BlockCodes.TryGetValue(id, out var code)) return id;
            var block = capi.World.GetBlock(code);
            return block is { Id: > 0 } ? block.Id : id;
        }).ToArray();
    }

    private static string Encode(ITreeAttribute tree)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) tree.ToBytes(writer);
        return Ascii85.Encode(stream.ToArray());
    }

    private static int[]? ReadIntArray(Type type, object instance, string name)
    {
        var value = ReadMember(type, instance, name);
        return value switch { int[] ints => ints.ToArray(), IEnumerable<int> list => list.ToArray(), _ => null };
    }

    private static uint[]? ReadUIntArray(Type type, object instance, string name)
    {
        var value = ReadMember(type, instance, name);
        return value switch { uint[] values => values.ToArray(), IEnumerable<uint> list => list.ToArray(), _ => null };
    }

    private static uint[]? ReadUIntList(Type type, object instance, string name) => ReadUIntArray(type, instance, name);
    private static int ReadInt(Type type, object instance, string name) => ReadMember(type, instance, name) is int value ? value : 0;

    internal static int ReadRotation(BlockEntity entity)
    {
        if (entity is BlockEntityMicroBlock && MicroBlockRotationField?.GetValue(entity) is short rotation)
            return rotation;
        try
        {
            var tree = new TreeAttribute();
            entity.ToTreeAttributes(tree);
            var packed = tree.GetInt("rotation", 0);
            return packed == 0 ? 0 : ((packed >> 10) & 0x3ff) - 360;
        }
        catch { return 0; }
    }

    private static object? ReadMember(Type type, object instance, string name)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            var prop = current.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (prop != null) return prop.GetValue(instance);
            var field = current.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field != null) return field.GetValue(instance);
        }
        return null;
    }
}
