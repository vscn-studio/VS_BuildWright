using System.Reflection;
using Buildwright.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Common;
using Vintagestory.GameContent;

namespace Buildwright.Client;

// A normal pantograph use starts a chisel block. Only a subsequent use can paste.
// Keep one operation bound to the original projection, position and hotbar slot.
internal sealed class PantographCarving
{
    private sealed record Pending(BlockPos Position, ChiselVoxelData Target, ItemSlot Slot, ItemStack Tool,
        long Deadline, bool PasteSent);
    private Pending? pending;
    internal bool Busy => pending != null;
    internal void Cancel() => pending = null;

    internal static bool IsPantograph(ItemStack? held) =>
        held?.Item?.Code is { Domain: "chiseltools" } code &&
        code.FirstCodePart() is "pantograph" or "simplepantograph" or "megapantograph";

    internal void Update(ICoreClientAPI api, BuildwrightTracker? tracker, BuildwrightGhostRenderer? renderer, bool start)
    {
        if (start ? Busy : !Busy) return;
        try
        {
            pending = Step(api, tracker, renderer, pending);
        }
        catch (Exception ex)
        {
            Cancel();
            api.Logger.Warning("[buildwright] Pantograph interaction failed: {0}", ex);
            api.ShowBuildwrightError(BuildwrightLang.Get("chat.carve-tools"));
        }
    }

    private static Pending? Step(ICoreClientAPI api, BuildwrightTracker? tracker, BuildwrightGhostRenderer? renderer,
        Pending? previous)
    {
        Pending? Fail(string key, params object[] args)
        {
            api.ShowBuildwrightError(BuildwrightLang.Get("chat.carve-" + key, args));
            return null;
        }

        var player = api.World.Player;
        var blocks = api.World.BlockAccessor;
        if (previous is { PasteSent: true })
        {
            // The new shape may move the crosshair off the block. Only observe the original cell.
            if (blocks.GetBlockEntity(previous.Position) is BlockEntityChisel result && Matches(previous.Target, result))
                return null;
            return api.ElapsedMilliseconds < previous.Deadline ? previous : Fail("timeout");
        }
        if (previous != null && api.ElapsedMilliseconds >= previous.Deadline) return Fail("timeout");
        if (tracker == null || renderer is not { IsFloating: false } || !api.Input.MouseGrabbed ||
            player?.Entity is not { Alive: true } entity || entity.Controls.HandUse != EnumHandInteract.None ||
            player.WorldData.CurrentGameMode is not (EnumGameMode.Survival or EnumGameMode.Creative) ||
            player.CurrentEntitySelection != null ||
            player.CurrentBlockSelection is not { Position: { } pos, HitPosition: { } hit, Face: not null } selection ||
            pos.dimension != entity.Pos.Dimension ||
            entity.Pos.XYZ.Add(entity.LocalEyePos).DistanceTo(hit.AddCopy(pos.X, pos.Y, pos.Z)) > player.WorldData.PickingRange ||
            tracker.CarvingAt(pos, renderer.VisibleLayers) is not { } target)
            return Fail(previous == null ? "target" : "cancel");

        var slot = player.InventoryManager.ActiveHotbarSlot;
        if (previous != null && (!previous.Position.Equals(pos) || previous.Target != target ||
            previous.Slot != slot || previous.Tool != slot?.Itemstack)) return Fail("cancel");
        if (!IsPantograph(slot?.Itemstack) || slot?.Itemstack?.Item is not { } tool) return Fail("hold");
        var shape = tracker.PortfolioFor(pos, target);
        if (shape == null)
        {
            api.ShowBuildwrightError(BuildwrightLang.Get("ui.placement.unavailable"));
            return null;
        }

        var block = blocks.GetBlock(pos);
        var be = blocks.GetBlockEntity(pos);
        var chisel = be as BlockEntityChisel;
        bool converted = block.Code is { Domain: "game", Path: "chiseledblock" };
        int baseId = target.BlockIds[0];
        if (converted)
        {
            // Block and block entity updates may arrive on separate ticks.
            if (chisel?.BlockIds is not { Length: > 0 } || chisel.VoxelCuboids is not { Count: > 0 })
                return previous ?? Fail("target");
            if (Matches(target, chisel))
            {
                if (previous == null) api.ShowChatMessage(BuildwrightLang.Get("chat.carve-match"));
                return null;
            }
            if (chisel.BlockIds[0] != baseId) return Fail("base", MaterialName(api, baseId));
        }
        else
        {
            if (be != null || block.Id != baseId) return Fail("base", MaterialName(api, baseId));
            if (previous != null) return previous;
        }
        if (api.World.Config.GetString("microblockChiseling") == "off" ||
            api.World.Claims.TestAccess(player, pos, EnumBlockAccessFlags.BuildOrBreak) != EnumWorldAccessResponse.Granted ||
            api.ModLoader.GetModSystem<ModSystemBlockReinforcement>()?.IsReinforced(pos) == true)
            return Fail("access");

        int[] present = chisel?.BlockIds ?? [block.Id];
        if (player.WorldData.CurrentGameMode == EnumGameMode.Survival &&
            MissingMaterial(target.BlockIds, present, player.InventoryManager) is { } missing)
            return Fail("missing", MaterialName(api, missing));
        var modes = tool.GetToolModes(slot, player, selection);
        var mode = present.AsSpan().StartsWith(target.BlockIds) ? "SHAPEPASTE" : "PASTEALL";
        int index = modes == null ? -1 : Array.FindIndex(modes, m =>
            string.Equals(m?.Code?.Path, mode, StringComparison.OrdinalIgnoreCase));
        if (index < 0 || api.Network.GetChannel("portfolio")?.Connected != true ||
            Binding.Resolve(tool.GetType()) is not { } binding) return Fail("tools");

        if (converted)
        {
            tool.SetToolMode(slot, player, selection, index);
            // Mirror GuiDialogToolMode before the portfolio loader synchronizes the held slot.
            api.Network.SendPacketClient(new Packet_Client
            {
                Id = Packet_ClientIdEnum.SetToolMode,
                ToolMode = new Packet_ToolMode
                {
                    Mode = index, X = pos.X, Y = pos.InternalY, Z = pos.Z,
                    SelectionBoxIndex = selection.SelectionBoxIndex, Face = selection.Face.Index,
                    HitX = CollectibleNet.SerializeDouble(hit.X), HitY = CollectibleNet.SerializeDouble(hit.Y),
                    HitZ = CollectibleNet.SerializeDouble(hit.Z)
                }
            });
            slot.MarkDirty();
            binding.Load(api, shape);
        }
        Use(api.Network, selection);
        return new(pos.Copy(), target, slot, slot.Itemstack, api.ElapsedMilliseconds + 4000, converted);
    }

