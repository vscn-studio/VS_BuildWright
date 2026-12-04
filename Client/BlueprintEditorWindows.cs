using System.Numerics;
using Buildwright.Core;
using ImGuiNET;
using Vintagestory.API.Common;

namespace Buildwright.Client;

internal sealed partial class BlueprintBlockEditorDialog
{
    private bool inventoryOpen = true, layersOpen = true, exportOpen, focusExport;
    private readonly bool[] slice = new bool[3];
    private readonly int[] sliceMin = new int[3], sliceMax = [int.MaxValue, int.MaxValue, int.MaxValue];
    private readonly HashSet<int>[] hiddenLayers = [[], [], []];
    private int layerAxis = 1, layerNumber;
    private Guid? activeGroup;
    private string groupName = "";
    private ILookup<Guid?, BlueprintCell>? groupCells;
    private readonly Dictionary<Guid, int> groupPages = [];
    private readonly HashSet<Guid> hiddenGroups = [];
    private static string E(string key) => L("ui.editor." + key);

    internal void DrawWorkspace()
    {
        editorFocused = false;
        if (observedRevision != session.Revision)
        {
            observedRevision = session.Revision;
            hiddenGroups.Clear();
            foreach (var group in session.Groups.Values)
                if (session.Ancestors(group.Id).Any(g => g.Hidden)) hiddenGroups.Add(group.Id);
            selection.RemoveWhere(p => session.Tile(p)?.Occupied != true);
            if (activeGroup.HasValue && !session.Groups.ContainsKey(activeGroup.Value)) activeGroup = null;
            groupCells = null;
        }
        DrawViewport();
        Draw(false);
        if (!IsOpened() || confirmClose) return;
        var size = ImGui.GetMainViewport().Size;
        float panelWidth = Math.Clamp(size.X * .235f, 165, 310);
        Panel("inventory", ref inventoryOpen, new(.012f, .96f), new(panelWidth, Math.Min(495, size.Y * .61f)), DrawInventory);
        Panel("layers", ref layersOpen, new(.988f, .96f), new(panelWidth, Math.Min(540, size.Y * .65f)), DrawLayers);
        if (focusExport && exportOpen)
        {
            ImGui.SetNextWindowFocus();
            ImGui.SetNextWindowCollapsed(false);
            focusExport = false;
        }
        Panel("files", ref exportOpen, new(.5f, .56f), new(465, 405), DrawFiles);
        if (!exportOpen && locate.HasValue) { locate = null; preview.InvalidateGeometry(); }
        Shortcuts();
    }

