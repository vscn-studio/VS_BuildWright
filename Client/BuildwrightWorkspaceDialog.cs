using Buildwright.Core;
using System.Drawing;
using Vintagestory.API.Client;

namespace Buildwright.Client;

internal enum BuildwrightWorkspacePage { Selection, Library, Blueprints, Projection, Build, Materials, Differences, Region }

/// <summary>One dialog with three independent hit areas. Rebuild between input events, never inside a button callback.</summary>
internal sealed partial class BuildwrightWorkspaceDialog : GuiDialogGeneric
{
    private readonly BuildwrightModSystem owner;
    private bool playerControl, dirty, creative, closeAfterConfirm;
    private (bool Creative, BuildwrightWorkspacePage Page) menuState;
    private (bool Control, bool Locked, MirrorAxis Mirror) shortcutState;
    private Action? pending;
    private string question = "";
    private (int Width, int Height, double Scale) viewport;
    private (int X, int Y, int Capacity) sideLayout;
    private BuildwrightWorkspaceState state = new();
    private int sectionIndex;
    private const int Width = 296, Step = 38, ButtonSize = 32;
    private readonly List<Action<GuiComposer, int>> rows = [];
    private readonly List<Action> restoreInputs = [];
    internal BuildwrightWorkspacePage Page { get; private set; }
    internal bool Confirming => pending != null;

    private static readonly (BuildwrightWorkspacePage Page, string Icon, string Title, string? Key)[] Menu =
    [
        (BuildwrightWorkspacePage.Selection, "expand", "dock.selection", null),
        (BuildwrightWorkspacePage.Library, "bookshelf", "dock.library", "library-open"),
        (BuildwrightWorkspacePage.Blueprints, "blueprint", "blueprints-title", null),
        (BuildwrightWorkspacePage.Projection, "cube", "dock.projection", "projection-tool"),
        (BuildwrightWorkspacePage.Build, "claw-hammer", "dock.build", null),
        (BuildwrightWorkspacePage.Materials, "brick-pile", "dock.materials", "materials"),
        (BuildwrightWorkspacePage.Differences, "checklist", "dock.diff", "diff"),
        (BuildwrightWorkspacePage.Region, "move", "dock.region", null)
    ];

    internal BuildwrightWorkspaceDialog(ICoreClientAPI api, BuildwrightModSystem owner, string title)
        : base(title, api)
    {
        this.owner = owner;
        opacity = owner.GhostOpacity.ToString("0.##");
    }

    internal void ShowPage(BuildwrightWorkspacePage page)
    {
        if (Confirming) return;
        if (page == BuildwrightWorkspacePage.Region && !owner.IsCreativeMode) page = BuildwrightWorkspacePage.Selection;
        Page = page;
        sectionIndex = 0;
        SetPlayerControl(false);
        dirty = true;
        if (!IsOpened()) TryOpen();
    }

    internal bool TogglePlayerControl()
    {
        SetPlayerControl(!playerControl);
        return playerControl;
    }

    private void SetPlayerControl(bool enabled)
    {
        if (playerControl == enabled) return;
        playerControl = enabled;
        UnfocusElements();
        if (enabled) UnFocus();
        else if (IsOpened()) capi.Gui.RequestFocus(this);
        dirty = true;
    }

    // Outside immersive mouse mode, even one open Dialog prevents camera capture.
    public override EnumDialogType DialogType => playerControl ? EnumDialogType.HUD : EnumDialogType.Dialog;
    public override bool Focusable => !playerControl;
    public override bool PrefersUngrabbedMouse => !playerControl;
    public override bool CaptureAllInputs() => !playerControl && (Confirming || SingleComposer?.CurrentTabIndexElement is GuiElementTextInput);
    public override bool CaptureRawMouse() => Confirming;
    public override bool ShouldReceiveMouseEvents() => !playerControl && base.ShouldReceiveMouseEvents();

    public override void OnKeyDown(KeyEvent args)
    {
        if (!CaptureAllInputs())
        {
            foreach (var key in new[] { "library", "player-control" })
            {
                var hotkey = capi.Input.GetHotKeyByCode("buildwright-" + key);
                if (hotkey?.DidPress(args, capi.World, capi.World.Player, true) != true) continue;
                args.Handled = true;
                if (key == "library") TryClose();
                else owner.TogglePlayerControl();
                return;
            }
        }
        base.OnKeyDown(args);
    }

