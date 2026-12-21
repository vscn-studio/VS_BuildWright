using Buildwright.Core;
using System.Drawing;
using System.Reflection;
using Vintagestory.API.Client;

namespace Buildwright.Client;

internal enum BuildwrightWorkspacePage { Selection, Library, Blueprints, Projection, Build, Materials, Differences, Region, Community }

/// <summary>One dialog with independent panels. Rebuild between input events, never inside a button callback.</summary>
internal sealed partial class BuildwrightWorkspaceDialog : GuiDialogGeneric
{
    private readonly BuildwrightModSystem owner;
    private bool playerControl, dirty, creative, closeAfterConfirm;
    private (bool Creative, BuildwrightWorkspacePage Page) menuState;
    private (bool Control, bool HasGhost, bool Move, bool Locked, MirrorAxis Mirror, bool AutoPlace, bool Hud) shortcutState;
    private Action? pending;
    private string question = "";
    private (int Width, int Height, double Scale) viewport;
    private (int X, int Y, int Capacity) sideLayout;
    private BuildwrightWorkspaceState state = new();
    private int sectionIndex;
    private const int Width = 296, Step = 38, ButtonSize = 32;
    // HudIngameError occupies the center strip 130–160 GUI units above the bottom.
    internal const int ShortcutOffset = 168, ShortcutHeight = ButtonSize + 8;
    private const int BaseShortcutWidth = 376, FullShortcutWidth = BaseShortcutWidth + 152;
    internal const int BottomClearance = ShortcutOffset + ShortcutHeight + 8;
    private const int MenuTop = 8, MenuHeight = 52;
    internal const int MenuClearance = MenuTop + MenuHeight + 8;
    private readonly List<Action<GuiComposer, int>> rows = [];
    private readonly List<Action> restoreInputs = [];
    internal BuildwrightWorkspacePage Page { get; private set; }
    internal bool Confirming => pending != null || communityPopup != null || communityNotice != null;

    private static readonly (BuildwrightWorkspacePage Page, string Icon, string Title, string? Key)[] Menu =
    [
        (BuildwrightWorkspacePage.Selection, "expand", "dock.selection", null),
        (BuildwrightWorkspacePage.Library, "bookshelf", "dock.library", "library-open"),
        (BuildwrightWorkspacePage.Community, "wireframe-globe", "dock.community", null),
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
        SetPlayerControl(false);
        if (page == BuildwrightWorkspacePage.Community) RequestCommunityAccess(() => SelectPage(page));
        else SelectPage(page);
        if (!IsOpened()) TryOpen();
    }