    private void Panel(string key, ref bool open, Vector2 anchor, Vector2 size, Action content)
    {
        if (!open) return;
        var view = ImGui.GetMainViewport();
        ImGui.SetNextWindowViewport(view.ID);
        ImGui.SetNextWindowSize(Vector2.Min(size, view.Size), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowPos(view.Pos + view.Size * anchor, ImGuiCond.FirstUseEver, anchor);
        ImGui.SetNextWindowSizeConstraints(Vector2.Min(new(145, 110), view.Size), view.Size);
        bool visible = ImGui.Begin(E(key) + "###buildwright-editor-" + key, ref open, ImGuiWindowFlags.NoDocking);
        try
        {
            editorFocused |= ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
            if (visible) content();
        }
        finally { ImGui.End(); }
    }

    protected override void DrawContent()
    {
        editorFocused |= ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        if (confirmClose)
        {
            Text(E("unsaved"));
            Button("ui.editor.save-close", () => { if (Save()) TryClose(); else confirmClose = false; });
            ImGui.SameLine(); Button("ui.editor.discard", () => TryClose());
            ImGui.SameLine(); Button("ui.editor.continue", () => confirmClose = false);
            return;
        }
        Mode("select", Tool.Select); Mode("marquee", Tool.Marquee); Mode("move", Tool.Move);
        Mode("add", Tool.Add); Mode("replace", Tool.Replace); Mode("remove", Tool.Remove); Mode("sample", Tool.Sample); Mode("sculpt", Tool.Sculpt);
        Command("inventory", () => inventoryOpen = !inventoryOpen, active: inventoryOpen);
        Command("layers", () => layersOpen = !layersOpen, active: layersOpen);
        Command("files", OpenFiles, active: exportOpen);
        ImGui.NewLine();
        Command("copy", Copy, selection.Count > 0); Command("paste", () => tool = Tool.Paste, clipboard != null, tool == Tool.Paste);
        Command("delete", Delete, selection.Count > 0);
        if (tool == Tool.Replace && chosenStack?.Item == null && chosenStack?.Block is not Vintagestory.GameContent.BlockShapeFromAttributes)
            Command("replace-selection", () => { if (PlacementBlock() is { } code) Changed(session.ReplaceCells(selection, code)); }, selection.Count > 0);
        Command("rotate-left", () => Rotate(-1)); Command("rotate-right", () => Rotate(1));
        Command("undo", Undo, session.CanUndo); Command("redo", Redo, session.CanRedo);
        Command("revert", () => session.ResetToSaved(), session.IsDirty);
        Command("rebuild", () => { preview.InvalidateGeometry(); failedRevision = -1; });
        Command("reset", () => { preview.ResetView(); failedRevision = -1; });
        if (CanSeed && tool == Tool.Add) Command("add-first", () => Place(FirstCell(), null, 0));
        ImGui.NewLine();
        if (tool == Tool.Sculpt) DrawSculptTools();
        else
        {
            var activeMaterial = chosenStack?.Collectible.Code.ToString() ?? material;
            var d = session.Dimensions;
            ImGui.TextUnformatted(BuildwrightLang.Get("ui.editor.status", selection.Count, activeMaterial, placementTurns * 90, d.X, d.Y, d.Z));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(E("controls"));
        }
        if (notice.Length > 0) Text(notice);
    }

    private void Mode(string key, Tool mode) => Command(key, () => tool = mode, active: tool == mode);
    private void Command(string key, Action action, bool enabled = true, bool active = false)
    {
        string label = E(key);
        if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2 &&
            ImGui.GetCursorPosX() > ImGui.GetStyle().WindowPadding.X + 1) ImGui.NewLine();
        if (active) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonActive]);
        ImGui.BeginDisabled(!enabled);
        try { if (ImGui.Button(label)) RunEdit(action); }
        finally { ImGui.EndDisabled(); if (active) ImGui.PopStyleColor(); }
        ImGui.SameLine();
    }

    private void Choose(ItemStack stack)
    {
        var collectible = stack.Collectible;
        if (tool == Tool.Sculpt && collectible is Item qp && qp.Code.Domain == "chiseltools" && HasDraftTool(qp))
        { SelectSculptTool(qp); return; }
        chosenStack = stack;
        if (collectible is Block) material = collectible.Code.ToString();
        if (tool != Tool.Replace && (tool != Tool.Sculpt || stack.Item != null)) tool = Tool.Add;
        notice = "";
    }

    private void DrawInventory()
    {
        if (ImGui.SmallButton(L("ui.library.edit-held")))
        {
            if (capi.World.Player?.InventoryManager?.ActiveHotbarSlot?.Itemstack is { } held) Choose(held.Clone());
            else notice = L("ui.library.edit-no-held");
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##blueprint-materials", E("palette")))
        {
            foreach (var code in session.Materials)
                if (ImGui.Selectable(code, code == material)) { material = code; chosenStack = null; }
            ImGui.EndCombo();
        }
        inventory.Draw(chosenStack?.Collectible.Code.ToString() ?? material,chosenStack,Choose);
    }

    private bool VisibleLocal(BlueprintCell local)
    {
        var stable = session.Stable(local);
        if (exportOpen && locate == stable) return true;
        for (int i = 0; i < 3; i++)
            if (hiddenLayers[i].Contains(stable.Axis(i)) || slice[i] && (local.Axis(i) < sliceMin[i] || local.Axis(i) > sliceMax[i])) return false;
        return session.Tile(stable)?.Group is not Guid id || !hiddenGroups.Contains(id);
    }
    private bool VisibleStable(BlueprintCell stable) => VisibleLocal(session.Local(stable));

    private void DrawLayers()
    {
        for (int axis = 0; axis < 3; axis++)
        {
            ImGui.PushID(axis);
            bool changed = ImGui.Checkbox("XYZ"[axis].ToString(), ref slice[axis]);
            ImGui.SameLine();
            int max = session.Dimensions.Axis(axis) - 1;
            int lower = Math.Clamp(sliceMin[axis], 0, max), upper = Math.Clamp(sliceMax[axis], lower, max);
            ImGui.SetNextItemWidth((ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) * .5f);
            if (ImGui.DragInt("##from", ref lower, .15f, 0, max)) { slice[axis] = true; sliceMin[axis] = Math.Clamp(lower, 0, max); sliceMax[axis] = Math.Max(lower, sliceMax[axis]); changed = true; }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(E("layer-from"));
            ImGui.SameLine(); ImGui.SetNextItemWidth(-1);
            if (ImGui.DragInt("##to", ref upper, .15f, 0, max)) { slice[axis] = true; sliceMax[axis] = Math.Clamp(upper, 0, max); sliceMin[axis] = Math.Min(upper, sliceMin[axis]); changed = true; }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(E("layer-to"));
            if (changed) { preview.InvalidateGeometry(); selection.RemoveWhere(p => !VisibleStable(p)); }
            ImGui.PopID();
        }
        if (ImGui.TreeNode(E("individual-layers")))
        {
            ImGui.SetNextItemWidth(50);
            ImGui.Combo("##axis", ref layerAxis, new[] { "X", "Y", "Z" }, 3);
            ImGui.SameLine(); ImGui.SetNextItemWidth(-1);
            int max = session.Dimensions.Axis(layerAxis) - 1;
            layerNumber = Math.Clamp(layerNumber, 0, max);
            ImGui.SliderInt("##layer", ref layerNumber, 0, max);
            int depth = session.Stable(default).Axis(layerAxis) + layerNumber;
            var hidden = hiddenLayers[layerAxis];
            if (ImGui.Button(E(hidden.Contains(depth) ? "show-layer" : "hide-layer")))
            {
                if (!hidden.Remove(depth)) hidden.Add(depth);
                preview.InvalidateGeometry();
                selection.RemoveWhere(p => !VisibleStable(p));
            }
            ImGui.SameLine();
            if (ImGui.Button(E("all-layers")))
            {
                foreach (var set in hiddenLayers) set.Clear();
                Array.Clear(slice);
                Array.Clear(sliceMin);
                Array.Fill(sliceMax, int.MaxValue);
                preview.InvalidateGeometry();
            }
            ImGui.TreePop();
        }
        ImGui.Separator();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##group-name", E("group-name"), ref groupName, 128);
        Command("new-group", () => NewGroup(null));
        Command("subgroup", () => NewGroup(activeGroup), activeGroup.HasValue);
        if (activeGroup is Guid id && session.Groups.TryGetValue(id, out var active))
        {
            Command("assign", () => session.AssignGroup(selection, id), selection.Count > 0);
            Command("rename", () => session.UpdateGroup(active with { Name = groupName.Trim() }), !string.IsNullOrWhiteSpace(groupName));
            Command("ungroup", () => session.RemoveGroup(id, false));
            Command("delete-group", () => session.RemoveGroup(id, true));
            ImGui.NewLine();
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##parent", E("parent") + "  " + (active.Parent is Guid parent ? session.Groups[parent].Name : E("root"))))
            {
                if (ImGui.Selectable(E("root"), active.Parent == null)) session.UpdateGroup(active with { Parent = null });
                foreach (var option in session.Groups.Values.Where(g => !session.Ancestors(g.Id).Any(a => a.Id == id)))
                    if (ImGui.Selectable(option.Name + "###" + option.Id, active.Parent == option.Id))
                        session.UpdateGroup(active with { Parent = option.Id });
                ImGui.EndCombo();
            }
        }
        else ImGui.NewLine();
        if (selection.Count > 0)
        {
            if (ImGui.CollapsingHeader(E("fine-placement"))) DrawAdjustment();
        }
        groupCells ??= session.Positions.ToLookup(p => session.Tile(p)?.Group);
        var children = session.Groups.Values.ToLookup(g => g.Parent);
        DrawBranch(null, children);
        if (ImGui.TreeNode(E("ungrouped")))
        { DrawCellList(null); ImGui.TreePop(); }
    }

    private void NewGroup(Guid? parent)
    {
        var name = string.IsNullOrWhiteSpace(groupName) ? BuildwrightLang.Get("ui.editor.group", session.Groups.Count + 1) : groupName.Trim();
        activeGroup = session.GroupCells(selection, name, parent);
        groupName = "";
    }

    private void DrawBranch(Guid? parent, ILookup<Guid?, EditorGroup> children)
    {
        foreach (var group in children[parent])
        {
            ImGui.PushID(group.Id.ToString());
            bool shown = !group.Hidden;
            if (ImGui.Checkbox("##visible", ref shown)) session.UpdateGroup(group with { Hidden = !shown });
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(E("visible"));
            ImGui.SameLine();
            var flags = ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.OpenOnDoubleClick |
                (activeGroup == group.Id ? ImGuiTreeNodeFlags.Selected : 0);
            bool expanded = ImGui.TreeNodeEx(group.Name + "###branch", flags);
            if (ImGui.IsItemClicked() && !ImGui.IsItemToggledOpen())
            {
                activeGroup = group.Id;
                var members = session.Members(group.Id);
                if (ImGui.GetIO().KeyCtrl) selection.UnionWith(members);
                else SetSelection(members);
            }
            if (expanded) { DrawBranch(group.Id, children); DrawCellList(group.Id); ImGui.TreePop(); }
            ImGui.PopID();
        }
    }

    private void DrawCellList(Guid? group)
    {
        const int perPage = 32;
        var key = group ?? Guid.Empty;
        var cells = groupCells![group];
        int pages = Math.Max(1, (cells.Count() + perPage - 1) / perPage);
        int page = Math.Min(groupPages.GetValueOrDefault(key), pages - 1);
        if (pages > 1)
        {
            if (ImGui.ArrowButton("##back", ImGuiDir.Left) && page > 0) page--;
            ImGui.SameLine();
            if (ImGui.ArrowButton("##forward", ImGuiDir.Right) && page + 1 < pages) page++;
            ImGui.SameLine(); ImGui.TextUnformatted($"{page + 1}/{pages}");
            groupPages[key] = page;
        }
        foreach (var p in cells.Skip(page * perPage).Take(perPage))
        {
            var tile = session.Tile(p);
            if (tile == null) continue;
            var local = session.Local(p);
            var code = tile.Blocks.Select(b => session.BlockCode(b.Id)).FirstOrDefault(c => c != null) ?? "?";
            if (ImGui.Selectable($"{local.X},{local.Y},{local.Z}  {code}", selection.Contains(p)))
                SelectCell(p, ImGui.GetIO().KeyCtrl);
        }
    }

    private void DrawAdjustment()
    {
        foreach (var (label, offset) in new (string, BlueprintCell)[] { ("X−",new(-1,0,0)),("X+",new(1,0,0)),
            ("Y−",new(0,-1,0)),("Y+",new(0,1,0)),("Z−",new(0,0,-1)),("Z+",new(0,0,1)) })
        {
            if (ImGui.SmallButton(label)) Move(offset);
            if (label != "Z+") ImGui.SameLine();
        }
        if (selection.Count == 1) DrawItemAdjustment(selection.First());
    }
}