    public override void OnGuiOpened()
    {
        base.OnGuiOpened();
        viewport = default;
        Compose(GetSideLayout());
    }

    public override void OnGuiClosed()
    {
        playerControl = closeAfterConfirm = false;
        pending = null;
        UnfocusElements();
        base.OnGuiClosed();
    }

    internal void RefreshState()
    {
        if (!IsOpened() || dirty) return;
        if (creative != owner.IsCreativeMode)
        {
            pending = null;
            if (!owner.IsCreativeMode && Page == BuildwrightWorkspacePage.Region) ShowPage(BuildwrightWorkspacePage.Selection);
            dirty = true;
        }
        if (Confirming || SingleComposer?.CurrentTabIndexElement is GuiElementTextInput) return;
        var next = owner.GetWorkspaceState();
        dirty |= state.HasSelection != next.HasSelection || state.Dimensions.X != next.Dimensions.X
            || state.Dimensions.Y != next.Dimensions.Y || state.Dimensions.Z != next.Dimensions.Z
            || state.BlueprintName != next.BlueprintName || state.HasGhost != next.HasGhost || state.GhostLocked != next.GhostLocked
            || state.RotationDegrees != next.RotationDegrees || state.Mirror != next.Mirror
            || state.DisplayMode != next.DisplayMode || state.MatchingMode != next.MatchingMode
            || state.HasTracker != next.HasTracker;
        if (Page is BuildwrightWorkspacePage.Build or BuildwrightWorkspacePage.Materials or BuildwrightWorkspacePage.Differences)
            dirty |= state.Missing != next.Missing || state.Wrong != next.Wrong
                || state.Extra != next.Extra || state.Progress != next.Progress;
    }

    private (int, int, double) Viewport => (capi.Render.FrameWidth, capi.Render.FrameHeight, GuiElement.scaled(1));

    public override void OnRenderGUI(float deltaTime)
    {
        var layout = GetSideLayout();
        if (dirty || viewport != Viewport || sideLayout != layout) Compose(layout);
        base.OnRenderGUI(deltaTime);
    }

    private (int X, int Y, int Capacity) GetSideLayout()
    {
        var (width, height, scale) = Viewport;
        Span<Rectangle> obstacles = stackalloc Rectangle[2];
        int count = 0;
        foreach (var gui in capi.Gui.OpenedGuis)
        {
            if (gui.DialogType != EnumDialogType.HUD || gui.SingleComposer is not { Enabled: true } composer) continue;
            if (composer.DialogName != "coordinateshud" && composer.GetElement("mapElem") == null) continue;
            var b = composer.Bounds;
            obstacles[count++] = Rectangle.FromLTRB((int)Math.Floor(b.renderX / scale), (int)Math.Floor(b.renderY / scale),
                (int)Math.Ceiling((b.renderX + b.OuterWidth) / scale), (int)Math.Ceiling((b.renderY + b.OuterHeight) / scale));
            if (count == obstacles.Length) break;
        }
        return PlaceSidePanel((int)(width / scale), (int)(height / scale),
            (int)Math.Ceiling(GuiStyle.RightDialogMargin / scale), obstacles[..count]);
    }

    internal static (int X, int Y, int Capacity) PlaceSidePanel(int width, int height, int margin, ReadOnlySpan<Rectangle> obstacles)
    {
        const int panelWidth = Width + 24, gap = 10;
        const int top = 68;
        int x = Math.Max(0, width - margin - gap - panelWidth);
        // Try the right edge first. On short screens try beside the minimap.
        while (true)
        {
            int bottom = height - (x >= width / 2 + 180 ? 108 : 168);
            int bestY = top, available = 0, nextX = x;
            for (int i = -1; i < obstacles.Length; i++)
            {
                int y = i < 0 ? top : Math.Max(top, obstacles[i].Bottom + gap);
                int end = bottom;
                foreach (var hud in obstacles)
                {
                    if (hud.Right + gap <= x || hud.Left >= x + panelWidth + gap || hud.Bottom + gap <= y) continue;
                    end = Math.Min(end, hud.Top - gap);
                    nextX = Math.Min(nextX, hud.Left - panelWidth - gap);
                }
                if (end - y > available) (bestY, available) = (y, end - y);
            }
            int capacity = (available - 48) / Step;
            if (capacity >= 3 || nextX < 0 || nextX == x) return (x, bestY, Math.Max(3, capacity));
            x = nextX;
        }
    }

