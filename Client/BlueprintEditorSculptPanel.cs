using Buildwright.Core;
using ImGuiNET;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace Buildwright.Client;

internal sealed partial class BlueprintBlockEditorDialog
{
    private sealed record SculptMode(SculptAction Action, int Size = 0, string? Label = null);
    private static readonly SculptMode[] VanillaModes = [new(SculptAction.Carve), new(SculptAction.Build),
        new(SculptAction.Paint), new(SculptAction.Rotate), new(SculptAction.Flip)];
    private SculptMode[] sculptModes = VanillaModes;
    private Item[]? qpItems;
    private int sculptModeIndex;

    private static bool HasDraftTool(Item item) => item.Code.FirstCodePart() is
        "truechisel" or "qpultchisel" or "handplaner" or "handwedge" or "pantograph" or "simplepantograph" or
        "megapantograph" or "paintbrush" or "jonaspaintbrush" or "palette" or "blockswapper";

    private void DrawSculptTools()
    {
        qpItems ??= capi.ModLoader.IsModEnabled("chiseltools")
            ? capi.World.Items.Where(i => i?.Code?.Domain == "chiseltools" && HasDraftTool(i)).ToArray() : [];
        if (qpItems.Length > 0)
        {
            ImGui.SetNextItemWidth(165);
            if (ImGui.BeginCombo("##sculpt-item", qpTool == null ? E("vanilla-chisel") : ItemName(qpTool)))
            {
                if (ImGui.Selectable(E("vanilla-chisel"), qpTool == null)) SelectSculptTool(null);
                foreach (var item in qpItems)
                    if (ImGui.Selectable(ItemName(item) + "##" + item.Code, qpTool == item)) SelectSculptTool(item);
                ImGui.EndCombo();
            }
            ImGui.SameLine();
        }
        ImGui.SetNextItemWidth(155);
        var names = sculptModes.Select(m => m.Label ?? E("brush-" + m.Action.ToString().ToLowerInvariant())).ToArray();
        if (ImGui.Combo("##brush-action", ref sculptModeIndex, names, names.Length)) ApplyBrushMode();
        ImGui.SameLine();
        foreach (var size in new[] { 1, 2, 4, 8 })
        {
            if (ImGui.RadioButton(size.ToString(), brushSize == size)) brushSize = size;
            ImGui.SameLine();
        }
        ImGui.TextUnformatted(material);
    }

    private static string ItemName(Item item)
    {
        try { return new ItemStack(item).GetName(); }
        catch { return item.Code.ToString(); }
    }

    private void SelectSculptTool(Item? item)
    {
        qpTool = item;
        sculptModes = item == null ? VanillaModes : QpModes(item);
        sculptModeIndex = 0;
        ApplyBrushMode();
    }

    private SculptMode[] QpModes(Item item)
    {
        var modes = new List<SculptMode>();
        var type = item.Code.FirstCodePart();
        if (type.Contains("pantograph")) modes.Add(new(SculptAction.CopyShape));
        var slot = new DummySlot(new ItemStack(item));
        var nativeModes = item is ItemChisel chisel ? chisel.ToolModes : item.GetToolModes(slot, capi.World.Player, null!);
        for (int i = 0; i < (nativeModes?.Length ?? 0); i++)
        {
            var mode = nativeModes![i];
            var code = mode.Code?.Path?.ToLowerInvariant();
            if (code == null) continue;
            var action = code switch
            {
                "1size" or "2size" or "4size" or "8size" => SculptAction.Carve,
                "draw1" or "draw2" or "draw4" or "draw8" => SculptAction.Paint,
                "plane" or "planeall" => SculptAction.Plane,
                "material" or "planematerial" => SculptAction.MatchPlane,
                "island" or "planeisland" => SculptAction.Island,
                "move" or "wedgemove" => SculptAction.Push,
                "changemat" => SculptAction.ReplaceMaterial,
                "rotate" or "wedgerotate" => SculptAction.Rotate,
                // QP's wedge declares both of these native mode codes as FLIP.
                "flip" when type == "handwedge" && i == 2 => SculptAction.Rotate,
                "flip" or "wedgeflip" => SculptAction.Flip,
                "shapepaste" => SculptAction.PasteShape,
                "pasteall" => SculptAction.PasteMaterial,
                _ => (SculptAction?)null
            };
            if (action is { } mapped)
                modes.Add(new(mapped, code.Length == 5 && char.IsDigit(code[0]) ? code[0] - '0'
                    : code.StartsWith("draw") && char.IsDigit(code[^1]) ? code[^1] - '0' : 0, mode.Name));
        }
        if (type is "truechisel" or "qpultchisel") modes.Add(new(SculptAction.Build));
        if (modes.Count == 0) modes.Add(new(type == "blockswapper" ? SculptAction.ReplaceMaterial : SculptAction.Paint));
        return modes.ToArray();
    }

