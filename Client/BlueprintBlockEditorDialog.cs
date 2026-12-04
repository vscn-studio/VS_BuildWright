using System.Numerics;
using Buildwright.Core;
using ImGuiNET;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace Buildwright.Client;

internal sealed partial class BlueprintBlockEditorDialog : BuildwrightImGuiDialog
{
    private enum Tool { Add, Select, Marquee, Move, Remove, Replace, Sample, Paste, Sculpt }
    private readonly BuildwrightModSystem owner;
    private readonly string path;
    private readonly BlueprintBlockEditSession session;
    private readonly Action<BlueprintDocument> save;
    private readonly BlueprintEditorPreview preview = new();
    private readonly BlueprintEditorTools editing;
    private readonly BlueprintEditorInventory inventory;
    private readonly HashSet<BlueprintCell> selection = [];
    private BlueprintClipboard? clipboard;
    private Vector2? dragStart;
    private BlueprintCell dragFace;
    private Tool tool;
    private bool editorFocused;
    private int observedRevision = -1, placementTurns;
    private ItemStack? chosenStack;
    private Item? qpTool;
    private SculptAction sculptAction;
    private int brushSize = 1;
    private string material;
    private string notice = string.Empty;
    private BlueprintSurface? hover;
    private bool orbiting, panning, confirmClose, focusConfirmation;
    private int failedRevision = -1;
    protected override string WindowId => "buildwright-block-editor";
    protected override string WindowTitle => L("ui.editor.title") + (session.IsDirty ? " *" : "");
    protected override Vector2 DefaultSize => new(Math.Min(1160, ImGui.GetMainViewport().Size.X - 20), 146);
    protected override Vector2 MinimumSize => new(260, 95);
    protected override Vector2 DefaultPosition => new(.5f, .012f);

    public BlueprintBlockEditorDialog(ICoreClientAPI api, BuildwrightModSystem owner, string path,
        BlueprintBlockEditSession session, Action<BlueprintDocument> save) : base(api)
    {
        this.owner = owner;
        this.path = path;
        this.session = session;
        this.save = save;
        editing = new(api, session);
        inventory = new(api);
        preview.Visible = VisibleLocal;
        material = owner.SampleHeldBlockCode() ?? session.Materials.FirstOrDefault() ?? string.Empty;
    }

    internal void DrawViewport()
    {
        var port = ImGui.GetMainViewport();
        ImGui.SetNextWindowViewport(port.ID);
        ImGui.SetNextWindowPos(port.Pos);
        ImGui.SetNextWindowSize(port.Size);
        ImGui.SetNextWindowBgAlpha(.85f);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBringToFrontOnFocus |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoScrollWithMouse;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        bool visible = ImGui.Begin("###buildwright-editor-viewport", flags);
        try
        {
            if (visible)
            {
                ImGui.InvisibleButton("##canvas", port.Size, ImGuiButtonFlags.MouseButtonLeft |
                    ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle);
                DrawCanvas(port.Pos, port.Size, ImGui.IsItemHovered() && !confirmClose);
                if (!confirmClose && failedRevision != session.Revision) AcceptInventoryDrop(port.Pos);
                editorFocused |= ImGui.IsWindowFocused();
            }
        }
        finally { ImGui.End(); ImGui.PopStyleVar(); }
        if (focusConfirmation)
        {
            ImGui.SetNextWindowCollapsed(false);
            ImGui.SetNextWindowFocus();
            focusConfirmation = false;
        }
    }

    private unsafe void AcceptInventoryDrop(Vector2 origin)
    {
        if (!ImGui.BeginDragDropTarget()) return;
        try
        {
            var payload = ImGui.AcceptDragDropPayload("BUILDWRIGHT_COLLECTIBLE", ImGuiDragDropFlags.AcceptNoDrawDefaultRect);
            if (payload.NativePtr == null || inventory.Dragged is not { } collectible) return;
            bool replace = tool == Tool.Replace;
            tool = replace ? Tool.Replace : Tool.Add;
            Choose(collectible);
            if (preview.Pick(ImGui.GetIO().MousePos - origin) is { } hit) RunEdit(() => Apply(hit));
            else if (CanSeed) RunEdit(() => Place(FirstCell(), null, 0));
        }
        finally { ImGui.EndDragDropTarget(); }
    }