    private void Compose((int X, int Y, int Capacity) layout)
    {
        dirty = false;
        sideLayout = layout;
        bool resized = viewport != Viewport;
        viewport = Viewport;
        state = owner.GetWorkspaceState();
        creative = owner.IsCreativeMode;
        if (resized || Confirming) ClearComposers();
        else SingleComposer?.Dispose();
        rows.Clear();
        restoreInputs.Clear();
        int capacity = layout.Capacity;
        if (Confirming) ConfirmationRows();
        else
        {
            switch (Page)
            {
                case BuildwrightWorkspacePage.Selection: SelectionRows(); break;
                case BuildwrightWorkspacePage.Library: LibraryRows(capacity); break;
                case BuildwrightWorkspacePage.Blueprints: FileRows(); break;
                case BuildwrightWorkspacePage.Projection: ProjectionRows(); break;
                case BuildwrightWorkspacePage.Build: BuildRows(); break;
                case BuildwrightWorkspacePage.Materials: MaterialRows(capacity); break;
                case BuildwrightWorkspacePage.Differences: DiffRows(capacity); break;
                case BuildwrightWorkspacePage.Region: RegionRows(); break;
            }
        }
        int pageSize = rows.Count > capacity ? capacity - 1 : capacity;
        int pages = Math.Max(1, (rows.Count + pageSize - 1) / pageSize);
        if (!Confirming) sectionIndex = Math.Clamp(sectionIndex, 0, pages - 1);
        int index = Confirming ? 0 : sectionIndex;
        var visible = rows.Skip(index * pageSize).Take(pageSize).ToList();
        if (pages > 1) visible.Add((c, y) => Pager(c, y, index, pages, i => sectionIndex = i));
        // RightTop is reserved for the HUD stack. Coordinates follow the first panel in that area.
        var side = Panel("tools", EnumDialogArea.None, layout.X, layout.Y, Width + 24, 48 + Step * visible.Count);
        string title = Confirming ? L("ui.library.confirm") : W(Menu.First(m => m.Page == Page).Title);
        side.AddStaticText(title, BuildwrightUiStyle.SectionFont(), ElementBounds.Fixed(12, 9, Width, 28));
        for (int i = 0; i < visible.Count; i++) visible[i](side, 40 + i * Step);
        SingleComposer = side.Compose(false);
        foreach (var restore in restoreInputs) restore();
        restoreInputs.Clear();
        if (Confirming) return;
        if (Composers["menu"] == null || menuState != (creative, Page))
        {
            Composers["menu"]?.Dispose();
            menuState = (creative, Page);
            ComposeMenu();
        }
        if (Composers["shortcuts"] == null || shortcutState != (playerControl, state.GhostLocked, state.Mirror))
        {
            Composers["shortcuts"]?.Dispose();
            shortcutState = (playerControl, state.GhostLocked, state.Mirror);
            ComposeShortcuts();
        }
    }

    private GuiComposer Panel(string name, EnumDialogArea area, int x, int y, int width, int height) =>
        capi.Gui.CreateCompo("buildwright-" + name, ElementBounds.Fixed(area, x, y, width, height))
            .AddShadedDialogBG(ElementBounds.Fill, false);

    private void ComposeMenu()
    {
        int count = creative ? Menu.Length : Menu.Length - 1;
        const int stride = 42;
        var c = Panel("menu", EnumDialogArea.CenterTop, 0, 8, 70 + count * stride, 52);
        int x = 6;
        foreach (var item in Menu.Take(count))
        {
            string hint = Shortcut(W(item.Title), item.Key);
            Icon(c, x + (stride - 36) / 2, 8, item.Icon, hint, () => ShowPage(item.Page), Page == item.Page, 36);
            x += stride;
        }
        Icon(c, x + 15, 8, "cancel", Shortcut(W("close"), "library"), CloseAfterClick, false, 36);
        Composers["menu"] = c.Compose(false);
    }

