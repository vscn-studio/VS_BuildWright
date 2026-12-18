using Buildwright.Client;
using Buildwright.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using static SpecialBlockMeshSmoke;

internal static class ProjectionPlacementSmoke
{
    public static void Run()
    {
        _ = ProjectionPlacement.CreateCursorRay();
        var cube = new Cuboidf(0, 0, 0, 1, 1, 1);
        var pine = new Block { BlockId = 1, Code = new("game:log-grown-pine-ud"), CollisionBoxes = [cube] };
        var wall = new Block { BlockId = 2, Code = new("game:rock-granite"), SelectionBoxes = [cube] };
        var air = new Block { BlockId = 0, Replaceable = 10000 };
        var support = new BlockPos(4, 10, 0, 0);
        var hit = new BlockSelection(support, BlockFacing.WEST, wall) { HitPosition = new(0, .65, .35) };
        var world = Proxy<IBlockAccessor>((method, args) => method.Name switch
        {
            "GetBlock" => support.Equals((BlockPos)args[0]!) ? wall : air,
            "GetChunkAtBlockPos" => null,
            _ => throw new NotSupportedException(method.Name)
        });
        var ray = new Ray(new(.5, 10.65, .35), new(5, 0, 0));
        var cells = new Dictionary<uint, Block> { [0] = pine };
        ProjectionPlacement.Target? Pick(int x, BlockSelection? selected = null) =>
            ProjectionPlacement.Pick(ray, selected, world, cells, new BlockPos(x, 10, 0, 0), new(), 0, MirrorAxis.None, 1);

        Check(Pick(4, hit) == null && Pick(5, hit) == null && Pick(5) == null,
            "Occupied projections and solids behind walls must pass through to normal interaction");
        Check(Pick(3, hit)?.Selection is { Position.X: 3, DidOffset: true, HitPosition.Y: .65 } atFace &&
            atFace.Face == BlockFacing.WEST && atFace.Block == wall && hit.Position.X == 4 && !hit.DidOffset,
            "Use a copy of the native support face, including its offset and precise hit");
        Check(Pick(2)?.Selection is { Position.X: 2, DidOffset: false } floating &&
            Math.Abs(floating.HitPosition.X) < 1e-6 && Math.Abs(floating.HitPosition.Z - .35) < 1e-6,
            "A projection in air must not require a native selection");
        wall.SelectionBoxes = [new Cuboidf(0, 0, 0, 1, .5f, 1)];
        Check(Pick(5) != null && Pick(6) == null && Pick(-1022) == null, "Respect partial geometry, reach and coordinate bounds");
        cells.Clear();
        cells[RegionCapture.Pack(1, 2, 3)] = pine;
        var origin = new BlockPos(5, 8, 1, 0);
        Check(ProjectionPlacement.Pick(ray, null, world, cells, origin, new(), 1, MirrorAxis.Z, 3)?.Selection.Position.X == 2 &&
            ProjectionPlacement.Pick(ray, null, world, cells, origin, new(), 1, MirrorAxis.Z, 2) == null,
            "Pick only visible layers after rotation and mirroring");
        Materials(pine.Code);
        if (Environment.GetEnvironmentVariable("BUILDWRIGHT_TEST_PINE_COLUMN") is { Length: > 0 } path)
            PineColumn(path, world);
        Console.WriteLine("Auto-place passed for native hits, air, walls, visibility, inventory priority and swap packets.");
    }

    private static void PineColumn(string path, IBlockAccessor world)
    {
        var document = new BlueprintCodec().Read(path);
        var schematic = BuildwrightModSystem.ParseSchematic(document);
        var column = new Dictionary<uint, Block>();
        for (int i = 0; i < schematic.Indices.Count; i++)
        {
            int id = schematic.BlockIds[i];
            column[schematic.Indices[i]] = new Block { BlockId = id, Code = schematic.BlockCodes[id] };
        }
        Check(column.Count == 5, "Expected a five-block pine column");
        var origin = new BlockPos(511218, 139, 513456, 0);
        for (int y = 0; y < 5; y++)
        {
            var eye = new Vec3d(origin.X + .5, origin.Y + 1.65, origin.Z - 2);
            var ray = Ray.FromPositions(eye, new Vec3d(origin.X + .5, origin.Y + y + .5, origin.Z));
            var target = ProjectionPlacement.Pick(ray, null, world, column, origin,
                document.Metadata.AnchorOffset!, 0, MirrorAxis.None, 5);
            Check(target != null && target.Selection.Position.Y == origin.Y + y &&
                MaterialIcon.MatchesProjectedBlock(new("game:log-placed-pine-ud"), target.Expected.Code),
                $"Could not target or match pine column layer {y}");
        }
        Console.WriteLine($"All five layers of {Path.GetFileName(path)} matched inventory pine logs.");
    }

    private static void Materials(AssetLocation expected)
    {
        var stack = new ItemStack(new Block { BlockId = 3, Code = new("game:log-placed-pine-ud") });
        ItemSlot[] hot = [new DummySlot(), new DummySlot(stack)];
        ItemSlot[] bag = [new DummySlot(stack.Clone())];
        var packet = new object();
        int active = 0, sent = 0;
        bool cancel = true;
        IInventory Inventory(ItemSlot[] slots) => Proxy<IInventory>((method, args) =>
        {
            switch (method.Name)
            {
                case "get_Count": return slots.Length;
                case "get_Item": return slots[(int)args[0]!];
                case "TryFlipItems":
                    Check(slots == hot && (int)args[0]! == active && args[1] == bag[0], "Incorrect swap destination");
                    (hot[active].Itemstack, bag[0].Itemstack) = (bag[0].Itemstack, hot[active].Itemstack);
                    return packet;
                default: throw new NotSupportedException(method.Name);
            }
        });
        var manager = Proxy<IPlayerInventoryManager>((method, args) => method.Name switch
        {
            "get_ActiveHotbarSlot" => hot[active],
            "get_ActiveHotbarSlotNumber" => active,
            "set_ActiveHotbarSlotNumber" => cancel ? active : active = (int)args[0]!,
            "get_OffhandHotbarSlot" => null,
            "GetHotbarInventory" => Inventory(hot),
            "GetOwnInventory" => Inventory(bag),
            _ => throw new NotSupportedException(method.Name)
        });
        bool Select() => ProjectionPlacement.SelectMaterial(manager, p =>
        {
            Check(p == packet, "Send the native inventory swap packet");
            sent++;
        }, expected, null);
        Check(!Select() && active == 0 && sent == 0, "Cancelled slot switch must stop placement");
        cancel = false;
        Check(Select() && active == 1 && sent == 0, "Prefer the hotbar over the bag");
        hot[1].Itemstack = null;
        Check(Select() && Select() && hot[1].Itemstack != null && sent == 1, "Swap once into an empty hand");
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