    private void ApplyBrushMode()
    {
        var mode = sculptModes[sculptModeIndex];
        sculptAction = mode.Action;
        if (mode.Size > 0) brushSize = mode.Size;
    }

    private void DrawItemAdjustment(BlueprintCell p)
    {
        var tile = session.Tile(p);
        var solid = tile?.Blocks.FirstOrDefault(b => b.Id > 0 && !session.Fluid(b.Id));
        if (tile == null || solid == null || session.BlockCode(solid.Id) is not { Length: > 0 } code) return;
        var block = capi.World.GetBlock(new AssetLocation(code));
        if (block is not (BlockShapeFromAttributes or BlockGroundStorage) && tile.Payload == null) return;
        var tree = tile.Payload is { } payload ? BlockEntityCapture.Decode(payload) : new TreeAttribute();
        if (tree == null) return;
        bool adjusted = false;
        if (block is BlockShapeFromAttributes or BlockGroundStorage || tree.HasAttribute("meshAngle"))
        {
            float degrees = tree.GetFloat("meshAngle") * 180 / MathF.PI;
            if (ImGui.InputFloat(E("angle"), ref degrees, 22.5f, 90, "%.1f"))
            { tree.SetFloat("meshAngle", degrees * MathF.PI / 180); adjusted = true; }
        }
        if (block is BlockShapeFromAttributes)
        {
            var offset = new System.Numerics.Vector3(tree.GetFloat("offsetX"), tree.GetFloat("offsetY"), tree.GetFloat("offsetZ"));
            if (ImGui.InputFloat3(E("offset"), ref offset, "%.3f"))
            {
                tree.SetFloat("offsetX", offset.X); tree.SetFloat("offsetY", offset.Y); tree.SetFloat("offsetZ", offset.Z);
                adjusted = true;
            }
        }
        if (block is BlockGroundStorage && tree.GetTreeAttribute("inventory")?.GetTreeAttribute("slots") is { } slots)
        {
            foreach (var pair in slots.ToArray())
            {
                if (pair.Value is not ItemstackAttribute { value: { } stack } || !int.TryParse(pair.Key, out int current)) continue;
                var itemCode = stack.Class == EnumItemClass.Item ? session.ItemCode(stack.Id) : session.BlockCode(stack.Id);
                if (itemCode == null) continue;
                CollectibleObject? collectible = stack.Class == EnumItemClass.Item
                    ? capi.World.GetItem(new AssetLocation(itemCode)) : capi.World.GetBlock(new AssetLocation(itemCode));
                int count = collectible?.GetBehavior<CollectibleBehaviorGroundStorable>()?.StorageProps?.Layout switch
                {
                    EnumGroundStorageLayout.Quadrants => 4,
                    EnumGroundStorageLayout.Halves or EnumGroundStorageLayout.WallHalves => 2,
                    _ => 1
                };
                if (count <= 1) continue;
                ImGui.PushID(pair.Key);
                int next = current;
                if (ImGui.SliderInt(E("slot"), ref next, 0, count - 1) && !slots.HasAttribute(next.ToString()))
                { slots.RemoveAttribute(pair.Key); slots.SetItemstack(next.ToString(), stack); adjusted = true; }
                ImGui.PopID();
            }
        }
        if (adjusted && block != null) Changed(session.Put(p, BlueprintEditorTools.WithPayload(tile, tree, block)));
    }
}