    // GuiManager requests focus after dispatching a click. Keep the dialog registered until then.
    private void CloseAfterClick() => capi.Event.EnqueueMainThreadTask(() =>
    {
        if (IsOpened()) TryClose();
    }, "buildwright-close-workspace");

    private void ComposeShortcuts()
    {
        var c = Panel("shortcuts", EnumDialogArea.CenterBottom, 0, -108, 336, 48);
        Icon(c, 8, 8, playerControl ? "player" : "arrow-cursor", Shortcut(W("control"), "player-control"), owner.TogglePlayerControl, playerControl);
        Icon(c, 54, 8, state.GhostLocked ? "crosshair" : "plain-padlock", Shortcut(W(state.GhostLocked ? "dock.unlock" : "dock.lock"), "place"), owner.WorkspaceTogglePlacement, state.GhostLocked);
        Icon(c, 92, 8, "anticlockwise-rotation", W("rotate-left"), () => owner.WorkspaceRotate(-1));
        Icon(c, 130, 8, "clockwise-rotation", Shortcut(W("rotate-right"), "rotate"), () => owner.WorkspaceRotate(1));
        Icon(c, 168, 8, "mirror-mirror", Shortcut(W("mirror"), "mirror"), owner.WorkspaceCycleMirror, state.Mirror != MirrorAxis.None);
        Icon(c, 214, 8, "layer-down", Shortcut(W("layer-down"), "layer-down"), () => owner.WorkspaceAdjustLayer(-1));
        Icon(c, 252, 8, "layer-up", Shortcut(W("layer-up"), "layer-up"), () => owner.WorkspaceAdjustLayer(1));
        Icon(c, 296, 8, "progress", Shortcut(W("toggle-hud"), "checklist"), owner.WorkspaceToggleHud);
        Composers["shortcuts"] = c.Compose(false);
    }

    private string Shortcut(string text, string? code)
    {
        string key = code == null ? "" : owner.HotkeyLabel("buildwright-" + code, "");
        return key.Length == 0 ? text : $"{text}  [{key}]";
    }

    private static string L(string key, params object[] args) => BuildwrightLang.Get(key, args);
    private static string W(string key, params object[] args) => L("ui.workbench." + key, args);
    private static ElementBounds Box(int x, int y, int width) => ElementBounds.Fixed(x + 12, y, width, ButtonSize);

    private static void Hint(GuiComposer c, ElementBounds bounds, string text)
    {
        string key = $"hint-{bounds.fixedX}-{bounds.fixedY}";
        c.AddHoverText(text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"),
            CairoFont.WhiteSmallText(), 300, bounds.FlatCopy(), key);
        c.GetHoverText(key).SetAutoWidth(true);
    }

    private void Icon(GuiComposer c, int x, int y, string icon, string hint, Action action, bool active = false, int size = ButtonSize)
    {
        var bounds = ElementBounds.Fixed(x, y, size, size);
        string key = $"{icon}-{x}-{y}";
        c.AddIconButton(BuildwrightUiStyle.Icon(capi, icon), _ =>
        {
            if (active) c.GetToggleButton(key).SetValue(true);
            action();
            dirty = true;
        }, bounds, key);
        var button = c.GetToggleButton(key);
        // Momentary actions reset on release. Keep selected tabs pressed when clicked again.
        button.Toggleable = active;
        button.SetValue(active);
        Hint(c, bounds, hint);
    }

    private static string Fit(string text, CairoFont font, int width)
    {
        double available = GuiElement.scaled(width - 4);
        if (font.GetTextExtents(text).XAdvance <= available) return text;
        int end = Math.Min(text.Length, width / 3);
        while (end > 0 && font.GetTextExtents(text[..end] + "…").XAdvance > available) end--;
        if (end > 0 && char.IsHighSurrogate(text[end - 1])) end--;
        return text[..end] + "…";
    }

