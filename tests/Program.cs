using Buildwright.Core;
using Buildwright.Client;
using Buildwright.Protocol;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

static void CheckCarvingGuide()
{
    foreach (var face in BlockFacing.ALLFACES)
    foreach (int size in new[] { 1, 2, 4, 8 })
    {
        var n = face.Normali;
        var selection = new BlockSelection { Face = face, HitPosition = new Vec3d(.5, .5, .5) };
        var target = new VoxelPoint(n.X > 0 ? 8 - size : 8, n.Y > 0 ? 8 - size : 8, n.Z > 0 ? 8 - size : 8);
        float extent = size / 16f;
        var box = new Cuboidf(0, 0, 0, extent, extent, extent);
        Assert(ChiselBrush.Resolve($"{size}size") is { } chisel && chisel.Target(selection, null) == target
            && chisel.Target(selection, box) == new VoxelPoint(), "Vanilla chisel must prefer actual selection boxes");
        Assert(ChiselBrush.Resolve($"draw{size}") is { Paint: true } draw && draw.Target(selection, box) == target,
            "QP drawing must align to the hit on the inside of each face");
    }
    Assert(ChiselBrush.Resolve("rotate") == null && ChiselBrush.Resolve("flip") == null
        && ChiselBrush.Resolve("rename") == null, "Non-voxel modes must not show a brush");
    static ChiselVoxelComparer.Snapshot Snapshot(params uint[] blocks) =>
        ChiselVoxelComparer.CreateSnapshot(new ChiselVoxelData { BlockIds = [22, 23], VoxelCuboids = blocks });
    uint bottom = ChiselCuboid(0, 0, 0, 16, 8, 16, 0);
    var half = Snapshot(bottom);
    var full = Snapshot(ChiselCuboid(0, 0, 0, 16, 16, 16, 0));
    var cut = new ChiselGuide(half, full);
    Assert(cut.Extra == 2048 && cut.Surface(BlockFacing.UP).Count() == 256 && !cut.Surface(BlockFacing.DOWN).Any(),
        "A correct solid surface must occlude deeper changes");
    foreach (var side in BlockFacing.ALLFACES)
    for (int turn = 0; turn < 4; turn++)
    {
        var map = new ChiselFaceMap(cut, side, turn, null, default, 8, false);
        var covered = new HashSet<(int, int)>();
        for (int i = 0; i < 16; i++)
        for (int j = 0; j < 16; j++)
        {
            var point = side.Axis switch
            {
                EnumAxis.X => new VoxelPoint(0, i, j), EnumAxis.Y => new VoxelPoint(i, 0, j), _ => new VoxelPoint(i, j, 0)
            };
            var (col, row) = map.Project(point);
            Assert((uint)col < 16 && (uint)row < 16 && covered.Add((col, row)), "Every face maps to 256 distinct cells");
            var start = new VoxelPoint(point.X / 8 * 8, point.Y / 8 * 8, point.Z / 8 * 8);
            Assert(map.Project(start, 8) == (col / 8 * 8, row / 8 * 8), "Map cursor and suggested brush must align");
        }
    }
    var blockPos = new BlockPos(10, 20, -8, 0);
    foreach (var face in BlockFacing.ALLFACES)
    {
        var n = face.Normali;
        var camera = new Vec3d(10.5 + 2 * n.X, 20.5 + 2 * n.Y, -7.5 + 2 * n.Z);
        Assert(ChiselGuide.WorkFace(camera, blockPos, face.Opposite) == face, "Moving around a block should change the work face");
    }
    Assert(ChiselGuide.WorkFace(new(12.6, 22.5, -7.5), blockPos, BlockFacing.UP) == BlockFacing.UP &&
        ChiselGuide.WorkFace(new(12.6, 22.5, -7.5), blockPos, BlockFacing.EAST) == BlockFacing.EAST &&
        ChiselGuide.WorkFace(new(13.5, 22.5, -7.5), blockPos, BlockFacing.UP) == BlockFacing.EAST,
        "Camera jitter near a diagonal must not switch the suggested work plane");
    foreach (int size in new[] { 1, 2, 4, 8 })
    foreach (bool mixedBrush in new[] { true, false })
    {
        var selected = BuildwrightChiselDiffRenderer.SelectionMesh(size, mixedBrush);
        var rgb = DiffMark.Color(mixedBrush ? MarkKind.Mixed : MarkKind.Selected);
        Assert(selected.xyz.All(v => v >= 0 && v <= size / 16f) &&
            selected.Rgba[0] == rgb.R && selected.Rgba[1] == rgb.G && selected.Rgba[2] == rgb.B,
            "Selection must mark the real brush size with the same color used in the legend");
        var faces = new HashSet<int>();
        System.Numerics.Vector3 Vertex(int i)
        {
            int k = selected.Indices[i] * 3;
            return new(selected.xyz[k], selected.xyz[k + 1], selected.xyz[k + 2]);
        }
        for (int i = 0; i < selected.IndicesCount; i += 3)
        {
            var v = Vertex(i);
            var normal = System.Numerics.Vector3.Cross(Vertex(i + 1) - v, Vertex(i + 2) - v);
            Assert(System.Numerics.Vector3.Dot(normal, v - new System.Numerics.Vector3(size / 32f)) > 0,
                "Each triangle of the selection must be visible from outside the brush");
            faces.Add(Math.Sign(normal.X) + Math.Sign(normal.Y) * 2 + Math.Sign(normal.Z) * 3);
        }
        Assert(faces.Count == 6, "Selection highlight must cover every face");
        selected.Dispose();
    }
    var fine = BuildwrightChiselDiffRenderer.SurfaceMeshes(cut, BlockFacing.UP, 1);
    var coarse = BuildwrightChiselDiffRenderer.SurfaceMeshes(cut, BlockFacing.UP, 8);
    Assert(fine.Faces?.IndicesCount == 256 * 6 && fine.Grid?.IndicesCount == 2 * 17 * 16 * 2
        && coarse.Grid?.IndicesCount == 2 * 3 * 16 * 2, "Coarser brushes merge redundant grid borders");
    var fill = new ChiselGuide(full, half);
    Assert(fill.Surface(BlockFacing.UP).All(s => s.Point.Y == 8)
        && fill.Stroke(new(0, 0, 0), BlockFacing.UP, new(8)) is { Kind: ChiselVoxelDiffKind.Missing, Start.Y: 8, Material: 22 },
        "A fill must start immediately above the selected support");
    Assert(new ChiselGuide(full, Snapshot()).Recommend(BlockFacing.UP, false) == null, "Do not suggest floating fills");
    var mixed = new ChiselGuide(Snapshot(ChiselCuboid(0, 0, 0, 16, 12, 16, 0)), full);
    Assert(mixed.Stroke(new(0, 8, 0), BlockFacing.UP, new(8)) is { Mixed: true }
        && mixed.Recommend(BlockFacing.UP, false) is { Size: 4, Count: 64 }, "Do not cut into a correct layer");
    var dye = new ChiselGuide(full, Snapshot(ChiselCuboid(0, 0, 0, 16, 16, 16, 1)));
    Assert(dye.Material == 4096 && dye.Recommend(BlockFacing.UP, true) is { Size: 8, Count: 512, Stroke.Material: 22 }
        && dye.Recommend(BlockFacing.UP, false) == null, "Only QP draw mode can repaint in one step");
    foreach (bool adding in new[] { false, true })
    {
        var quadrants = new List<uint>();
        for (int x = 0; x < 16; x += 8)
        for (int z = 0; z < 16; z += 8)
            quadrants.Add(ChiselCuboid(x, 8, z, x + 8, 16, z + 8, 0));
        var live = adding ? new List<uint>() : quadrants.ToList();
        for (int step = 0; step <= 4; step++)
        {
            var guide = new ChiselGuide(adding ? full : half, Snapshot([bottom, .. live]));
            var suggestion = guide.Recommend(BlockFacing.UP, false);
            if (step == 4)
            {
                Assert(suggestion == null && guide.Missing + guide.Extra + guide.Material == 0, "Four strokes finish half a cube");
                break;
            }
            Assert(suggestion is { Size: 8, Count: 512, Stroke.Mixed: false }, "Use the largest safe aligned stroke");
            var p = suggestion!.Value.Stroke.Start;
            uint cuboid = ChiselCuboid(p.X, p.Y, p.Z, p.X + 8, p.Y + 8, p.Z + 8, 0);
            Assert(quadrants.Contains(cuboid) && live.Contains(cuboid) != adding, "Each proposal should fix a new quadrant");
            if (adding) live.Add(cuboid);
            else live.Remove(cuboid);
        }
    }
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static uint ChiselCuboid(int x0, int y0, int z0, int x1, int y1, int z1, int material) =>
    (uint)(x0 | (y0 << 4) | (z0 << 8) | ((x1 - 1) << 12) | ((y1 - 1) << 16) | ((z1 - 1) << 20) | (material << 24));

var root = Path.Combine(Path.GetTempPath(), "buildwright-core-smoke-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    Assert(BuildwrightLang.BriefError("No selection.\r\nDetails") == "No selection." &&
        BuildwrightLang.BriefError(new string('字', 40)) == new string('字', 32) + "…" &&
        BuildwrightLang.BriefError(new string('a', 62) + "😀") == new string('a', 62) + "…",
        "Native error hints should be short, single-line and preserve Unicode characters");
    var safeHudText = BuildwrightControlHud.ToRichText(BuildwrightControlHudLine.Normal(
        new BuildwrightControlHudSegment("<test> & \"value\"", [1, 0.5, 0, 1])));
    Assert(safeHudText == "<font color=\"#FF8000\">&lt;test&gt; &amp; &quot;value&quot;</font>",
        "HUD text must escape imported names and retain native rich text status colors");
    Assert(ReferenceEquals(BuildwrightControlHudColors.Text, GuiStyle.DialogDefaultTextColor) &&
        ReferenceEquals(BuildwrightControlHudColors.Green, GuiStyle.SuccessTextColor) &&
        ReferenceEquals(BuildwrightControlHudColors.Red, GuiStyle.ErrorTextColor),
        "Tool hints must use the game's text and status color palette");
    Assert(BuildwrightWorkspaceDialog.PlaceSidePanel(1920, 1080, 0, []).Y == 68,
        "Wide screens must reserve only the compact icon toolbar height");
    var narrow = BuildwrightWorkspaceDialog.PlaceSidePanel(1100, 720, 0, []);
    Assert(narrow.Y + 48 + narrow.Capacity * 38 <= 720 - BuildwrightWorkspaceDialog.BottomClearance,
        "The side panel must leave room for the close projection button on the extended toolbar");
    var planks = new Block { Code = new AssetLocation("game:planks-oak-ud"), CreativeInventoryTabs = ["general"] };
    var shelf = new Block { Code = new AssetLocation("game:shelf-normal-east"), CreativeInventoryTabs = ["general"] };
    var inventory = MaterialIcon.IndexInventoryBlocks([planks, shelf]);
    var placedShelf = new ItemStack(new Block { Code = new AssetLocation("game:shelf-normal-west") });
    var variants = MaterialIcon.Candidates(placedShelf, new(() => inventory)).ToArray();
    Assert(variants[0].Block == shelf && variants[1] == placedShelf,
        "Try the creative inventory shelf model before the original west-facing placement");
    placedShelf.Attributes.SetString("type", "custom");
    Assert(MaterialIcon.Candidates(placedShelf, new(() => inventory)).Single() == placedShelf,
        "Preserve custom stack attributes supplied by compatibility adapters");
    Assert(inventory[MaterialIcon.InventoryKey(new("game:planks-oak-ns"))] == planks &&
        inventory[MaterialIcon.InventoryKey(new("game:shelf-normal-west"))] == shelf,
        "Placed orientations should use the matching inventory model");
    Assert(!inventory.ContainsKey(MaterialIcon.InventoryKey(new("game:planks-walnut-ud"))) &&
        !inventory.ContainsKey(MaterialIcon.InventoryKey(new("other:planks-oak-ud"))) &&
        MaterialIcon.InventoryKey(new("game:log-uprooted")) == "game:log-uprooted",
        "Material icons must not cross wood types, mod domains or partial variant names");
    Assert(MaterialIcon.MatchesProjectedBlock(new("game:planks-oak-ud"), new("game:planks-oak-ns")) &&
        MaterialIcon.MatchesProjectedBlock(new("game:log-placed-pine-ud"), new("game:log-grown-pine-ns")) &&
        !MaterialIcon.MatchesProjectedBlock(new("game:log-placed-oak-ud"), new("game:log-grown-pine-ud")) &&
        !MaterialIcon.MatchesProjectedBlock(new("other:log-placed-pine-ud"), new("game:log-grown-pine-ud")) &&
        MaterialIcon.MatchesProjectedBlock(new("game:woodenfence-oak-ew-free"), new("game:woodenfence-oak-empty-free")) &&
        MaterialIcon.MatchesProjectedBlock(new("game:woodenfence-oak-ew-free"), new("game:woodenfence-oak-empty-snow")) &&
        MaterialIcon.MatchesProjectedBlock(new("game:woodenfence-oak-ew-snow"), new("game:woodenfence-oak-empty-snow")) &&
        MaterialIcon.MatchesProjectedBlock(new("game:trapdoor-oak-left-north"), new("game:trapdoor-oak-right-north")) &&
        MaterialIcon.InventoryKey(new("game:cobblestonestairs-granite-down-west-free")) ==
        MaterialIcon.InventoryKey(new("game:cobblestonestairs-granite-down-west-snow")) &&
        !MaterialIcon.MatchesProjectedBlock(new("game:planks-birch-ud"), new("game:planks-oak-ns")),
        "Quick placement must accept matching inventory variants and preserve material type");
    var ironLantern = new ItemStack(new BlockLantern { Code = new("game:lantern-large-up") });
    ironLantern.Attributes.SetString("material", "iron");
    Assert(MaterialIcon.MatchesProjectedStack(ironLantern, new("game:lantern-large-down"), "iron") &&
        !MaterialIcon.MatchesProjectedStack(ironLantern, new("game:lantern-large-down"), "copper"),
        "Quick placement must preserve lantern metal attributes while matching block orientation");
    var microStack = new ItemStack(new Block { Code = new AssetLocation("game:chiseledblock") });
    var microPreview = new ChiselVoxelData { BlockIds = [22], VoxelCuboids = [ChiselCuboid(0, 0, 0, 16, 8, 16, 0)] };
    MaterialIcon.ApplyChiselPreview(microStack, microPreview);
    Assert(((Vintagestory.API.Datastructures.IntArrayAttribute)microStack.Attributes["materials"]).value.SequenceEqual(microPreview.BlockIds) &&
        ((Vintagestory.API.Datastructures.IntArrayAttribute)microStack.Attributes["cuboids"]).AsUint.SequenceEqual(microPreview.VoxelCuboids),
        "Chiseled icons must carry the blueprint materials and geometry");
    using (var workspace = new BuildwrightWorkspaceDialog(null!, new BuildwrightModSystem(), "Buildwright"))
    {
        workspace.Focus();
        Assert(workspace.TogglePlayerControl() && workspace.DialogType == EnumDialogType.HUD &&
            !workspace.Focusable && !workspace.Focused && !workspace.CaptureAllInputs() && !workspace.CaptureRawMouse(),
            "Player control must remove the workbench from the game's open dialog count and release input");
        Assert(!workspace.TogglePlayerControl() && workspace.DialogType == EnumDialogType.Dialog &&
            workspace.Focusable && workspace.PrefersUngrabbedMouse, "Window control must restore normal dialog input");
    }
    var map = new System.Drawing.Rectangle(1016, 10, 254, 254);
    var coords = new System.Drawing.Rectangle(1070, 274, 200, 58);
    var below = BuildwrightWorkspaceDialog.PlaceSidePanel(1280, 720, 0, [coords, map]);
    Assert(below.Y >= coords.Bottom + 10 && below.Y + 48 + below.Capacity * 38 <= 720 - 108,
        "Side panel must fit under both right-aligned HUD elements");
    var above = BuildwrightWorkspaceDialog.PlaceSidePanel(1280, 720, 0, [new(1016, 456, 254, 254), new(1070, 10, 200, 58)]);
    Assert(above.Y >= 78 && above.Y + 48 + above.Capacity * 38 <= 446,
        "Side panel must fit above a bottom-right minimap and below the coordinates");
    var beside = BuildwrightWorkspaceDialog.PlaceSidePanel(1280, 540, 0, [map, coords]);
    Assert(beside.X + 320 <= map.Left - 10 && beside.Capacity >= 3, "Short screens must move tools beside the map");
    Assert(BuildwrightWorkspaceDialog.PlaceSidePanel(1280, 720, 0, [new(10, 10, 254, 254)]) ==
        BuildwrightWorkspaceDialog.PlaceSidePanel(1280, 720, 0, []), "A left-hand map should not displace tools");

    var legendHud = new System.Drawing.Rectangle(1060, 355, 220, 250);
    var nextToLegend = BuildwrightWorkspaceDialog.PlaceSidePanel(1280, 720, 0, [coords, map, legendHud]);
    Assert(!new System.Drawing.Rectangle(nextToLegend.X, nextToLegend.Y, 320, 48 + nextToLegend.Capacity * 38)
        .IntersectsWith(legendHud), "Keep the checklist legend visible while the workspace is open");

    Assert(BuildwrightWorkspaceDialog.MenuClearance == 68, "Preserve the original top menu spacing");
    Assert(BuildwrightWorkspaceDialog.ShortcutOffset >= 160 + 8 &&
        BuildwrightWorkspaceDialog.BottomClearance >= BuildwrightWorkspaceDialog.ShortcutOffset +
            BuildwrightWorkspaceDialog.ShortcutHeight + 8, "Keep the toolbar clear of the game's warning and the galleries");
    var wideLibrary = BuildwrightWorkspaceDialog.LibraryLayout(1920, 1080, 1590);
    Assert(wideLibrary.X * 2 + wideLibrary.Width == 1920 && wideLibrary.Y * 2 + wideLibrary.Height == 1080 &&
        wideLibrary.Columns == 5 && wideLibrary.Rows == 3, "Center the library on wide screens with fifteen previews");
    foreach (var (w, h, sideX) in new[] { (1280, 720, below.X), (1280, 540, beside.X), (960, 540, 360), (800, 500, 470) })
    {
        var layout = BuildwrightWorkspaceDialog.LibraryLayout(w, h, sideX);
        Assert(layout.X >= 0 && layout.X + layout.Width + 10 <= sideX && layout.Y >= BuildwrightWorkspaceDialog.MenuClearance &&
            layout.Y + layout.Height <= h - BuildwrightWorkspaceDialog.BottomClearance && layout.CardWidth >= 110 && layout.CardHeight >= 72 && layout.Columns >= 1 && layout.Rows >= 1,
            "Selection preview and gallery must stay clear of file actions, shortcuts and menu");
    }

    var scroll = new BuildwrightWorkspaceDialog.RowScroll { Offset = 20 };
    Assert(scroll.Clamp(7, 3) == 4 && scroll.Clamp(2, 3) == 0, "Clamp scrolling after a search or viewport change");
    for (int side = 310; side <= 1500; side += 17)
    for (int height = 490; height < 1200; height += 13)
    {
        var grid = BuildwrightWorkspaceDialog.LibraryLayout(side + 330, height, side);
        Assert(grid.GridTop + grid.Rows * grid.RowHeight <= grid.Height - 8 &&
            grid.Y + grid.Height <= height - BuildwrightWorkspaceDialog.BottomClearance &&
            grid.CardHeight + (grid.Height < 256 ? 84 : 126) <= grid.Height - 44 && grid.GridX + grid.GridWidth + 12 <= grid.Width - 24 &&
            grid.CardHeight >= 72 && grid.CardWidth >= 110, "Library previews must fit above the folder and beside the scrollbar");
    }
    var codec = new BlueprintCodec();
    var document = new BlueprintDocument
    {
        Metadata = new BlueprintMetadata
        {
            Name = "smoke",
            Author = "Smoke Author",
            DependencyVersions = new() { ["chiseltools"] = "1.17.9" },
            Dimensions = new Int3(3, 2, 4),
            AnchorOffset = new Int3(1, 0, 2),
            Capabilities = new List<string> { "schematic", "blockentities", "chisel-voxels" }
        },
        Schematic = JObject.Parse("{\"GameVersion\":\"1.22.3\",\"SizeX\":3,\"SizeY\":2,\"SizeZ\":4,\"BlockCodes\":{},\"ItemCodes\":{},\"Indices\":[],\"BlockIds\":[],\"BlockEntities\":{}}"),
        BlockEntities = new List<BlockEntityRecord> { new() { Position = new Int3(1, 0, 1), EntityClass = "Test", TreeAscii85 = "payload" } },
        ChiselData = new List<ChiselVoxelData> { new() { Position = new Int3(0, 0, 0), BlockIds = new[] { 1 }, VoxelCuboids = new uint[] { 1, 2 } } }
    };

    var vsbp = Path.Combine(root, "smoke.vsbp");
    codec.Write(vsbp, document);
    var sampleCatalog = CommunityCatalog.Parse("""
        {"page":2,"pages":3,"total":43,"items":[{"id":9,"uploader":"Ada","favorite_count":7,
        "manifest":{"name":"测试建筑","dimensions":{"x":3,"y":2,"z":4},"blockCount":18,
        "requiredMods":[{"id":"chiseltools","version":"1.17.9"}]}}]}
        """);
    Assert(sampleCatalog is { Page: 2, Pages: 3, Total: 43 } && sampleCatalog.Items.Single() is
        { Author: "Ada", Name: "测试建筑", Dimensions: "3×2×4", Favorites: 7, Mods: "chiseltools@1.17.9",
          Link: "https://vintagestory.top/schematics/9" }, "Discourse summary, public URL and dependencies should match");
    Assert(CommunityCatalog.Parse("""{"page":1,"pages":1,"total":0,"items":[]}""").Items.Count == 0,
        "Empty community search should be supported");

    foreach (var (cw, ch) in new[] { (720, 490), (1025, 657), (1280, 720), (1920, 1080), (2561, 1441) })
    {
        var gridOnly = BuildwrightWorkspaceDialog.CommunityLayout(cw, ch, false);
        var siteLayout = BuildwrightWorkspaceDialog.CommunityLayout(cw, ch, true);
        Assert(Math.Abs(2 * gridOnly.X + gridOnly.Width - cw) <= 1 &&
            Math.Abs(2 * siteLayout.X + siteLayout.Width + 10 + siteLayout.DetailWidth - cw) <= 1,
            "Center the visible community panels, including the gap only when details are open");
        Assert((gridOnly.Width, gridOnly.Columns, gridOnly.Rows, gridOnly.Y, gridOnly.Height) ==
            (siteLayout.Width, siteLayout.Columns, siteLayout.Rows, siteLayout.Y, siteLayout.Height),
            "Opening details should shift the grid without moving cards between rows");
        Assert(siteLayout.X + siteLayout.Width + 10 + siteLayout.DetailWidth <= cw && siteLayout.Y + siteLayout.Height <= ch - BuildwrightWorkspaceDialog.BottomClearance &&
            siteLayout.Columns >= 1 && siteLayout.Rows >= 1 && siteLayout.Y >= BuildwrightWorkspaceDialog.MenuClearance,
            "Community rows should stay between the menu and shortcuts");
    }
    for (int columns = 1; columns <= 6; columns++)
    {
        var bar = new BuildwrightWorkspaceDialog.RowScroll();
        bar.Clamp((43 + columns - 1) / columns, 3);
        var visited = new HashSet<int>();
        for (int row = 0; row <= bar.Maximum; row++)
        for (int index = 0; index < Math.Min(columns * 3, 43 - row * columns); index++)
        {
            var (batch, slot) = BuildwrightWorkspaceDialog.CatalogSlot(row, columns, index);
            int id = (batch - 1) * 18 + slot;
            Assert(id == row * columns + index && slot is >= 0 and < 18, "Continuous catalog scroll must cross API batches in order");
            visited.Add(id);
        }
        Assert(visited.Count == 43, "Last partial row must be reachable with every gallery width");
    }
    if (Environment.GetEnvironmentVariable("BUILDWRIGHT_TEST_COMMUNITY") == "1")
    {
        var site = CommunityCatalog.Search("", 1, default).GetAwaiter().GetResult();
        var first = site.Items.First();
        var result = CommunityCatalog.Search(first.Name, 1, default).GetAwaiter().GetResult();
        Assert(result.Items.Any(i => i.Id == first.Id), "Search by published title");
        var preview = CommunityCatalog.Preview(first, default).GetAwaiter().GetResult();
        Assert(preview.Mesh.IndicesCount > 0 && preview.Pixels.Count > 0 &&
            preview.Pixels[0].Length == preview.Atlases[0].Width * preview.Atlases[0].Height * 4,
            "Public preview must include geometry and atlas data");
        Console.WriteLine($"Discourse search and public BWPM/PNG preview passed for {first.Link}.");
    }
    var loaded = codec.Read(vsbp);
    Assert(loaded.Metadata.Dimensions.X == 3 && loaded.Metadata.Dimensions.Z == 4, "VSBP metadata roundtrip failed");
    Assert(BlueprintInspector.FormatDependency(loaded.Metadata, "ChiselTools") == "ChiselTools@1.17.9" &&
        BlueprintInspector.FormatDependency(loaded.Metadata, "unknownmod") == "unknownmod",
        "Dependency versions must roundtrip and unknown versions must not be invented");
    Assert(loaded.Metadata.Author == "Smoke Author",
        "VSBP author roundtrip failed");
    using (var archive = System.IO.Compression.ZipFile.OpenRead(vsbp))
    using (var reader = new StreamReader(archive.GetEntry("manifest.json")!.Open()))
        Assert(!reader.ReadToEnd().Contains("copyrightId", StringComparison.OrdinalIgnoreCase),
            "VSBP manifest must not contain an installation copyright identity");
    Assert(loaded.BlockEntities.Count == 1 && loaded.ChiselData.Count == 1, "VSBP optional entries roundtrip failed");

    var json = Path.Combine(root, "native.json");
    codec.Write(json, document);
    var native = codec.Read(json);
    Assert(native.Schematic["SizeY"]?.Value<int>() == 2, "Native schematic roundtrip failed");
    Assert(native.Metadata.Dimensions.X == 3 && native.Metadata.Dimensions.Z == 4, "Native metadata inference failed");
    Assert(native.Metadata.BlockCount == 0 && native.Metadata.MaterialCount == 0, "Native empty metadata inference failed");

    var exportDirectory = Path.Combine(root, "Exports");
    BlueprintShapeSmoke.Run(Path.Combine(root, "Models"));
    BlueprintPreviewExportSmoke.Run(Path.Combine(root, "Preview"));
    if (Environment.GetEnvironmentVariable("BUILDWRIGHT_TEST_GL") == "1") BlueprintPreviewRenderSmoke.Run();
    SpecialBlockMeshSmoke.Run();
    BlueprintRotationSmoke.Run();
    var nativeExport = BlueprintExporter.Export(exportDirectory, loaded, BlueprintFileKind.NativeJson);
    var duplicateExport = BlueprintExporter.Export(exportDirectory, loaded, BlueprintFileKind.NativeJson);
    Assert(Path.GetFileName(nativeExport) == "smoke.json" && Path.GetFileName(duplicateExport) == "smoke (2).json",
        "One-click exports must choose a name and preserve existing files");
    Assert(JToken.DeepEquals(JObject.Parse(File.ReadAllText(nativeExport)), loaded.Schematic),
        "Native export must contain the unwrapped game schematic");
    var vsbpExport = BlueprintExporter.Export(exportDirectory, loaded, BlueprintFileKind.BuildwrightZip);
    Assert(codec.Read(vsbpExport).ChiselData.Count == 1, "Library VSBP export must retain optional data");
    loaded.Metadata.Name = "子目录/中文蓝图";
    var unicodeExport = BlueprintExporter.Export(exportDirectory, loaded, BlueprintFileKind.NativeJson);
    Assert(Path.GetDirectoryName(unicodeExport) == exportDirectory && File.Exists(unicodeExport),
        "Export names must stay within the export folder and support Unicode");

    var repository = new BlueprintRepository(root, codec);
    repository.Save(document, "backup", BlueprintFileKind.BuildwrightZip);
    var savedSummary = repository.List().Single(item => item.Name == "backup");
    Assert(savedSummary.Author == "Smoke Author",
        "Blueprint library summary must retain author metadata");
    var changed = new BlueprintDocument { Metadata = document.Metadata, Schematic = JObject.Parse("{\"changed\":true}") };
    repository.Save(changed, "backup", BlueprintFileKind.BuildwrightZip, overwrite: true);
    Assert(File.Exists(repository.GetPath("backup") + ".bak"), "Backup was not created");
    repository.Restore("backup");
    Assert(codec.Read(repository.GetPath("backup")).Schematic["SizeX"]?.Value<int>() == 3, "Backup restore failed");

    var transformed = BlueprintTransforms.CellToWorld(new Int3(2, 1, 3), new Int3(1, 0, 1), new Int3(10, 20, 30), 1, MirrorAxis.None);
    Assert(transformed.X == 12 && transformed.Y == 21 && transformed.Z == 29, "Transform rotation failed");
    Assert(ProjectionRaycast.TryFind(new Vec3d(0.5, 0.5, 0.5), new Vec3d(1, 0, 0), 8,
        cell => cell.X == 3 && cell.Y == 0 && cell.Z == 0, out var rayCell, out var rayFace) &&
        rayCell.X == 3 && rayFace == BlockFacing.WEST, "Projection targeting must find the first cell and entry face");
    Assert(!ProjectionRaycast.TryFind(new Vec3d(0.5, 0.5, 0.5), new Vec3d(1, 0, 0), 8,
        cell => cell.X == 3 && cell.Y == 0 && cell.Z == 0, out _, out _,
        cell => cell.X == 2), "A solid block must occlude projected cells behind it");
    Assert(ProjectionRaycast.TryFind(new Vec3d(4.5, 0.5, 0.5), new Vec3d(-1, 0, 0), 8,
        cell => cell.X == 1 && cell.Y == 0 && cell.Z == 0, out var reverseCell, out var reverseFace) &&
        reverseCell.X == 1 && reverseFace == BlockFacing.EAST,
        "Projection targeting must trace negative directions");
    foreach (int turn in Enumerable.Range(0, 4))
    foreach (var mirror in new[] { MirrorAxis.None, MirrorAxis.X, MirrorAxis.Y, MirrorAxis.Z })
    {
        var rayLocalCell = new Int3(2, 3, 4);
        var worldCell = BlueprintTransforms.CellToWorld(rayLocalCell, new Int3(1, 2, 1),
            new Int3(20, 30, 40), turn, mirror);
        var recoveredCell = BlueprintTransforms.WorldToCell(worldCell, new Int3(1, 2, 1),
            new Int3(20, 30, 40), turn, mirror);
        Assert(recoveredCell.X == rayLocalCell.X && recoveredCell.Y == rayLocalCell.Y && recoveredCell.Z == rayLocalCell.Z,
            $"Aimed projected cells must map back after rotation and mirroring ({turn}/{mirror}: {worldCell} -> " +
                $"{recoveredCell})");
    }
    var transformedBounds = BlueprintTransforms.BoxToWorldBounds(new Int3(5, 3, 6), new Int3(4, 0, 5),
        new Int3(10, 20, 30), 1, MirrorAxis.None);
    Assert(transformedBounds.Min.X == 5 && transformedBounds.Max.X == 10 &&
           transformedBounds.Min.Y == 20 && transformedBounds.Max.Y == 22 &&
           transformedBounds.Min.Z == 30 && transformedBounds.Max.Z == 34,
        "Rotated move-preview bounds must preserve a non-minimum anchor");
    var chisel = new ChiselVoxelData { Position = new Int3(0, 0, 0), VoxelCuboids = new uint[] { 0x000ff000 } };
    var rotatedChisel = ChiselTransforms.Transform(chisel, 1, MirrorAxis.None);
    Assert(rotatedChisel.VoxelCuboids.Length == 1 && rotatedChisel.Rotation == 90, "Chisel transform failed");
    var canonicalChisel = new ChiselVoxelData
    {
        BlockIds = new[] { 101, 202 },
        VoxelCuboids = new[]
        {
            ChiselCuboid(0, 0, 0, 8, 16, 16, 0),
            ChiselCuboid(8, 0, 0, 16, 16, 16, 1)
        }
    };
    var equivalentChisel = new ChiselVoxelData
    {
        BlockIds = new[] { 202, 999, 101 },
        VoxelCuboids = new[]
        {
            ChiselCuboid(8, 0, 0, 16, 16, 16, 0),
            ChiselCuboid(0, 8, 0, 8, 16, 16, 2),
            ChiselCuboid(0, 0, 0, 8, 8, 16, 2)
        },
        OriginalVoxelCuboids = new[] { ChiselCuboid(0, 0, 0, 16, 16, 16, 0) }
    };
    Assert(ChiselVoxelComparer.HasSameVoxelMaterials(canonicalChisel, equivalentChisel),
        "Equivalent chisel voxels must ignore cuboid decomposition, ordering, and material table ordering");
    equivalentChisel.VoxelCuboids[0] = ChiselCuboid(8, 0, 0, 15, 16, 16, 0);
    Assert(!ChiselVoxelComparer.HasSameVoxelMaterials(canonicalChisel, equivalentChisel),
        "A genuine chisel voxel difference must fail strict comparison");
    var classifiedExpected = new ChiselVoxelData
    {
        BlockIds = new[] { 10, 20 },
        VoxelCuboids = new[]
        {
            ChiselCuboid(0, 0, 0, 1, 1, 1, 0),
            ChiselCuboid(1, 0, 0, 2, 1, 1, 1)
        }
    };
    var classifiedActual = new ChiselVoxelData
    {
        BlockIds = new[] { 20 },
        VoxelCuboids = new[]
        {
            ChiselCuboid(0, 0, 0, 1, 1, 1, 0),
            ChiselCuboid(2, 0, 0, 3, 1, 1, 0)
        }
    };
    CheckCarvingGuide();
    CheckPortfolio(root, canonicalChisel);
    ProjectionPlacementSmoke.Run();
    var classifiedSnapshot = ChiselVoxelComparer.CreateSnapshot(classifiedExpected);
    var classifiedDiff = ChiselVoxelComparer.GetDifferences(classifiedSnapshot, classifiedActual);
    Assert(classifiedDiff.Count == 3
           && classifiedDiff.Count(item => item.Kind == ChiselVoxelDiffKind.Material) == 1
           && classifiedDiff.Count(item => item.Kind == ChiselVoxelDiffKind.Missing) == 1
           && classifiedDiff.Count(item => item.Kind == ChiselVoxelDiffKind.Extra) == 1,
        "Chisel differences must distinguish material, missing, and extra voxels");
    var diff = new DiffEngine().Compare(new[] { (new Int3(0, 0, 0), (string?)"game:stone") },
        new Dictionary<(int X, int Y, int Z), string?> { [(0, 0, 0)] = "game:stone" }, MatchingMode.Strict);
    Assert(diff.MissingCount == 0 && diff.WrongCount == 0 && diff.ExtraCount == 0, "Diff smoke failed");
    var mediumDiff = new DiffEngine().Compare(new[] { (new Int3(0, 0, 0), (string?)"game:stone-north") },
        new Dictionary<(int X, int Y, int Z), string?> { [(0, 0, 0)] = "game:stone-east" }, MatchingMode.Medium);
    Assert(mediumDiff.MatchedCount == 1, "Cached medium matching must still ignore orientation suffixes");
    var environmentalCoverDiff = new DiffEngine().Compare(
        new[] { (new Int3(0, 0, 0), (string?)"game:woodenfence-oak-ew-snow") },
        new Dictionary<(int X, int Y, int Z), string?> { [(0, 0, 0)] = "game:woodenfence-oak-empty-free" }, MatchingMode.Medium);
    Assert(environmentalCoverDiff.MatchedCount == 1,
        "Medium matching must ignore free/snow environmental cover variants");
    var strictDirectionalDiff = new DiffEngine().Compare(new[] { (new Int3(0, 0, 0), (string?)"game:stone-north") },
        new Dictionary<(int X, int Y, int Z), string?> { [(0, 0, 0)] = "game:stone-east" }, MatchingMode.Strict);
    Assert(strictDirectionalDiff.WrongCount == 1, "Strict matching must still require the full block code");
    var lockedPosition = BlueprintTransforms.CellToWorld(new Int3(2, 0, 1), new Int3(1, 0, 1), new Int3(100, 64, 200), 1, MirrorAxis.None);
    var lockedDiff = new DiffEngine().Compare(new[] { (lockedPosition, (string?)"game:stone") },
        new Dictionary<(int X, int Y, int Z), string?> { [(lockedPosition.X, lockedPosition.Y, lockedPosition.Z)] = "game:stone" }, MatchingMode.Strict);
    Assert(lockedDiff.MatchedCount == 1 && lockedDiff.ExtraCount == 0, "Locked projection coordinates must compare in world space");
    var emptyCell = new DiffEngine().Compare(Array.Empty<(Int3 Position, string? ExpectedCode)>(),
        new Dictionary<(int X, int Y, int Z), string?> { [(1, 1, 1)] = null }, MatchingMode.Strict);
    Assert(emptyCell.ExtraCount == 0, "Empty blueprint cells must not count as extras");

    var requirements = MaterialCounter.CountRequired(new[] { "game:stone-north", "game:stone-south", "game:plank-oak" }, MatchingMode.Medium);
    MaterialCounter.MergeInventory(new[] { ("game:stone-east", 1), ("game:plank-oak", 3) }, requirements, MatchingMode.Medium);
    Assert(requirements.Single(x => x.Code == "stone").Completed == 1, "Material inventory matching failed");

    var safeName = BlueprintRepository.SanitizeName("  house:one?  ");
    Assert(!safeName.Contains(':') && !safeName.Contains('?'), "Blueprint filename sanitization failed");

    var terrainProjectionType = typeof(BlueprintCodec).Assembly.GetType("Buildwright.Client.BlueprintTerrainProjection")!;
    var requiresTerrainPipeline = terrainProjectionType.GetMethod("RequiresTerrainPipeline",
        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
    var topSoil = new Block { DrawType = EnumDrawType.TopSoil, RenderPass = EnumChunkRenderPass.TopSoil };
    var seasonalPlant = new Block
    {
        DrawType = EnumDrawType.Cross,
        RenderPass = EnumChunkRenderPass.BlendNoCull,
        ShapeUsesColormap = true,
        Frostable = true
    };
    var liquid = new Block { DrawType = EnumDrawType.Liquid, RenderPass = EnumChunkRenderPass.Liquid };
    Assert(!(bool)requiresTerrainPipeline.Invoke(null, new object[] { topSoil })!
           && !(bool)requiresTerrainPipeline.Invoke(null, new object[] { seasonalPlant })!
           && (bool)requiresTerrainPipeline.Invoke(null, new object[] { liquid })!,
        "TopSoil and seasonal plants must remain in the alpha-aware per-layer mesh while liquids use the native pipeline");

    var clipToVisibleLayers = terrainProjectionType.GetMethod("ClipToVisibleLayers",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    var nativeMesh = new MeshData(8, 12)
    {
        VerticesPerFace = 4,
        IndicesPerFace = 6,
        xyz = new float[]
        {
            0, 0, 0, 1, 0, 0, 1, 1, 1, 0, 1, 1,
            0, 1, 0, 1, 1, 0, 1, 2, 1, 0, 2, 1
        },
        Indices = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 },
        CustomInts = new CustomMeshDataPartInt(8)
        {
            Count = 8,
            InterleaveSizes = new[] { 1 },
            InterleaveOffsets = new[] { 0 },
            InterleaveStride = 4
        }
    };
    nativeMesh.SetVerticesCount(8);
    nativeMesh.SetIndicesCount(12);
    var clippedNativeMesh = (MeshData)clipToVisibleLayers.Invoke(null, new object[] { nativeMesh, 0, 1 })!;
    Assert(ReferenceEquals(nativeMesh, clippedNativeMesh) && clippedNativeMesh.IndicesCount == 6
           && clippedNativeMesh.CustomInts.Count == 8,
        "Native layer clipping must preserve custom vertex buffers and filter only the index buffer");
    clippedNativeMesh.Dispose();

    var ghostMeshType = typeof(BlueprintCodec).Assembly.GetType("Buildwright.Client.BuildwrightGhostMesh")!;
    var normalizeCubeFace = ghostMeshType.GetMethod("NormalizeCubeFace",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    foreach (var facing in BlockFacing.ALLFACES)
    {
        var face = CubeMeshUtil.GetCubeFace(facing);
        normalizeCubeFace.Invoke(null, new object[] { face });
        for (var vertex = 0; vertex < face.VerticesCount; vertex++)
        for (var axis = 0; axis < 3; axis++)
            Assert(face.xyz[vertex * 3 + axis] is >= 0f and <= 1f,
                "TopSoil overlay faces must remain inside one block-local 0..1 cell");
        face.Dispose();
    }
    var shouldBuildTopSoilFace = ghostMeshType.GetMethod("ShouldBuildTopSoilFace",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    var localCell = new Int3(0, 0, 0);
    var opaqueNorthNeighbor = new Dictionary<(int X, int Y, int Z), Block>
    {
        [(0, 0, -1)] = new Block()
    };
    Assert((bool)shouldBuildTopSoilFace.Invoke(null,
               new object[] { BlockFacing.UP, localCell, opaqueNorthNeighbor })!
           && !(bool)shouldBuildTopSoilFace.Invoke(null,
               new object[] { BlockFacing.DOWN, localCell, opaqueNorthNeighbor })!
           && !(bool)shouldBuildTopSoilFace.Invoke(null,
               new object[] { BlockFacing.NORTH, localCell, opaqueNorthNeighbor })!,
        "TopSoil coverage must render only on upward or horizontally exposed faces");
    var mapTopSoilV = ghostMeshType.GetMethod("MapTopSoilV",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    Assert((float)mapTopSoilV.Invoke(null, new object[] { BlockFacing.NORTH, 0f })! == 1f
           && (float)mapTopSoilV.Invoke(null, new object[] { BlockFacing.NORTH, 1f })! == 0f
           && (float)mapTopSoilV.Invoke(null, new object[] { BlockFacing.UP, 0f })! == 0f,
        "TopSoil side coverage must flip V while the top face keeps its original orientation");
    var applyMappedFaceTints = ghostMeshType.GetMethod("ApplyMappedFaceTints",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    var mappedMesh = new MeshData(8, 12).WithColorMaps();
    mappedMesh.SetVerticesCount(8);
    mappedMesh.VerticesPerFace = 4;
    mappedMesh.ColorMapIdsCount = 2;
    mappedMesh.ClimateColorMapIds[0] = 1;
    mappedMesh.ClimateColorMapIds[1] = 2;
    Array.Fill(mappedMesh.Rgba, byte.MaxValue);
    System.Func<byte, byte, byte[]?> faceTint = (climate, _) => climate == 1
        ? new byte[] { 200, 100, 50, 255 }
        : new byte[] { 20, 180, 240, 255 };
    applyMappedFaceTints.Invoke(null, new object[] { mappedMesh, faceTint });
    Assert(mappedMesh.Rgba[0] == 200 && mappedMesh.Rgba[1] == 100 && mappedMesh.Rgba[2] == 50
           && mappedMesh.Rgba[16] == 20 && mappedMesh.Rgba[17] == 180 && mappedMesh.Rgba[18] == 240,
        "Seasonal plant meshes must apply the color maps recorded on each shape face");
    mappedMesh.Dispose();

    var beamGuideType = typeof(BlueprintCodec).Assembly.GetType("Buildwright.Client.BuildwrightSupportBeamGuideMesh")!;
    var resolveBeamFace = beamGuideType.GetMethod("ResolveStartFace",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    Assert(ReferenceEquals(resolveBeamFace.Invoke(null, new object[] { new Vec3f(0, 0.5f, 0.5f), BlockFacing.EAST.Index }),
               BlockFacing.WEST)
           && ReferenceEquals(resolveBeamFace.Invoke(null, new object[] { new Vec3f(1, 0.5f, 0.5f), BlockFacing.EAST.Index }),
               BlockFacing.EAST)
           && ReferenceEquals(resolveBeamFace.Invoke(null, new object[] { new Vec3f(0.5f), BlockFacing.UP.Index }),
               BlockFacing.UP),
        "Support beam guides must derive the actual host-cell face before falling back to FacingIndex");
    var inferBeamGrid = beamGuideType.GetMethod("InferGridSize",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    Assert((int)inferBeamGrid.Invoke(null, new object[] { new Vec3f(0, 0.25f, 0.5f) })! == 4
           && (int)inferBeamGrid.Invoke(null, new object[] { new Vec3f(0, 0.0625f, 0.5f) })! == 16,
        "Support beam guide grid must infer quarter and sixteenth placement precision");
    var resolveEndFace = beamGuideType.GetMethod("ResolveEndFace",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    Assert(ReferenceEquals(resolveEndFace.Invoke(null,
               new object[] { new Vec3f(0, 0.25f, 0.5f), new Vec3f(3, 1.25f, 0.5f) }), BlockFacing.WEST)
           && ReferenceEquals(resolveEndFace.Invoke(null,
               new object[] { new Vec3f(1, 0.5f, 0.5f), new Vec3f(-2, 0.5f, 0.5f) }), BlockFacing.EAST),
        "Support beam endpoint guides must face back toward the beam on the dominant snapped boundary");
    var intersectGuidePlane = beamGuideType.GetMethod("TryIntersectGuidePlane",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    object?[] rayArgs =
    {
        new Vec3f(-2, 0.37f, 0.62f), new Vec3f(1, 0, 0), new Int3(0, 0, 0),
        new Vec3f(0, 0.25f, 0.5f), BlockFacing.WEST, new Vec3f(), 0f
    };
    Assert((bool)intersectGuidePlane.Invoke(null, rayArgs)!,
        "Crosshair ray must intersect a visible support beam guide face");
    var guideIntersection = (Vec3f)rayArgs[5]!;
    var snapGuideGrid = beamGuideType.GetMethod("SnapToGuideGrid",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    var snappedGuide = (Vec3f)snapGuideGrid.Invoke(null, new object[]
    {
        guideIntersection, new Int3(0, 0, 0), new Vec3f(0, 0.25f, 0.5f), BlockFacing.WEST, 4
    })!;
    Assert(MathF.Abs(snappedGuide.X) < 0.001f && MathF.Abs(snappedGuide.Y - 0.25f) < 0.001f
           && MathF.Abs(snappedGuide.Z - 0.5f) < 0.001f,
        "Crosshair guide highlighting must snap the hit to the placement grid on the selected face");
    var projectCursorHit = beamGuideType.GetMethod("TryProjectCursorHit",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    object?[] cursorArgs =
    {
        new Vec3f(-0.03f, 0.37f, 0.62f), new Int3(0, 0, 0), new Vec3f(0, 0.25f, 0.5f),
        BlockFacing.WEST, new Vec3f()
    };
    Assert((bool)projectCursorHit.Invoke(null, cursorArgs)!
           && MathF.Abs(((Vec3f)cursorArgs[4]!).X) < 0.001f,
        "A real block-selection hit near the guide face must override the fallback camera ray precisely");
    var resolveGameStart = beamGuideType.GetMethod("TryResolveGameStartPoint",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    object?[] solidStartArgs =
    {
        new BlockPos(10, 20, 30), new Vec3d(1, 0.26, 0.49), BlockFacing.EAST,
        false, 0, false, 6000, 4, new Vec3d()
    };
    Assert((bool)resolveGameStart.Invoke(null, solidStartArgs)!,
        "Support beam placement guide must accept a free adjacent host cell");
    var solidStart = (Vec3d)solidStartArgs[8]!;
    Assert(Math.Abs(solidStart.X - 11) < 0.001 && Math.Abs(solidStart.Y - 20.25) < 0.001
           && Math.Abs(solidStart.Z - 30.5) < 0.001,
        "Support beam guide must reproduce the game's adjacent-cell startPos and snapped startOffset");
    object?[] replaceableStartArgs =
    {
        new BlockPos(10, 20, 30), new Vec3d(0.31, 0.62, 1), BlockFacing.SOUTH,
        false, 6000, false, 0, 16, new Vec3d()
    };
    Assert((bool)resolveGameStart.Invoke(null, replaceableStartArgs)!,
        "Support beam placement guide must accept the selected replaceable host cell");
    var replaceableStart = (Vec3d)replaceableStartArgs[8]!;
    Assert(Math.Abs(replaceableStart.X - 10.3125) < 0.001 && Math.Abs(replaceableStart.Y - 20.625) < 0.001
           && Math.Abs(replaceableStart.Z - 31) < 0.001,
        "Support beam guide must use Ctrl's sixteenth-grid precision exactly");
    object?[] blockedStartArgs =
    {
        new BlockPos(10, 20, 30), new Vec3d(1, 0.5, 0.5), BlockFacing.EAST,
        false, 0, false, 0, 4, new Vec3d()
    };
    Assert(!(bool)resolveGameStart.Invoke(null, blockedStartArgs)!,
        "Support beam placement guide must reject the same blocked adjacent cell as the game");

    var beamTree = new Vintagestory.API.Datastructures.TreeAttribute();
    beamTree.SetBytes("beams", SerializerUtil.Serialize(new[]
    {
        new PlacedBeam
        {
            Start = new Vec3f(0, 0.25f, 0.5f),
            End = new Vec3f(3, 1.25f, 0.5f),
            FacingIndex = BlockFacing.EAST.Index
        }
    }));
    var captureType = typeof(BlueprintCodec).Assembly.GetType("Buildwright.Client.BlockEntityCapture")!;
    var encodeTree = captureType.GetMethod("EncodeTree",
        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
    var beamDocument = new BlueprintDocument
    {
        BlockEntities = new List<BlockEntityRecord>
        {
            new()
            {
                Position = new Int3(2, 3, 4),
                TreeAscii85 = (string)encodeTree.Invoke(null, new object[] { beamTree })!
            }
        }
    };
    var readBeamGuides = beamGuideType.GetMethod("ReadGuides",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    var parsedGuides = (System.Collections.ICollection)readBeamGuides.Invoke(null,
        new object?[] { beamDocument, null })!;
    Assert(parsedGuides.Count == 1, "Support beam guide extraction must decode the captured beams payload");
    var findGuide = beamGuideType.GetMethod("FindMatchingGuideIndex",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    var guideList = parsedGuides;
    Assert((int)findGuide.Invoke(null, new object[]
        {
            guideList, new Vec3f(2, 3.25f, 4.5f), new Vec3f(5, 4.25f, 4.5f), 8
        })! == 0,
        "Support beam end-stage guide must select the blueprint beam from the game's locked start and end");
    var beamComparerType = typeof(BlueprintCodec).Assembly.GetType("Buildwright.Client.SupportBeamDataComparer")!;
    var compareBeams = beamComparerType.GetMethod("AreEquivalent",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    var expectedBeamSet = new[]
    {
        new PlacedBeam { Start = new Vec3f(0, 0.25f, 0.5f), End = new Vec3f(3, 1.25f, 0.5f), BlockId = 1, FacingIndex = BlockFacing.EAST.Index },
        new PlacedBeam { Start = new Vec3f(0.5f, 0, 0.5f), End = new Vec3f(0.5f, 2, 0.5f), BlockId = 2, FacingIndex = BlockFacing.UP.Index }
    };
    var actualBeamSet = new[]
    {
        new PlacedBeam { Start = new Vec3f(0.5f, 0, 0.5f), End = new Vec3f(0.5f, 2.0005f, 0.5f), BlockId = 22, FacingIndex = BlockFacing.UP.Index },
        new PlacedBeam { Start = new Vec3f(0, 0.25f, 0.5f), End = new Vec3f(3.0005f, 1.25f, 0.5f), BlockId = 11, FacingIndex = BlockFacing.EAST.Index }
    };
    var codeById = new System.Func<int, string?>(id => id switch
    {
        1 or 11 => "game:oakbeam",
        2 or 22 => "game:oakbeam-thin",
        _ => null
    });
    Assert((bool)compareBeams.Invoke(null, new object[] { expectedBeamSet, actualBeamSet, codeById, codeById })!,
        "Support beam strict comparison must ignore array order, numeric id remapping, and tiny serialization drift");
    actualBeamSet[1].FacingIndex = BlockFacing.WEST.Index;
    Assert(!(bool)compareBeams.Invoke(null, new object[] { expectedBeamSet, actualBeamSet, codeById, codeById })!,
        "Support beam strict comparison must retain the placed start face");
    var transformBeamPoint = beamComparerType.GetMethod("TransformPoint",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    var rotatedOnly = (Vec3f)transformBeamPoint.Invoke(null,
        new object[] { new Vec3f(0, 0.25f, 0.5f), 1, MirrorAxis.X })!;
    var mirroredOnly = (Vec3f)transformBeamPoint.Invoke(null,
        new object[] { new Vec3f(0, 0.25f, 0.5f), 0, MirrorAxis.X })!;
    var transformFacing = beamComparerType.GetMethod("TransformFacingIndex",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    var rotatedFacing = (int)transformFacing.Invoke(null,
        new object[] { BlockFacing.EAST.Index, 1, MirrorAxis.None })!;
    Assert(MathF.Abs(rotatedOnly.X - 0.5f) < 0.001f && MathF.Abs(rotatedOnly.Z) < 0.001f
           && MathF.Abs(mirroredOnly.X - 1f) < 0.001f,
        "Support beam transforms must apply the projection mirror before rotation");
    Assert(rotatedFacing == BlockFacing.NORTH.Index,
        "Support beam facing must rotate with the transformed beam geometry");
    var exactPacket = new ExactSupportBeamPlacementRequest
    {
        RequestId = "exact-test",
        ProtocolVersion = 2,
        Dimension = 7,
        SchematicJson = "{\"SizeX\":1}",
        AnchorX = 10,
        AnchorY = 20,
        AnchorZ = 30,
        AnchorOffsetX = 1,
        AnchorOffsetY = 2,
        AnchorOffsetZ = 3,
        RotationQuarterTurns = 1,
        MirrorAxis = 2,
        OnlyMissing = true,
        ClearExtra = true
    };
    using (var packetStream = new MemoryStream())
    {
        ProtoBuf.Serializer.Serialize(packetStream, exactPacket);
        packetStream.Position = 0;
        var decodedPacket = ProtoBuf.Serializer.Deserialize<ExactSupportBeamPlacementRequest>(packetStream);
        Assert(decodedPacket.RequestId == exactPacket.RequestId && decodedPacket.Dimension == 7
               && decodedPacket.RotationQuarterTurns == 1 && decodedPacket.MirrorAxis == 2
               && decodedPacket.OnlyMissing && decodedPacket.ClearExtra,
            "Exact support beam protocol must preserve placement and transform fields");
    }

    Assert(DiffMark.Classify(new DiffCell { Kind = DiffKind.Wrong, Detail = "BlockEntity data differs" }, MatchingMode.Strict) == MarkKind.Data
        && DiffMark.Classify(new DiffCell { Kind = DiffKind.Wrong, Detail = "Chisel voxel data differs" }, MatchingMode.Strict) == MarkKind.Carving
        && DiffMark.Classify(new DiffCell { Kind = DiffKind.Wrong, ExpectedCode = "game:stone", ActualCode = "game:soil" }, MatchingMode.Strict) == MarkKind.Wrong,
        "Block, entity and carving errors need distinct marks");
    var facingError = new DiffCell { Kind = DiffKind.Wrong, ExpectedCode = "game:stairs-oak-east", ActualCode = "game:stairs-oak-west" };
    Assert(DiffMark.Classify(facingError, MatchingMode.Strict) == MarkKind.Direction
        && DiffMark.Classify(facingError, MatchingMode.Medium) != MarkKind.Direction,
        "Only strict comparison marks orientation errors");
    foreach (var mode in Enum.GetValues<MatchingMode>())
    {
        var keys = BuildwrightHud.LegendRows(mode, GhostDisplayMode.Full, true);
        Assert(keys.Contains(MarkKind.Suggestion) && keys.Contains(MarkKind.Mixed) && keys.Contains(MarkKind.Selected)
            && keys.Contains(MarkKind.Carving) == (mode == MatchingMode.Strict)
            && keys.Contains(MarkKind.Direction) == (mode == MatchingMode.Strict),
            "Carving assistance works independently of the comparison mode");
        Assert(BuildwrightHud.LegendRows(mode, GhostDisplayMode.Missing, false)
            .SequenceEqual([MarkKind.Missing]), "Missing filter should hide wrong-block legend entries");
        Assert(!BuildwrightHud.LegendRows(mode, GhostDisplayMode.Wrong, false)
            .Contains(MarkKind.Missing), "Wrong filter should hide missing-block markers");
    }
    foreach (var mirror in Enum.GetValues<MirrorAxis>())
    for (int rotation = 0; rotation < 4; rotation++)
    {
        var clipCell = new Int3(3, 5, 7);
        var pivot = new Int3(2, 9, 3);
        var basePos = new Int3(88, 61, -26);
        var mapped = BlueprintTransforms.CellToWorld(clipCell, pivot, basePos, rotation, mirror);
        var recovered = BlueprintTransforms.WorldToCell(mapped, pivot, basePos, rotation, mirror);
        Assert((recovered.X, recovered.Y, recovered.Z) == (3, 5, 7), "Clipping must invert all placement transforms");
    }

    Assert(BuildwrightToolModes.Count == 10, "Tool mode count must include the disabled pass-through mode");
    Assert((int)BuildwrightToolMode.Rebuild == 8 && (int)BuildwrightToolMode.Disabled == 9,
        "Adding tool modes must preserve persisted values for the original nine modes");
    Assert(!BuildwrightToolMode.Disabled.IsExecutable(), "Disabled tool mode must not execute an operation");
    var survivalModes = new List<BuildwrightToolMode>();
    var survivalMode = BuildwrightToolMode.AreaSelection;
    for (var i = 0; i < BuildwrightToolModes.Count; i++)
    {
        survivalModes.Add(survivalMode);
        survivalMode = survivalMode.Cycle(forward: true, creative: false);
    }
    Assert(!survivalModes.Any(mode => mode.IsCreativeOnly()), "Survival mode cycling must skip creative-only modes");
    Assert(survivalModes.Contains(BuildwrightToolMode.Disabled), "Disabled tool mode must be available in Survival");
    var creativeMode = BuildwrightToolMode.AreaSelection;
    for (var i = 0; i < BuildwrightToolModes.Count; i++) creativeMode = creativeMode.Cycle(forward: true, creative: true);
    Assert(creativeMode == BuildwrightToolMode.AreaSelection, "Creative tool mode cycle must wrap after ten modes");

    var selection = new SelectionState();
    selection.SetCorner1(new BlockPos(0, 0, 0), BlockFacing.NORTH);
    selection.SetCorner2(new BlockPos(2, 2, 2));
    Assert(selection.SelectedCorner == 2, "Setting the second corner must select it for adjustment");
    selection.NudgeSelectedCorner(BlockFacing.EAST, 1);
    Assert(selection.Min!.X == 0 && selection.Max!.X == 3 && selection.Anchor!.X == 0,
        "Nudging corner 2 must preserve corner 1 and expand the selection");
    selection.SelectCorner(1);
    selection.NudgeSelectedCorner(BlockFacing.WEST, 1);
    Assert(selection.Min!.X == -1 && selection.Max!.X == 3 && selection.Anchor!.X == -1,
        "Nudging corner 1 must preserve corner 2 and move the anchor");
    selection.Nudge(BlockFacing.UP, 2);
    Assert(selection.Min!.Y == 2 && selection.Max!.Y == 4 && selection.Anchor!.Y == 2,
        "Nudging the complete selection must include the anchor");
    var moveSelection = new SelectionState();
    moveSelection.SetCorner1(new BlockPos(4, 2, 6), BlockFacing.NORTH);
    moveSelection.SetCorner2(new BlockPos(0, 4, 1));
    moveSelection.MoveToAnchor(new BlockPos(10, 20, 30));
    Assert(moveSelection.Anchor!.X == 10 && moveSelection.Anchor.Y == 20 && moveSelection.Anchor.Z == 30,
        "Moving a selection must place its anchor at the requested target");
    Assert(moveSelection.Min!.X == 6 && moveSelection.Max!.X == 10 &&
           moveSelection.Min.Y == 20 && moveSelection.Max.Y == 22 &&
           moveSelection.Min.Z == 25 && moveSelection.Max.Z == 30,
        "Moving a selection must preserve its bounds relative to a non-minimum anchor");
    Assert(moveSelection.AnchorFace == BlockFacing.NORTH && moveSelection.SelectedCorner == 2,
        "Moving a selection must preserve its anchor face and selected corner");
    moveSelection.SetTransformedBounds(new BlockPos(10, 20, 30), BlockFacing.EAST,
        new BlockPos(5, 20, 30), new BlockPos(10, 22, 34));
    var transformedOpposite = moveSelection.GetCorner(2)!;
    Assert(transformedOpposite.X == 5 && transformedOpposite.Y == 22 && transformedOpposite.Z == 34,
        "A transformed move must keep the selection opposite corner across mixed min/max axes");
    Assert(moveSelection.AnchorFace == BlockFacing.EAST,
        "A transformed move must retain its transformed anchor facing");

    var smallHighlight = SelectionHighlightSampler.Build(new Int3(0, 0, 0), new Int3(9, 9, 9), 32768);
    Assert(smallHighlight.Count == 1000 && smallHighlight.Any(point => point.X == 5 && point.Y == 5 && point.Z == 5),
        "Small selections must retain full-volume highlighting");
    var largeHighlight = SelectionHighlightSampler.Build(new Int3(0, 0, 0), new Int3(199, 99, 199), 32768);
    Assert(largeHighlight.Count <= 32768, "Large selection highlighting exceeded its fixed budget");
    Assert(largeHighlight.Any(point => point.Z == 0 && point.X > 0 && point.X < 199 && point.Y > 0 && point.Y < 99),
        "Large selection highlighting must sample face interiors instead of only edges");
    Assert(largeHighlight.Any(point => point.X == 0 && point.Y == 0 && point.Z == 0) &&
           largeHighlight.Any(point => point.X == 199 && point.Y == 99 && point.Z == 199),
        "Large selection highlighting must retain all corners");

    repository.CreateDirectory("", "projects");
    repository.SavePath("projects/edit.vsbp", document, overwrite: false);
    Assert(repository.ListEntries("projects").Single().Summary?.RelativePath == "projects/edit.vsbp", "Folder listing failed");
    var copiedPath = repository.Copy("projects/edit.vsbp", "");
    Assert(copiedPath.EndsWith(".vsbp", StringComparison.OrdinalIgnoreCase) && File.Exists(repository.ResolveRelativePath(copiedPath)), "Library copy failed");
    var renamedPath = repository.Rename(copiedPath, "renamed");
    Assert(renamedPath == "renamed.vsbp", "Library rename failed");
    var savedPath = repository.SaveInFolder(codec.Read(vsbp), "bridge", "projects");
    var versionedPath = repository.Rename(savedPath, "bridge.1.2.vsbp");
    Assert(versionedPath == "projects/bridge.1.2.vsbp" && repository.LoadPath(versionedPath).Metadata.Name == "bridge.1.2",
        "Rename must preserve the folder, dots in the name, and update the manifest");
    bool conflict = false;
    try { repository.Rename(versionedPath, "edit"); } catch (IOException) { conflict = true; }
    Assert(conflict && File.Exists(repository.ResolveRelativePath(versionedPath)), "Rename must protect existing files");
    repository.DeleteFile(versionedPath);
    Assert(!File.Exists(repository.ResolveRelativePath(versionedPath)), "Delete only the requested blueprint");
    var escaped = false;
    try { repository.ResolveRelativePath("..\\outside.vsbp"); } catch (ArgumentException) { escaped = true; }
    Assert(escaped, "Repository allowed path traversal");

    var editable = new BlueprintDocument
    {
        Metadata = new BlueprintMetadata { Name = "edit", Dimensions = new Int3(3, 2, 3), AnchorOffset = new Int3(1, 0, 1) },
        Schematic = JObject.Parse("{\"SizeX\":3,\"SizeY\":2,\"SizeZ\":3,\"BlockCodes\":{\"1\":\"game:stone\",\"2\":\"game:oakplanks\"},\"Indices\":[0,1049601],\"BlockIds\":[1,2],\"DecorIndices\":[0],\"DecorIds\":[1],\"BlockEntities\":{\"0\":\"tree\"}}"),
        BlockEntities = new List<BlockEntityRecord> { new() { Position = new Int3(0, 0, 0), TreeAscii85 = "tree" } },
        ChiselData = new List<ChiselVoxelData> { new() { Position = new Int3(1, 1, 1), BlockIds = new[] { 1 }, VoxelCuboids = new uint[] { 3 } } }
    };
    BlueprintEditor.Extend(editable, BlueprintSide.West, 1);
    Assert(BlueprintEditor.Dimensions(editable).X == 4 && editable.Metadata.AnchorOffset.X == 2, "Negative-side extend did not move anchor");
    BlueprintEditor.Crop(editable, new Int3(1, 0, 0), new Int3(4, 2, 3));
    Assert(BlueprintEditor.Dimensions(editable).X == 3 && editable.BlockEntities.Single().Position.X == 0, "Crop did not move BlockEntity coordinates");
    Assert(BlueprintEditor.ReplaceMaterial(editable, "game:stone", "game:granite") == 1, "Material mapping replacement failed");
    var changedBlueprint = new BlueprintDocument { Metadata = new BlueprintMetadata { Dimensions = new Int3(3, 2, 3) }, Schematic = (JObject)editable.Schematic.DeepClone(), ChiselData = editable.ChiselData };
    ((JArray)changedBlueprint.Schematic["BlockIds"]!)[0] = 2;
    var blueprintDiff = BlueprintEditor.Diff(editable, changedBlueprint);
    Assert(blueprintDiff.ChangedCount == 1, "Blueprint-to-blueprint diff failed");

    Console.WriteLine("Buildwright core smoke tests passed.");
}
finally
{
    try { Directory.Delete(root, true); } catch { }
}

static void CheckPortfolio(string root, ChiselVoxelData source)
{
    var target = ChiselTransforms.Transform(source, 1, MirrorAxis.X);
    string[] codes = ["game:rock-granite", "game:rock-basalt"];
    string? Resolve(int id) => id switch { 101 => codes[0], 202 => codes[1], _ => null };
    var shape = ChiselPortfolio.Create(target, Resolve)!;
    Assert(shape.ContentKey != ChiselPortfolio.Create(source, Resolve)!.ContentKey, "Respect projected rotation and mirror");
    var folder = Directory.CreateDirectory(Path.Combine(root, ChiselPortfolio.DirectoryName)).FullName;
    foreach (var badName in new[] { "", " ", "..", "../bad", @"..\bad", "NUL", "LPT1.txt", "foo.", "a:b", "test.vox", new string('字', 86) })
        Assert(!ChiselPortfolio.ValidName(badName), $"Invalid portfolio name: {badName}");
    Assert(!Directory.EnumerateFileSystemEntries(folder).Any(), "Preparing a shape must not save it");
    const string name = "花岗岩屋檐 东";
    Assert(shape.TrySave(folder, name), "Save under the entered name");
    var path = Path.Combine(folder, name);
    var xml = System.Xml.Linq.XElement.Load(path);
    var voxels = Convert.FromBase64String(xml.Element("voxeldata")!.Value);
    var materials = Convert.FromBase64String(xml.Element("matdata")!.Value);
    Assert(xml.Name == "PantographData" && (string?)xml.Element("name") == name &&
        xml.Element("blockcodes")!.Elements("string").Select(x => x.Value).SequenceEqual(codes) &&
        SerializerUtil.Deserialize<List<uint>>(voxels).SequenceEqual(target.VoxelCuboids) &&
        SerializerUtil.Deserialize<List<int>>(materials).SequenceEqual(target.BlockIds) &&
        SerializerUtil.Deserialize<int[]>(materials).SequenceEqual(target.BlockIds),
        "Portfolio browser and load command must recover the same geometry and ordered palette");
    if (Environment.GetEnvironmentVariable("BUILDWRIGHT_CHISELTOOLS_ASSEMBLY") is { Length: > 0 } dll)
    {
        var type = System.Reflection.Assembly.LoadFrom(dll).GetType("chisel.src.PantographData", true)!;
        using var reader = File.OpenText(path);
        var data = new System.Xml.Serialization.XmlSerializer(type).Deserialize(reader)!;
        Assert((string?)type.GetField("name")!.GetValue(data) == name &&
            ((byte[])type.GetField("voxeldata")!.GetValue(data)!).SequenceEqual(voxels) &&
            ((byte[])type.GetField("matdata")!.GetValue(data)!).SequenceEqual(materials) &&
            ((string[])type.GetField("blockcodes")!.GetValue(data)!).SequenceEqual(codes),
            "ChiselTools must be able to read a Buildwright portfolio entry");
        Console.WriteLine("Portfolio XML passed using " + type.Assembly.FullName);
    }
    target.BlockIds = [32, 54];
    var remapped = ChiselPortfolio.Create(target, id => id == 32 ? codes[0] : codes[1])!;
    Assert(shape.ContentKey == remapped.ContentKey && !remapped.TrySave(folder, name), "Do not overwrite an existing shape");
    Assert(remapped.TrySave(folder, "屋檐") && Directory.GetFiles(folder).Length == 2, "Allow a second name for the same shape");
    File.WriteAllText(path, "<other/>");
    Assert(!shape.TrySave(folder, name) && File.ReadAllText(path) == "<other/>", "Do not replace an unrelated portfolio file");
    Assert(ChiselPortfolio.Create(target, Resolve) == null, "Reject unknown palette entries");
    target.BlockIds = [101];
    Assert(ChiselPortfolio.Create(target, Resolve) == null, "Reject cuboids outside the palette");
    target.VoxelCuboids = [0x0000000fu];
    Assert(ChiselPortfolio.Create(target, Resolve) == null, "Reject inverted cuboids");
    Console.WriteLine("Chisel portfolio round trip passed.");
}