    private void SelectPage(BuildwrightWorkspacePage page)
    {
        if (page == BuildwrightWorkspacePage.Region && !owner.IsCreativeMode) page = BuildwrightWorkspacePage.Selection;
        if (page != BuildwrightWorkspacePage.Community && Page == BuildwrightWorkspacePage.Community) CloseCommunity();
        Page = page;
        sectionIndex = fileScroll.Offset = 0;
        dirty = true;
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
    private bool EditingText => SingleComposer?.CurrentTabIndexElement is GuiElementTextInput
        || Composers["library"]?.CurrentTabIndexElement is GuiElementTextInput;
    public override bool CaptureAllInputs() => !playerControl && (Confirming || EditingText);
    public override void OnMouseDown(MouseEvent args)
    {
        // A handled click stops dispatch to the remaining composers.
        if (Composers["library"] is { } library)
        {
            if (!library.Bounds.PointInside(args.X, args.Y)) library.UnfocusOwnElements();
            else SingleComposer?.UnfocusOwnElements();
        }
        base.OnMouseDown(args);
    }
    public override bool CaptureRawMouse() => Confirming;
    public override bool ShouldReceiveMouseEvents() => !playerControl && base.ShouldReceiveMouseEvents();

    public override void OnKeyDown(KeyEvent args)
    {
        if (communityNotice != null)
        {
            // A search or login keystroke must never grant access or open a link.
            if (args.KeyCode == (int)GlKeys.Enter) args.Handled = true;
            else base.OnKeyDown(args);
            return;
        }
        if (communityPopup != null)
        {
            if (args.KeyCode == (int)GlKeys.Enter)
            {
                args.Handled = true;
                if (communityPopup == Popup.Login && communityAction == null && !dirty) SignIn();
                return;
            }
            base.OnKeyDown(args);
            return;
        }
        if (Page == BuildwrightWorkspacePage.Community && EditingText && args.KeyCode == (int)GlKeys.Enter)
        {
            FindCommunity(communityQuery);
            args.Handled = true;
            return;
        }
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
        ResetCommunityAccess();
        if (communityPopup == Popup.Login) ClearComposers();
        CloseCommunityPopup();
        UnfocusElements();
        CloseCommunity();
        ClearLibrary();
        fileScroll.Bar = null;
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
        if (Confirming || EditingText) return;
        if (Page == BuildwrightWorkspacePage.Library && selectionOrigin != owner.SelectionOrigin) dirty = true;
        var next = owner.GetWorkspaceState();
        dirty |= state.HasSelection != next.HasSelection || state.Dimensions.X != next.Dimensions.X
            || state.Dimensions.Y != next.Dimensions.Y || state.Dimensions.Z != next.Dimensions.Z
            || state.BlueprintName != next.BlueprintName || state.HasGhost != next.HasGhost || state.GhostLocked != next.GhostLocked
            || state.AutoPlaceEnabled != next.AutoPlaceEnabled || state.HudVisible != next.HudVisible
            || state.MovePreview != next.MovePreview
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
        if (communityNotice == null)
        {
            if (communityPopup != null) PollCommunityAction();
            else if (Page == BuildwrightWorkspacePage.Community && !EditingText) PollCommunity();
        }
        var layout = GetSideLayout();
        if (dirty || viewport != Viewport || communityPopup == null && sideLayout != layout) Compose(layout);
        allowPreviewLoad = true;
        base.OnRenderGUI(deltaTime);
    }

    private (int X, int Y, int Capacity) GetSideLayout()
    {
        var (width, height, scale) = Viewport;
        Span<Rectangle> obstacles = stackalloc Rectangle[3];
        var legend = owner.LegendBounds;
        int count = 0;
        foreach (var gui in capi.Gui.OpenedGuis)
        {
            if (gui.DialogType != EnumDialogType.HUD || gui.SingleComposer is not { Enabled: true } composer) continue;
            if (composer.DialogName != "coordinateshud" && composer.GetElement("mapElem") == null) continue;
            var b = composer.Bounds;
            obstacles[count++] = Rectangle.FromLTRB((int)Math.Floor(b.renderX / scale), (int)Math.Floor(b.renderY / scale),
                (int)Math.Ceiling((b.renderX + b.OuterWidth) / scale), (int)Math.Ceiling((b.renderY + b.OuterHeight) / scale));
            if (count == 2) break;
        }
        int w = (int)(width / scale), h = (int)(height / scale);
        int margin = (int)Math.Ceiling(GuiStyle.RightDialogMargin / scale);
        if (!legend.IsEmpty) obstacles[count++] = legend;
        var layout = PlaceSidePanel(w, h, margin, obstacles[..count]);
        if (Page == BuildwrightWorkspacePage.Library && layout.X < 310)
        {
            // If moving beside the map would cover the library, use a shorter file panel below it.
            int x = Math.Max(0, w - margin - Width - 34);
            int y = 68;
            foreach (var hud in obstacles[..count])
                if (hud.Right > x && hud.Bottom + 10 + 48 + 3 * Step <= h - 8) y = Math.Max(y, hud.Bottom + 10);
            int bottom = legend.IsEmpty ? h - 8 : legend.Top - 10;
            if (x < w / 2 + FullShortcutWidth / 2) bottom = Math.Min(bottom, h - BottomClearance);
            return (x, y, Math.Max(3, (bottom - 48 - y) / Step));
        }
        return layout;
    }

    internal static (int X, int Y, int Capacity) PlaceSidePanel(int width, int height, int margin, ReadOnlySpan<Rectangle> obstacles)
    {
        const int panelWidth = Width + 24, gap = 10;
        const int top = 68;
        int x = Math.Max(0, width - margin - gap - panelWidth);
        // Try the right edge first. On short screens try beside the minimap.
        while (true)
        {
            int bottom = height - (x >= width / 2 + FullShortcutWidth / 2 ? 108 : BottomClearance);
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
        Composers["community-info"]?.Dispose();
        Composers.Remove("community-info");
        if (Page != BuildwrightWorkspacePage.Library || Confirming) ClearLibrary();
        bool files = !Confirming && Page is BuildwrightWorkspacePage.Library or BuildwrightWorkspacePage.Blueprints;
        if (!files || resized) fileScroll.Bar = null;
        if (resized || Confirming) ClearComposers();
        else SingleComposer?.Dispose();
        rows.Clear();
        restoreInputs.Clear();
        if (communityNotice != null) ComposeCommunityNotice();
        else if (communityPopup != null) ComposeCommunityPopup();
        else if (!Confirming && Page == BuildwrightWorkspacePage.Community) ComposeCommunity();
        else ComposeTools(layout, files);
        foreach (var restore in restoreInputs) restore();
        restoreInputs.Clear();
        if (Confirming) return;
        if (Composers["menu"] == null || menuState != (creative, Page))
        {
            Composers["menu"]?.Dispose();
            menuState = (creative, Page);
            ComposeMenu();
        }
        var shortcuts = (playerControl, state.HasGhost, state.MovePreview, state.GhostLocked, state.Mirror, state.AutoPlaceEnabled, state.HudVisible);
        if (Composers["shortcuts"] == null || shortcutState != shortcuts)
        {
            Composers["shortcuts"]?.Dispose();
            shortcutState = shortcuts;
            ComposeShortcuts();
        }
    }

    private void ComposeTools((int X, int Y, int Capacity) layout, bool files)
    {
        int capacity = layout.Capacity;
        if (Confirming) ConfirmationRows();
        else
        {
            switch (Page)
            {
                case BuildwrightWorkspacePage.Selection: SelectionRows(); break;
                case BuildwrightWorkspacePage.Library: ComposeLibrary(layout.X); FileRows(); break;
                case BuildwrightWorkspacePage.Blueprints: FileRows(); break;
                case BuildwrightWorkspacePage.Projection: ProjectionRows(); break;
                case BuildwrightWorkspacePage.Build: BuildRows(); break;
                case BuildwrightWorkspacePage.Materials: MaterialRows(capacity); break;
                case BuildwrightWorkspacePage.Differences: DiffRows(capacity); break;
                case BuildwrightWorkspacePage.Region: RegionRows(); break;
            }
        }
        int pageSize = !files && rows.Count > capacity ? capacity - 1 : capacity;
        int pages = Math.Max(1, (rows.Count + pageSize - 1) / pageSize);
        if (!Confirming) sectionIndex = Math.Clamp(sectionIndex, 0, pages - 1);
        int index = Confirming ? 0 : sectionIndex;
        int first = files ? fileScroll.Clamp(rows.Count, capacity) : index * pageSize;
        var visible = rows.Skip(first).Take(pageSize).ToList();
        if (!files && pages > 1) visible.Add((c, y) => Pager(c, y, index, pages, i => sectionIndex = i));
        // RightTop is reserved for the HUD stack. Coordinates follow the first panel in that area.
        var side = Panel("tools", EnumDialogArea.None, layout.X, layout.Y, Width + 24, 48 + Step * visible.Count);
        var sidePage = Page == BuildwrightWorkspacePage.Library ? BuildwrightWorkspacePage.Blueprints : Page;
        string title = Confirming ? L("ui.library.confirm") : W(Menu.First(m => m.Page == sidePage).Title);
        int titleWidth = state.HasTracker && !Confirming ? 184 : Width;
        side.AddStaticText(Fit(title, BuildwrightUiStyle.SectionFont(), titleWidth), BuildwrightUiStyle.SectionFont(),
            ElementBounds.Fixed(12, 9, titleWidth, 28));
        if (state.HasTracker && !Confirming)
            side.AddStaticText(W("matching." + state.MatchingMode.ToString().ToLowerInvariant()),
                BuildwrightUiStyle.DetailFont(), EnumTextOrientation.Right, ElementBounds.Fixed(198, 12, 108, 23));
        for (int i = 0; i < visible.Count; i++) visible[i](side, 40 + i * Step);
        if (files) AddRowScroll(side, fileScroll, rows.Count, capacity, Width - 1, 40, Step);
        SingleComposer = side.Compose(false);
    }

    private GuiComposer Panel(string name, EnumDialogArea area, int x, int y, int width, int height) =>
        capi.Gui.CreateCompo("buildwright-" + name, ElementBounds.Fixed(area, x, y, width, height))
            .AddShadedDialogBG(ElementBounds.Fill, false);

    private void ComposeMenu()
    {
        int count = creative ? Menu.Length : Menu.Length - 1;
        const int stride = 42;
        const int accountWidth = 94;
        var c = Panel("menu", EnumDialogArea.CenterTop, 0, MenuTop, 70 + accountWidth + (count + 1) * stride, MenuHeight);
        int x = 6;
        foreach (var item in Menu.Take(count))
        {
            string hint = Shortcut(W(item.Title), item.Key);
            Icon(c, x + (stride - 36) / 2, 8, item.Icon, hint, () => ShowPage(item.Page), Page == item.Page, 36);
            x += stride;
        }
        Icon(c, x + 3, 8, "kofi_symbol", L("ui.kofi"), () => capi.Gui.OpenLink("https://ko-fi.com/vscnstudio"), false, 36);
        x += stride;
        Button(c, 10, x - 6, accountWidth - 4, CommunityUser ?? L("ui.community.login"),
            OpenCommunityAccount, L(CommunityUser == null ? "ui.community.account" : "ui.community.account-title"));
        x += accountWidth;
        Icon(c, x + 15, 8, "cancel", Shortcut(W("close-workbench"), "library"), CloseAfterClick, false, 36);
        Composers["menu"] = c.Compose(false);
    }

    // GuiManager requests focus after dispatching a click. Keep the dialog registered until then.
    private void CloseAfterClick() => capi.Event.EnqueueMainThreadTask(() =>
    {
        if (IsOpened()) TryClose();
    }, "buildwright-close-workspace");

    private void ComposeShortcuts()
    {
        bool showClose = state.HasGhost && viewport.Width / viewport.Scale >= FullShortcutWidth;
        var c = Panel("shortcuts", EnumDialogArea.CenterBottom, 0, -ShortcutOffset,
            showClose ? FullShortcutWidth : BaseShortcutWidth, ShortcutHeight);
        Icon(c, 8, 4, playerControl ? "player" : "arrow-cursor", Shortcut(W(playerControl ? "control-cursor" : "control"), "player-control"), owner.TogglePlayerControl, playerControl);
        Icon(c, 54, 4, state.GhostLocked ? "crosshair" : "plain-padlock", Shortcut(LockAction, "place"), owner.WorkspaceTogglePlacement, state.GhostLocked);
        Icon(c, 92, 4, "anticlockwise-rotation", W("rotate-left"), () => owner.WorkspaceRotate(-1));
        Icon(c, 130, 4, "clockwise-rotation", Shortcut(W("rotate-right"), "rotate"), () => owner.WorkspaceRotate(1));
        Icon(c, 168, 4, "mirror-mirror", Shortcut(W("mirror"), "mirror"), owner.WorkspaceCycleMirror, state.Mirror != MirrorAxis.None);
        Icon(c, 214, 4, "layer-down", Shortcut(W("layer-down"), "layer-down"), () => owner.WorkspaceAdjustLayer(-1));
        Icon(c, 252, 4, "layer-up", Shortcut(W("layer-up"), "layer-up"), () => owner.WorkspaceAdjustLayer(1));
        Icon(c, 298, 4, "auto-place", W(state.AutoPlaceEnabled ? "auto-place-off" : "auto-place"), owner.WorkspaceToggleAutoPlace, state.AutoPlaceEnabled);
        Icon(c, 336, 4, "progress", Shortcut(W(state.HudVisible ? "hide-hud" : "show-hud"), "checklist"), owner.WorkspaceToggleHud, state.HudVisible);
        if (showClose) CloseProjectionButton(c, 4, BaseShortcutWidth - 8, 140);
        Composers["shortcuts"] = c.Compose(false);
    }

    private string LockAction => W(state.GhostLocked ? "dock.unlock" : "dock.lock");

    private void CloseProjectionButton(GuiComposer c, int y, int x, int width) =>
        Button(c, y, x, width, W(state.MovePreview ? "close-move" : "close-projection"),
            owner.WorkspaceCloseProjection, W(state.MovePreview ? "close-move-hint" : "close-projection-hint"));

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
        if (string.IsNullOrWhiteSpace(text)) return;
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
        string label = Fit(value, font, width);
        c.AddStaticText(label, font, Box(x, y + 5, width));
        if (label != value || (tip != null && tip != value)) Hint(c, Box(x, y, width), tip ?? value);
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
        if (label != text || (hint != null && hint != text)) Hint(c, bounds, hint ?? text);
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
            if (value.Length > 0) SetTextInputValue(input, value);
        });
        if (hint != null && hint != label) Hint(c, bounds, hint);
    }

    private void Line(string text, string? hint = null) => rows.Add((c, y) => Label(c, y, text, tip: hint));

    // GuiElementTextInput changed SetValue(string, bool) to SetValue(string)
    // between Vintage Story 1.22 builds. Resolve the available overload at
    // runtime so the workbench can open on both API shapes.
    internal static void SetTextInputValue(GuiElementTextInput input, string value)
    {
        var methods = input.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Where(method => method.Name == "SetValue")
            .ToArray();
        var one = methods.FirstOrDefault(method =>
        {
            var parameters = method.GetParameters();
            return parameters.Length == 1 && parameters[0].ParameterType == typeof(string);
        });
        if (one != null)
        {
            one.Invoke(input, [value]);
            return;
        }
        var two = methods.FirstOrDefault(method =>
        {
            var parameters = method.GetParameters();
            return parameters.Length == 2 && parameters[0].ParameterType == typeof(string) &&
                parameters[1].ParameterType == typeof(bool);
        });
        if (two != null)
        {
            two.Invoke(input, [value, false]);
            return;
        }
        throw new MissingMethodException(input.GetType().FullName, "SetValue");
    }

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
        if (communityNotice != null)
        {
            FinishCommunityNotice(false);
            return true;
        }
        if (communityPopup != null)
        {
            CloseCommunityPopup();
            return true;
        }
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
            if (question.Length > 56) Hint(c, bounds, question);
        });
        rows.Add((_, _) => { });
        Pair(W("cancel"), () => FinishConfirmation(false), L("ui.library.confirm"), () => FinishConfirmation(true));
    }
}

internal sealed class BuildwrightWorkspaceState
{
    public bool HasSelection { get; init; }
    public Int3 Dimensions { get; init; } = new();
    public long SelectionCells { get; init; }
    public string? BlueprintName { get; init; }
    public bool HasGhost { get; init; }
    public bool MovePreview { get; init; }
    public bool GhostLocked { get; init; }
    public bool HudVisible { get; init; }
    public bool AutoPlaceEnabled { get; init; }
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