    private static void Label(GuiComposer c, int y, string value, int x = 0, int width = Width, string? tip = null)
    {
        var font = BuildwrightUiStyle.BodyFont();
        c.AddStaticText(Fit(value, font, width), font, Box(x, y + 5, width));
        Hint(c, Box(x, y, width), tip ?? value);
    }

    private void Button(GuiComposer c, int y, int x, int width, string text, Action action, string? hint = null, bool active = false)
    {
        var bounds = Box(x, y, width);
        string label = Fit(text, CairoFont.SmallButtonText(), width - 12);
        if (active)
        {
            string key = $"active-{x}-{y}";
            c.AddToggleButton(label, CairoFont.WhiteSmallText(), _ => { action(); dirty = true; }, bounds, key);
            c.GetToggleButton(key).SetValue(true);
        }
        else c.AddSmallButton(label, () => { action(); dirty = true; return true; }, bounds);
        Hint(c, bounds, hint ?? text);
    }

    private void Input(GuiComposer c, int y, int x, int width, string label, string value, Action<string> change, string? hint = null)
    {
        var bounds = Box(x, y, width);
        string key = $"field-{x}-{y}";
        c.AddTextInput(bounds, change, key: key);
        restoreInputs.Add(() =>
        {
            var input = c.GetTextInput(key);
            input.SetPlaceHolderText(label);
            if (value.Length > 0) input.SetValue(value);
        });
        Hint(c, bounds, hint ?? label);
    }

    private void Line(string text, string? hint = null) => rows.Add((c, y) => Label(c, y, text, tip: hint));
    private void Pair(string a, Action left, string b, Action right, string? leftTip = null, string? rightTip = null) =>
        rows.Add((c, y) =>
        {
            Button(c, y, 0, 145, a, left, leftTip);
            Button(c, y, 151, 145, b, right, rightTip);
        });

    private void Pager(GuiComposer c, int y, int index, int count, Action<int> select)
    {
        if (index > 0) Icon(c, 12, y, "previous-button", L("ui.library.previous"), () => select(index - 1));
        c.AddStaticText(L("ui.library.page", index + 1, count), CairoFont.WhiteSmallText(),
            EnumTextOrientation.Center, Box(40, y + 5, Width - 80));
        if (index + 1 < count) Icon(c, 276, y, "next-button", L("ui.library.next"), () => select(index + 1));
    }

    internal void Confirm(string message, Action accepted)
    {
        if (Confirming) return;
        question = message;
        pending = accepted;
        closeAfterConfirm = !IsOpened();
        SetPlayerControl(false);
        dirty = true;
        if (closeAfterConfirm) TryOpen();
    }

    private void FinishConfirmation(bool accept)
    {
        var action = pending;
        pending = null;
        if (closeAfterConfirm) CloseAfterClick();
        if (accept) action?.Invoke();
        dirty = true;
    }

    public override bool OnEscapePressed()
    {
        if (!Confirming) return base.OnEscapePressed();
        FinishConfirmation(false);
        return true;
    }

    private void ConfirmationRows()
    {
        rows.Add((c, y) =>
        {
            var bounds = ElementBounds.Fixed(12, y, Width, 72);
            c.AddStaticText(question, CairoFont.WhiteSmallText(), bounds);
            Hint(c, bounds, question);
        });
        rows.Add((_, _) => { });
        Pair(W("cancel"), () => FinishConfirmation(false), L("ui.library.confirm"), () => FinishConfirmation(true), null, question);
    }
}

internal sealed class BuildwrightWorkspaceState
{
    public bool HasSelection { get; init; }
    public Int3 Dimensions { get; init; } = new();
    public long SelectionCells { get; init; }
    public string? BlueprintName { get; init; }
    public bool HasGhost { get; init; }
    public bool GhostLocked { get; init; }
    public int RotationDegrees { get; init; }
    public MirrorAxis Mirror { get; init; }
    public GhostDisplayMode DisplayMode { get; init; }
    public MatchingMode MatchingMode { get; init; }
    public bool HasTracker { get; init; }
    public double Progress { get; init; }
    public int Missing { get; init; }
    public int Wrong { get; init; }
    public int Extra { get; init; }
}