    private void DrawCanvas(Vector2 origin, Vector2 size, bool hovered)
    {
        var io = ImGui.GetIO();
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) orbiting = true;
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Middle)) panning = true;
        orbiting &= !confirmClose && ImGui.IsMouseDown(ImGuiMouseButton.Right);
        panning &= !confirmClose && ImGui.IsMouseDown(ImGuiMouseButton.Middle);
        if (orbiting && io.MouseDelta != Vector2.Zero) preview.Orbit(io.MouseDelta);
        if (panning && io.MouseDelta != Vector2.Zero) preview.Pan(io.MouseDelta);
        if (hovered && io.MouseWheel != 0) preview.Zoom(io.MouseWheel);
        hover = null;
        if (failedRevision == session.Revision) return;
        try
        {
            preview.Render(capi, session, size);
            if (centerAfterRender is { } target)
            {
                centerAfterRender = null;
                preview.CenterOn(session.Local(target));
                preview.Render(capi, session, size);
            }
            var draw = ImGui.GetWindowDrawList();
            draw.AddImage((nint)preview.Texture, origin, origin + size, new(0, 1), new(1, 0));
            if (hovered && !orbiting && !panning) hover = preview.Pick(io.MousePos - origin);
            foreach (var p in selection)
                if (VisibleStable(p)) Outline(draw, origin, session.Local(p), 0xffedc879);
            if (exportOpen && checkedRevision == session.Revision)
                foreach (var p in issues.Keys)
                    if (VisibleStable(p)) Outline(draw, origin, session.Local(p), 0xff5555ff);
            if (hover is { } hit)
            {
                var cell = tool is Tool.Add or Tool.Paste ? hit.Cell + hit.Normal : hit.Cell;
                Outline(draw, origin, cell, tool == Tool.Remove ? 0xff6468ff : 0xff6de2ff);
            }
            else if (CanSeed && tool is Tool.Add or Tool.Paste)
                Outline(draw, origin, FirstCell(), 0xff6de2ff);
            if (!confirmClose) HandlePointer(draw, origin, hovered);
        }
        catch (Exception ex)
        {
            failedRevision = session.Revision;
            capi.Logger.Error("[buildwright] Blueprint editor preview: {0}", ex);
            notice = BuildwrightLang.Get("ui.editor.preview-error", ex.Message);
        }
    }

    private void Outline(ImDrawListPtr draw, Vector2 origin, BlueprintCell cell, uint color)
    {
        Span<Vector2> points = stackalloc Vector2[8];
        for (int i = 0; i < 8; i++)
            points[i] = origin + preview.Project(new Vector3(cell.X + (i & 1), cell.Y + ((i >> 1) & 1), cell.Z + ((i >> 2) & 1)));
        for (int i = 0; i < 8; i++)
            for (int bit = 1; bit <= 4; bit *= 2)
                if ((i & bit) == 0) draw.AddLine(points[i], points[i | bit], color, 1.6f);
    }

    private void HandlePointer(ImDrawListPtr draw, Vector2 origin, bool hovered)
    {
        var io = ImGui.GetIO();
        var mouse = io.MousePos - origin;
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            if (tool is Tool.Marquee or Tool.Select || io.KeyCtrl)
            {
                dragStart = mouse;
                gesture = Tool.Marquee;
            }
            else if (tool == Tool.Move && hover is { } move)
            {
                var stable = session.Stable(move.Cell);
                if (!selection.Contains(stable)) SetSelection([stable]);
                dragStart = mouse;
                dragFace = move.Normal;
                gesture = Tool.Move;
            }
            else if (hover is { } hit) RunEdit(() => Apply(hit));
            else if (CanSeed && tool == Tool.Add) RunEdit(() => Place(FirstCell(), null, 0));
            else if (CanSeed && tool == Tool.Paste) PasteAt(session.Stable(FirstCell()));
        }
        if (dragStart is not { } start) return;
        var delta = mouse - start;
        if (gesture == Tool.Marquee && delta.LengthSquared() > 9)
        {
            var lo = origin + Vector2.Min(start, mouse);
            var hi = origin + Vector2.Max(start, mouse);
            draw.AddRectFilled(lo, hi, 0x3657b6ef);
            draw.AddRect(lo, hi, 0xff75cef5);
        }
        if (gesture == Tool.Move && delta.LengthSquared() > 9)
        {
            var offset = preview.DragDelta(start, mouse, dragFace);
            foreach (var p in selection) Outline(draw, origin, session.Local(p + offset), 0xff6de2ff);
        }
        if (!ImGui.IsMouseReleased(ImGuiMouseButton.Left)) return;
        dragStart = null;
        if (!hovered) return;
        if (gesture == Tool.Move)
        {
            var offset = preview.DragDelta(start, mouse, dragFace);
            if (offset != default) Move(offset);
            return;
        }
        if (delta.LengthSquared() > 9)
        {
            var picked = preview.PickRectangle(start, mouse).Select(session.Stable);
            if (io.KeyCtrl) selection.UnionWith(picked);
            else SetSelection(picked);
        }
        else if (hover is { } hit) SelectCell(session.Stable(hit.Cell), io.KeyCtrl);
        else if (!io.KeyCtrl) selection.Clear();
    }

    private Tool gesture;
    private void SetSelection(IEnumerable<BlueprintCell> cells)
    {
        var next = cells.ToArray();
        selection.Clear();
        selection.UnionWith(next);
    }
    private void SelectCell(BlueprintCell p, bool toggle)
    {
        if (!toggle) SetSelection([p]);
        else if (!selection.Remove(p)) selection.Add(p);
    }

    private void Shortcuts()
    {
        var io = ImGui.GetIO();
        if (!editorFocused || confirmClose || io.WantTextInput || ImGui.IsAnyItemActive() ||
            ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup)) return;
        bool Press(ImGuiKey key) => ImGui.IsKeyPressed(key, false);
        if (io.KeyCtrl)
        {
            if (Press(ImGuiKey.Z)) { if (io.KeyShift) Redo(); else Undo(); }
            else if (Press(ImGuiKey.Y)) Redo();
            else if (Press(ImGuiKey.S)) Save();
            else if (Press(ImGuiKey.C)) Copy();
            else if (Press(ImGuiKey.V) && clipboard != null)
            {
                if (hover is { } hit) PasteAt(session.Stable(hit.Cell + hit.Normal));
                else tool = Tool.Paste;
            }
            else if (Press(ImGuiKey.A)) SetSelection(session.Positions.Where(VisibleStable));
            else if (Press(ImGuiKey.G)) NewGroup(null);
        }
        else if (Press(ImGuiKey.Delete)) Delete();
        else if (Press(ImGuiKey.R)) RunEdit(() => Rotate(io.KeyShift ? -1 : 1));
    }

    private void Undo() { session.Undo(); notice = string.Empty; }
    private void Redo() { session.Redo(); notice = string.Empty; }
    private BlueprintCell FirstCell() => new(session.Dimensions.X / 2, 0, session.Dimensions.Z / 2);
    private bool CanSeed => preview.Empty && !session.Positions.Any();
    private void Copy()
    {
        if (session.CopyCells(selection) is { } copy) { clipboard = copy; notice = BuildwrightLang.Get("ui.editor.copied", copy.Cells.Count); }
    }
    private void PasteAt(BlueprintCell at)
    {
        if (clipboard == null) return;
        bool ok = session.Paste(clipboard, at, out var placed);
        if (ok) SetSelection(placed);
        Changed(ok);
    }
    private void Delete() { if (selection.Count > 0) Changed(session.DeleteCells(selection)); }
    private void Move(BlueprintCell delta)
    {
        bool ok = session.TransformCells(selection, p => p + delta, null, out var placed);
        if (ok) SetSelection(placed);
        Changed(ok);
    }
    private void Rotate(int turns)
    {
        if (selection.Count == 0) { placementTurns = (placementTurns + turns + 4) % 4; return; }
        bool ok = editing.Rotate(selection, turns, out var placed);
        if (ok) SetSelection(placed);
        Changed(ok);
    }

    private void Apply(BlueprintSurface hit)
    {
        switch (tool)
        {
            case Tool.Sample:
                if (session.BlockCode(hit.BlockId) is { Length: > 0 } sampled)
                { material = sampled; chosenStack = null; tool = Tool.Add; }
                break;
            case Tool.Remove: Changed(session.Remove(hit.Cell, hit.BlockId)); break;
            case Tool.Add:
            case Tool.Replace:
                var point = hit.Point - new Vector3(hit.Cell.X, hit.Cell.Y, hit.Cell.Z);
                Place(tool == Tool.Add ? hit.Cell + hit.Normal : hit.Cell, tool == Tool.Replace ? hit.BlockId : null,
                    (point.X >= .5f ? 2 : 0) + (point.Z >= .5f ? 1 : 0));
                break;
            case Tool.Sculpt: Changed(editing.Sculpt(hit, sculptAction, brushSize, material, qpTool, ImGui.GetIO().KeyShift)); break;
            case Tool.Paste: PasteAt(session.Stable(hit.Cell + hit.Normal)); break;
        }
    }

    private void Place(BlueprintCell cell, int? replace, int quadrant)
    {
        if (chosenStack?.Item != null || chosenStack?.Block is Vintagestory.GameContent.BlockShapeFromAttributes && chosenStack.Attributes.HasAttribute("type"))
        {
            Changed(editing.PlaceStack(session.Stable(cell), chosenStack, replace, placementTurns, quadrant));
            return;
        }
        if (PlacementBlock() is { } code) Changed(replace is int id ? session.Replace(cell, id, code) : session.Add(cell, code));
    }

    private string? PlacementBlock()
    {
        var entered = material.Trim();
        var location = entered.Length > 0 ? new AssetLocation(entered) : null;
        var block = location == null ? null : capi.World.GetBlock(location);
        if (block?.Id is not > 0 || block.Code != location)
        { notice = BuildwrightLang.Get("ui.editor.invalid-material", entered); return null; }
        return Buildwright.Protocol.BlueprintOrientation.ResolveBlock(capi.World, block, placementTurns, null).Code.ToString();
    }

    private void RunEdit(Action action)
    {
        try { action(); }
        catch (Exception ex) { notice = ex.GetBaseException().Message; }
    }
    private void Changed(bool changed) => notice = changed ? string.Empty : L("ui.editor.cannot-edit");

    internal override void RequestClose()
    {
        if (!session.IsDirty) TryClose();
        else { confirmClose = true; focusConfirmation = true; }
    }
    public override void OnGuiClosed()
    {
        // The current ImGui frame can still reference the submitted texture.
        windows.ReleaseAfterFrame(preview);
        windows.ReleaseAfterFrame(inventory);
        windows.Remove(this);
    }

    internal static string ShiftEntity(ICoreClientAPI api, string payload, BlueprintCell offset)
    {
        using var input = new BinaryReader(new MemoryStream(Ascii85.Decode(payload)));
        string name = input.ReadString();
        var entity = api.ClassRegistry.CreateEntity(name);
        // The BinaryReader entry point is shared by 1.22 and 1.23. The latter
        // forwards to a span over the publicly visible buffer at offset zero.
        using var body = new MemoryStream();
        input.BaseStream.CopyTo(body);
        body.Position = 0;
        using var reader = new BinaryReader(body);
        typeof(Vintagestory.API.Common.Entities.Entity).GetMethod("FromBytes", [typeof(BinaryReader), typeof(bool)])!
            .Invoke(entity, [reader, false]);
        entity.DidImportOrExport(new BlockPos(offset.X, offset.Y, offset.Z, entity.Pos.Dimension));
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        writer.Write(name);
        entity.ToBytes(writer, false);
        return Ascii85.Encode(output.ToArray());
    }
}