    private static bool Matches(ChiselVoxelData target, BlockEntityChisel block) =>
        BlockEntityCapture.TryCaptureChisel(block, target.Position, false) is { } actual &&
        ChiselVoxelComparer.HasSameVoxelMaterials(target, actual);

    private static string MaterialName(ICoreClientAPI api, int id)
    {
        var block = api.World.GetBlock(id);
        return BuildwrightLang.MaterialName(new ItemStack(block), block.Code.ToString());
    }

    // Check every additional material before conversion. Some ChiselTools versions consume
    // earlier materials even if a later entry in the palette is missing.
    internal static int? MissingMaterial(int[] required, int[] present, IPlayerInventoryManager inventory)
    {
        foreach (var group in required.Where(id => !present.Contains(id)).GroupBy(id => id))
        {
            bool HasStack(IInventory? items) => items != null && items.Any(slot =>
                slot?.Itemstack?.Block?.Id == group.Key && slot.StackSize >= group.Count());
            if (!HasStack(inventory.GetHotbarInventory()) &&
                !HasStack(inventory.GetOwnInventory(GlobalConstants.backpackInvClassName))) return group.Key;
        }
        return null;
    }

    private static void Use(IClientNetworkAPI network, BlockSelection selection)
    {
        // Let ChiselTools on the server handle access, inventory, undo and durability.
        void Send(EnumHandInteractNw action, bool first) => network.SendHandInteraction(
            (int)EnumMouseButton.Right, selection, null, EnumHandInteract.HeldItemInteract, (int)action,
            first, EnumItemUseCancelReason.ReleasedMouse);
        Send(EnumHandInteractNw.StartHeldItemUse, true);
        Send(EnumHandInteractNw.StopHeldItemUse, false);
    }

    // Optional dependency. Use the same entry point as the ChiselTools portfolio browser.
    private sealed record Binding(ConstructorInfo Constructor, MethodInfo Setter)
    {
        internal static Binding? Resolve(Type tool)
        {
            if (tool.FullName != "chisel.src.ItemPantograph") return null;
            var data = tool.Assembly.GetType("chisel.src.PantographData");
            var loader = tool.Assembly.GetType("chisel.src.ChiselToolLoader");
            if (data?.GetConstructor([typeof(string), typeof(byte[]), typeof(byte[]), typeof(string[]), typeof(bool)])
                is not { } ctor || loader?.GetMethod("SetClientPantograph", [typeof(ICoreClientAPI), data])
                is not { IsStatic: true } setter) return null;
            return new(ctor, setter);
        }

        // All material IDs have already been resolved and validated in this world.
        internal void Load(ICoreClientAPI api, ChiselPortfolio shape)
        {
            var data = Constructor.Invoke(["", shape.Voxels, shape.Materials, null, true]);
            Setter.Invoke(null, [api, data]);
        }
    }
}
