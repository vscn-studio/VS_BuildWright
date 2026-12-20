using System.Reflection;
using Buildwright.Client;
using Buildwright.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;
using static SpecialBlockMeshSmoke;

// Run the real optional mod's client loader and mode selection against a simulated server.
internal static class PantographSmoke
{
    // In 1.22.7 IPlayer also has an internal member that DispatchProxy cannot implement.
    private sealed class Player(IPlayerInventoryManager inventory, BlockSelection hit) : ClientPlayer(null!), IClientPlayer
    {
        EntityPlayer IPlayer.Entity { get; } = new();
        IPlayerInventoryManager IPlayer.InventoryManager => inventory;
        BlockSelection IPlayer.CurrentBlockSelection => hit;
        EntitySelection IPlayer.CurrentEntitySelection => null!;
        IWorldPlayerData IPlayer.WorldData { get; } = Proxy<IWorldPlayerData>((p, _) =>
            p.Name == "get_PickingRange" ? 5f : EnumGameMode.Survival);
    }

    internal static void Run(Assembly mod, Block pine, Block stone, ChiselVoxelData carving, ChiselPortfolio shape)
    {
        var toolType = mod.GetType("chisel.src.ItemPantograph", true)!;
        var tool = (Item)Activator.CreateInstance(toolType)!;
        tool.Code = new("chiseltools:pantograph-steel");
        toolType.GetField("toolModes")!.SetValue(tool, new SkillItem[] {
            new() { Code = new("SHAPEPASTE") }, new() { Code = new("PASTEALL") }
        });
        var slot = new DummySlot(new ItemStack(tool));
        var material = new DummySlot(new ItemStack(stone));
        var bag = Proxy<IInventory>((m, _) => m.Name == "GetEnumerator"
            ? ((IEnumerable<ItemSlot>)new ItemSlot[] { material }).GetEnumerator() : throw new NotSupportedException(m.Name));
        var inventory = Proxy<IPlayerInventoryManager>((m, _) => m.Name switch
        {
            "get_ActiveHotbarSlot" => slot,
            "GetHotbarInventory" or "GetOwnInventory" => bag,
            _ => throw new NotSupportedException(m.Name)
        });
        var pos = new BlockPos(1, 1, 1, 0);
        var hit = new BlockSelection(pos.Copy(), BlockFacing.WEST, pine) { HitPosition = new(0, .5, .5) };
        var player = new Player(inventory, hit);
        var output = new List<string>();
        var channel = Proxy<IClientNetworkChannel>((m, args) =>
        {
            if (m.Name == "get_Connected") return true;
            if (m.Name != "SendPacket") throw new NotSupportedException(m.Name);
            var data = args[0]!;
            object? Field(string name) => data.GetType().GetField(name)!.GetValue(data);
            if (!shape.Materials.SequenceEqual((byte[])Field("matdata")!) ||
                !shape.Voxels.SequenceEqual((byte[])Field("voxeldata")!) || Field("materialPasteOK") is not true)
                throw new InvalidOperationException("Unexpected in-memory pantograph shape");
            output.Add("load");
            return null;
        });
        var loader = mod.GetType("chisel.src.ChiselToolLoader", true)!;
        var instance = Activator.CreateInstance(loader);
        loader.GetField("loader")!.SetValue(null, instance);
        loader.GetField("portfolionet")!.SetValue(instance, channel);
        var network = Proxy<IClientNetworkAPI>((m, args) =>
        {
            if (m.Name == "GetChannel" && (string)args[0]! == "portfolio") return channel;
            if (m.Name == "SendPacketClient" && args[0] is Packet_Client { Id: Packet_ClientIdEnum.SetToolMode } packet &&
                packet.ToolMode.X == pos.X && packet.ToolMode.Y == pos.InternalY && packet.ToolMode.Z == pos.Z)
                output.Add("mode" + packet.ToolMode.Mode);
            else if (m.Name == "SendHandInteraction" && args[1] == hit && (int)args[0]! == (int)EnumMouseButton.Right)
                output.Add(((EnumHandInteractNw)(int)args[4]!).ToString());
            else throw new NotSupportedException(m.Name);
            return null;
        });
        var converted = new Block { BlockId = 3, Code = new("game:chiseledblock") };
        BlockEntityChisel? chisel = null;
        bool allowed = true;
        var world = Proxy<IClientWorldAccessor>((m, args) => m.Name switch
        {
            "get_Blocks" => new Block[] { new(), pine, stone, converted },
            "GetBlock" => (int)args[0]! == 1 ? pine : stone,
            "get_Player" => player,
            "get_Config" => new TreeAttribute(),
            "get_Claims" => Proxy<ILandClaimAPI>((_, _) => allowed ? EnumWorldAccessResponse.Granted : EnumWorldAccessResponse.LandClaimed),
            "get_BlockAccessor" => Proxy<IBlockAccessor>((b, _) => b.Name == "GetBlock" ?
                (chisel == null ? pine : converted) : chisel),
            _ => throw new NotSupportedException(m.Name)
        });
        long now = 3000;
        var api = Proxy<ICoreClientAPI>((m, args) => m.Name switch
        {
            "get_Event" => Proxy<IClientEventAPI>((_, _) => null),
            "get_Input" => Proxy<IInputAPI>((_, _) => true),
            "get_ModLoader" => Proxy<IModLoader>((_, _) => null),
            "get_ElapsedMilliseconds" => now,
            "get_World" => world,
            "get_Network" => network,
            "TriggerIngameError" or "ShowChatMessage" => null,
            "get_Logger" => throw new InvalidOperationException("Unexpected exception in pantograph interaction"),
            _ => throw new NotSupportedException(m.Name)
        });
        var schematic = new BlockSchematic();
        using var ghost = new BuildwrightGhostRenderer(api, new BuildwrightGhostMesh(api, schematic, .3f), pos, new(), null, 64);
        using var tracker = new BuildwrightTracker(api, schematic, "test", new(), pos, 0, MirrorAxis.None, MatchingMode.Loose, [carving]);
        var operation = new PantographCarving();
        void Press() => operation.Update(api, tracker, ghost, true);
        void Tick() => operation.Update(api, tracker, ghost, false);
        const string use = "StartHeldItemUse StopHeldItemUse";
        void Expect(string events, bool busy)
        {
            if (string.Join(" ", output) != events || operation.Busy != busy)
                throw new InvalidOperationException($"Expected {events} ({busy}), got {string.Join(" ", output)} ({operation.Busy})");
            output.Clear();
        }
        Press();
        ghost.Place();
        allowed = false;
        Press();
        allowed = true;
        material.Itemstack = null;
        Press();
        Expect("", false);
        material.Itemstack = new ItemStack(stone);
        ghost.DecreaseLayer();
        Press();
        ghost.IncreaseLayer();
        chisel = new BlockEntityChisel { BlockIds = [2], VoxelCuboids = [BlueprintSculpt.FullCube] };
        Press();
        Expect("", false);
        chisel = null;
        Press();
        slot.Itemstack = new ItemStack(tool);
        Tick();
        Expect(use, false);
        Press();
        Press();
        Tick();
        Expect(use, true);
        hit.Position.X++;
        Tick();
        Expect("", false);
        hit.Position.X--;
        Press();
        now += 5000;
        Tick();
        Expect(use, false);
        Press();
        chisel = new BlockEntityChisel();
        Tick();
        Expect(use, true);
        chisel = new BlockEntityChisel { BlockIds = [1], VoxelCuboids = [BlueprintSculpt.FullCube] };
        Tick();
        Tick();
        Expect($"mode1 load {use}", true);
        chisel.BlockIds = [1, 2];
        chisel.VoxelCuboids = carving.VoxelCuboids.ToList();
        Tick();
        Press();
        Expect("", false);
        chisel.VoxelCuboids = [BlueprintSculpt.FullCube];
        Press();
        Expect($"mode0 load {use}", true);
        operation.Cancel();
        Tick();
        Expect("", false);
        Console.WriteLine("Pantograph client interaction passed using " + mod.FullName);
    }
}
