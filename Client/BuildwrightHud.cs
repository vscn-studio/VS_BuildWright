using Buildwright.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Buildwright.Client;

/// <summary>
/// Build progress HUD. Values are pushed after each tracker scan instead of
/// recomposing a rich-text texture every render frame.
/// </summary>
internal sealed class BuildwrightHud : HudElement
{
    private const string ComposerKey = "buildwright-progress-hud";
    private const int ChatTopOffset = 210;
    private const int HudMaterialOffset = 170;
    private const int ScreenTopMargin = 8;
    private const int MaxMaterialViewportHeight = 620;
    private const int BottomPadding = 8;
    private const int TextLineHeight = 24;
    private const int ProgressBarTop = 8;
    private const int ProgressBarHeight = 26;
    private const int ProgressBarStart = 14;
    private const int ProgressBarMinimumWidth = 140;
    private const int CopyButtonWidth = 28;
    private const int CopyButtonHeight = 28;
    private const int CopyButtonGap = 6;
    private const int MaterialsTop = 48;
    internal const int MaterialRowHeight = 38;
    private const int MaxMaterialRows = 14;
    private readonly BuildwrightTracker tracker;
    private readonly MatchingMode matchingMode;
    private readonly BuildwrightControlHud? controls;
    private (int Width, int Height, double Scale, int Offset, int Mask, GhostDisplayMode Display)? legendState;
    internal System.Drawing.Rectangle LegendBounds { get; private set; }
    private readonly string title;
    private readonly IReadOnlyList<string> missingMods;
    private readonly Action<string> copyMaterials;
    private readonly Dictionary<string, ItemStack?> materialStacks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lazy<Dictionary<string, Block>> inventoryBlocks;
    private int width;
    private int height;
    private int scrollOffset;
    private double guiScale;
    private double renderedProgress = -1;
    private DiffResult current = new();
    private long lastMaterialRefreshMs;

    // Draw above the chat overlay; the panel is intentionally positioned just
    // above the chat window at the lower-left edge.
    public override double DrawOrder => 0.45;
    public override bool Focusable => false;
    public override bool ShouldReceiveKeyboardEvents() => false;

    public BuildwrightHud(ICoreClientAPI capi, BuildwrightTracker tracker, string title, Action<string> copyMaterials, BlueprintDocument? document, MatchingMode mode, BuildwrightControlHud? controls) : base(capi)
    {
        this.tracker = tracker;
        this.controls = controls;
        matchingMode = mode;
        this.title = title;
        this.copyMaterials = copyMaterials;
        missingMods = document == null ? Array.Empty<string>() : BlueprintInspector.Inspect(document, capi.World, mode)
            .MissingDependencies.Select(id => BlueprintInspector.FormatDependency(document.Metadata, id)).ToArray();
        inventoryBlocks = new(() => MaterialIcon.IndexInventoryBlocks(capi.World.Blocks));
        Compose();
        Refresh();
    }

    private void Compose()
    {
        width = CalculateWidth();
        height = CalculateHeight();
        // LeftBottom already accounts for the element height. Only offset the
        // bottom edge by the chat window height; subtracting height again would
        // push large material panels off the top of the screen.
        guiScale = GuiElement.scaled(1);
        renderedProgress = -1;
        var root = ElementBounds.Fixed(EnumDialogArea.LeftBottom, GuiStyle.DialogToScreenPadding,
            -(ChatTopOffset + HudMaterialOffset), width, height);
        var content = ElementBounds.Fixed(0, 0, width, height);
        Composers[ComposerKey]?.Dispose();
        Composers.Remove(ComposerKey);
        var composer = capi.Gui.CreateCompo(ComposerKey, root)
                .AddGameOverlay(ElementBounds.Fill, GuiStyle.DialogLightBgColor)
                .BeginChildElements(content)
                .AddStatbar(ElementBounds.Fixed(ProgressBarStart, ProgressBarTop,
                    Math.Max(ProgressBarMinimumWidth, width - ProgressBarStart - 14 - CopyButtonGap - CopyButtonWidth), ProgressBarHeight),
                    GuiStyle.FoodBarColor, "progress-bar")
                .AddDynamicText("", BuildwrightUiStyle.HudFont().WithOrientation(EnumTextOrientation.Center),
                    ElementBounds.Fixed(ProgressBarStart, ProgressBarTop + 2,
                        Math.Max(ProgressBarMinimumWidth, width - ProgressBarStart - 14 - CopyButtonGap - CopyButtonWidth), ProgressBarHeight),
                    "progress-text")
                .AddIconButton(BuildwrightUiStyle.Icon(capi, "files"), _ => copyMaterials(BuildMaterialClipboardText()),
                    ElementBounds.Fixed(width - 14 - CopyButtonWidth, ProgressBarTop - 1, CopyButtonWidth, CopyButtonHeight), "copy-materials")
                .AddHoverText(BuildwrightLang.Get("ui.workbench.copy-materials"), CairoFont.WhiteSmallText(), 240,
                    ElementBounds.Fixed(width - 14 - CopyButtonWidth, ProgressBarTop - 1, CopyButtonWidth, CopyButtonHeight))
                .AddDynamicText(string.Empty, BuildwrightUiStyle.HudFont().WithOrientation(EnumTextOrientation.Center),
                    ElementBounds.Fixed(14, MaterialsTop, width - 28, DiffLineCount() * TextLineHeight), "diff-text")
                .AddInteractiveElement(new BuildwrightMaterialList(capi,
                    ElementBounds.Fixed(14, MaterialsY(), width - 48, MaterialViewportHeight()),
                    () => tracker.Materials, () => scrollOffset, value => scrollOffset = value,
                    MaximumScrollOffset, ResolveMaterialStack, ResolveIconStack, inventoryBlocks, missingMods), "materials")
            .EndChildElements();
        var materialList = (BuildwrightMaterialList)composer.GetElement("materials");
        materialList.AddTextRows(composer);
        if (MaximumScrollOffset() > 0)
        {
            composer.AddVerticalScrollbar(value => materialList.ScrollTo((int)Math.Round(value / GuiElement.scaled(MaterialRowHeight))),
                ElementBounds.Fixed(width - 28, MaterialsY(), 14, MaterialViewportHeight()), "material-scroll");
        }
        Composers[ComposerKey] = composer.Compose(false);
        composer.GetStatbar("progress-bar").ShowValueOnHover = false;
        composer.GetStatbar("progress-bar").SetLineInterval(100);
        if (composer.GetElement("material-scroll") is GuiElementScrollbar scrollbar)
        {
            materialList.Scrollbar = scrollbar;
        }
        materialList.Refresh();
    }

    private int CalculateWidth()
    {
        var progressLabel = BuildwrightLang.Get("ui.hud.progress", current.Progress.ToString("P0"),
            current.MatchedCount, current.ExpectedCount);
        var progressWidth = ProgressBarStart + Math.Max(ProgressBarMinimumWidth,
            EstimateTextWidth(progressLabel) + 24) + 14;
        progressWidth += CopyButtonGap + CopyButtonWidth;
        var diffWidth = EstimateTextWidth(DiffText()) + 28;
        var materialWidth = tracker.Materials.Count == 0
            ? 0
            : tracker.Materials.Max(row =>
            {
                var stack = ResolveMaterialStack(row.DisplayCode.Length > 0 ? row.DisplayCode : row.Code);
                var name = BuildwrightLang.MaterialName(stack, row.Code);
                var id = stack?.Id ?? 0;
                var text = BuildwrightLang.Get("ui.hud.material-missing", name, id, row.Missing);
                return EstimateTextWidth(text) + 96;
            });
        var dependencyWidth = missingMods.Count == 0 ? 0 : missingMods.Max(id =>
            EstimateTextWidth(BuildwrightLang.Get("ui.hud.missing-mod", id)) + 62);
        var required = Math.Max(dependencyWidth, Math.Max(progressWidth, Math.Max(diffWidth, materialWidth)));
        var screenWidth = Math.Max(320, (int)Math.Round(capi.Render.FrameWidth / Math.Max(1d, GuiElement.scaled(1))) - 16);
        return Math.Clamp(required, 260, screenWidth);
    }

    private static int EstimateTextWidth(string value)
    {
        var width = 0;
        foreach (var character in value) width += character <= 0x7f ? 8 : 14;
        return width;
    }

    private int CalculateHeight()
    {
        return MaterialsY() + MaterialViewportHeight() + BottomPadding;
    }

    private int DiffLineCount()
    {
        return Math.Max(1, DiffText().Count(character => character == '\n') + 1);
    }

    private int MaterialsY() => MaterialsTop + DiffLineCount() * TextLineHeight + 4;

    private int MaterialViewportHeight()
    {
        var availableHeight = Math.Max(MaterialRowHeight,
            ScreenLogicalHeight() - ChatTopOffset - HudMaterialOffset - ScreenTopMargin - MaterialsY() - BottomPadding);
        var materialRows = Math.Max(1, tracker.Materials.Count + missingMods.Count);
        var contentHeight = materialRows * MaterialRowHeight;
        var maximumHeight = Math.Min(MaxMaterialViewportHeight, MaxMaterialRows * MaterialRowHeight);
        int viewportHeight = Math.Min(maximumHeight, Math.Min(contentHeight, availableHeight));
        return Math.Max(MaterialRowHeight, viewportHeight / MaterialRowHeight * MaterialRowHeight);
    }

    private int ScreenLogicalHeight()
    {
        var frameHeight = capi.Render.FrameHeight;
        return frameHeight > 0
            ? (int)Math.Round(frameHeight / Math.Max(1d, GuiElement.scaled(1)))
            : 720;
    }

    public void Refresh()
    {
        RefreshLegend();
        current = tracker.Current;
        if (width != CalculateWidth()
            || height != CalculateHeight() || guiScale != GuiElement.scaled(1))
        {
            Compose();
        }
        ClampScrollOffset();
        var composer = Composers[ComposerKey];
        if (composer == null) return;

        composer.GetDynamicText("diff-text")?.SetNewText(DiffText(current));
        composer.GetDynamicText("progress-text")?.SetNewText(BuildwrightLang.Get("ui.hud.progress",
            current.Progress.ToString("P0"), current.MatchedCount, current.ExpectedCount));
        if (renderedProgress != current.Progress)
        {
            renderedProgress = current.Progress;
            composer.GetStatbar("progress-bar").SetValues((float)(current.Progress * 100), 0, 100);
        }
        if (capi.ElapsedMilliseconds - lastMaterialRefreshMs >= 250)
        {
            lastMaterialRefreshMs = capi.ElapsedMilliseconds;
            (composer.GetElement("materials") as BuildwrightMaterialList)?.Refresh();
        }
    }

    internal static MarkKind[] LegendRows(MatchingMode mode, GhostDisplayMode display, bool hasCarvings, int mask = 0)
    {
        var kinds = new List<MarkKind>();
        foreach (var kind in Enum.GetValues<MarkKind>())
        {
            if (kind >= MarkKind.Remove)
            {
                if (hasCarvings) kinds.Add(kind);
                continue;
            }
            if (display == GhostDisplayMode.Missing && kind != MarkKind.Missing ||
                display == GhostDisplayMode.Wrong && kind == MarkKind.Missing) continue;
            if (kind is MarkKind.Missing or MarkKind.Wrong or MarkKind.Extra ||
                (mask & (1 << (int)kind)) != 0 ||
                mode == MatchingMode.Strict &&
                (kind == MarkKind.Direction || kind == MarkKind.Data || kind == MarkKind.Carving && hasCarvings))
                kinds.Add(kind);
        }
        return kinds.ToArray();
    }

    private void RefreshLegend()
    {
        // Part of the checklist HUD so toggling it also toggles the entire, non-scrolling legend.
        const string key = "buildwright-legend-hud";
        int offset = controls?.IsOpened() == true ? controls.OverlayHeight + 5 : 0;
        double scale = GuiElement.scaled(1);
        var next = (capi.Render.FrameWidth, capi.Render.FrameHeight, scale, offset, tracker.LegendMask, tracker.DisplayMode);
        if (legendState == next) return;
        legendState = next;
        var kinds = LegendRows(matchingMode, tracker.DisplayMode, tracker.HasCarvings, tracker.LegendMask);
        var labels = kinds.Select(kind => BuildwrightLang.Get("ui.legend." +
            (kind == MarkKind.Wrong ? "wrong-" + matchingMode : kind.ToString()).ToLowerInvariant())).ToArray();
        var font = BuildwrightUiStyle.DetailFont();
        int w = 34 + (int)Math.Ceiling(labels.Max(label => font.GetTextExtents(label).XAdvance) / scale);
        const int row = 20;
        int h = 10 + row * kinds.Length;
        LegendBounds = new((int)(capi.Render.FrameWidth / scale) - w, ScreenLogicalHeight() - offset - h, w, h);
        Composers[key]?.Dispose();
        Composers.Remove(key);
        var root = ElementBounds.Fixed(EnumDialogArea.RightBottom, 0, -offset, w, h);
        var composer = capi.Gui.CreateCompo(key, root).AddGameOverlay(ElementBounds.Fill, GuiStyle.DialogLightBgColor);
        for (int i = 0; i < kinds.Length; i++)
        {
            var kind = kinds[i];
            var rgb = DiffMark.Color(kind);
            var symbol = kind switch
            {
                MarkKind.Missing => "+", MarkKind.Extra => "×",
                MarkKind.Add or MarkKind.Remove or MarkKind.Replace => "■", _ => "□"
            };
            int y = 5 + i * row;
            composer.AddStaticText(symbol, BuildwrightUiStyle.BodyFont().WithColor(
                [rgb.R / 255d, rgb.G / 255d, rgb.B / 255d, 1]), EnumTextOrientation.Center,
                ElementBounds.Fixed(3, y - 2, 22, row + 2));
            composer.AddStaticText(labels[i], BuildwrightUiStyle.DetailFont(), ElementBounds.Fixed(26, y, w - 28, row));
        }
        Composers[key] = composer.Compose(false);
    }

    private int MaximumScrollOffset()
    {
        var visibleRows = Math.Max(1, MaterialViewportHeight() / MaterialRowHeight);
        return Math.Max(0, tracker.Materials.Count + missingMods.Count - visibleRows);
    }

    private void ClampScrollOffset() => scrollOffset = Math.Clamp(scrollOffset, 0, MaximumScrollOffset());

    internal bool IsMouseOverMaterials()
    {
        var composer = Composers[ComposerKey];
        if (composer == null) return false;
        composer.Bounds.CalcWorldBounds();
        var x = capi.Input.MouseX;
        var y = capi.Input.MouseY;
        var left = composer.Bounds.renderX + GuiElement.scaled(14);
        var top = composer.Bounds.renderY + GuiElement.scaled(MaterialsY());
        return x >= left && x <= left + GuiElement.scaled(width - 28)
            && y >= top && y <= top + GuiElement.scaled(MaterialViewportHeight());
    }

    // The legend is informational. Only the checklist composer should receive pointer input.
    public override void OnMouseDown(MouseEvent args)
    {
        if (!args.Handled && Composers[ComposerKey]?.Bounds.PointInside(args.X, args.Y) == true)
            base.OnMouseDown(args);
    }

    public override void OnMouseUp(MouseEvent args)
    {
        if (!args.Handled) Composers[ComposerKey]?.OnMouseUp(args);
    }

    public override void OnMouseMove(MouseEvent args)
    {
        if (!args.Handled) Composers[ComposerKey]?.OnMouseMove(args);
    }

    public override void OnMouseWheel(MouseWheelEventArgs args)
    {
        if (IsMouseOverMaterials()) base.OnMouseWheel(args);
    }

    private ItemStack? ResolveIconStack(string code) => tracker.MaterialPreview(code) ?? ResolveMaterialStack(code);

    private ItemStack? ResolveMaterialStack(string code)
    {
        if (materialStacks.TryGetValue(code, out var cached)) return cached;
        ItemStack? stack = null;
        var requested = new AssetLocation(code);
        var block = capi.World.GetBlock(requested);
        if (block == null && !code.Contains(':')) block = FindMaterialBlock(code);
        if (block != null)
        {
            stack = tracker.MaterialStack(block);
            if (block is Vintagestory.GameContent.BlockMicroBlock && stack.Block == block &&
                !stack.Attributes.HasAttribute("cuboids") && tracker.ChiselPreview is { } preview)
                MaterialIcon.ApplyChiselPreview(stack, preview);
        }
        else
        {
            var item = capi.World.GetItem(requested);
            if (item == null && !code.Contains(':')) item = FindMaterialItem(code);
            if (item != null) stack = new ItemStack(item);
        }
        materialStacks[code] = stack;
        return stack;
    }

    private Block? FindMaterialBlock(string code)
    {
        return capi.World.Blocks
            .Where(value => MatchesMaterialCode(value.Code, code))
            .OrderBy(value => string.Equals(value.Code?.Domain, "game", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenByDescending(value => value.Code?.Path.Length ?? 0)
            .FirstOrDefault();
    }

    private Item? FindMaterialItem(string code)
    {
        return capi.World.Items
            .Where(value => MatchesMaterialCode(value.Code, code))
            .OrderBy(value => string.Equals(value.Code?.Domain, "game", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenByDescending(value => value.Code?.Path.Length ?? 0)
            .FirstOrDefault();
    }

    private static bool MatchesMaterialCode(AssetLocation? candidate, string requested)
    {
        if (candidate == null) return false;
        return string.Equals(candidate.Path, requested, StringComparison.OrdinalIgnoreCase)
            || candidate.Path.StartsWith(requested + "-", StringComparison.OrdinalIgnoreCase);
    }

    public override void Dispose()
    {
        base.Dispose();
    }

    private string DiffText(DiffResult current)
    {
        return BuildwrightLang.Get("ui.hud.diff",
            current.MissingCount, current.WrongCount, current.ExtraCount, current.UnknownCount);
    }

    private string DiffText() => DiffText(tracker.Current);

    private string BuildMaterialClipboardText()
    {
        var rows = tracker.Materials;
        if (rows.Count == 0) return BuildwrightLang.Get("ui.hud.no-materials");
        var lines = new List<string> { BuildwrightLang.Get("ui.materials.title") + " " + title };
        foreach (var row in rows)
        {
            var requestedCode = row.DisplayCode.Length > 0 ? row.DisplayCode : row.Code;
            var stack = ResolveMaterialStack(requestedCode);
            var name = BuildwrightLang.MaterialName(stack, row.Code);
            var id = stack?.Id ?? 0;
            var code = stack?.Collectible?.Code?.ToString() ?? requestedCode;
            lines.Add($"{name} ID:{id} Code:{code} required={row.Required} available={row.Available} missing={row.Missing} completed={row.Completed}");
        }
        return string.Join(Environment.NewLine, lines);
    }
}

/// <summary>Item rendering and wheel input paired with native text, tooltips and scrollbar controls.</summary>
internal sealed class BuildwrightMaterialList : GuiElementControl
{
    private readonly Func<IReadOnlyList<MaterialRequirement>> rowsProvider;
    private readonly Func<int> scrollProvider;
    private readonly Action<int> scrollChanged;
    private readonly Func<int> maximumScrollProvider;
    private readonly System.Func<string, ItemStack?> stackResolver;
    private readonly System.Func<string, ItemStack?> iconResolver;
    private readonly Lazy<Dictionary<string, Block>> inventoryBlocks;
    private readonly List<(GuiElementDynamicText Text, GuiElementHoverText Hint)> textRows = [];
    private readonly List<string> renderedText = [];
    private readonly Dictionary<string, MaterialIcon> icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ElementBounds> iconBounds = [];
    private readonly IReadOnlyList<string> missingMods;
    private int scrollbarRows = -1;
    internal GuiElementScrollbar? Scrollbar { get; set; }
    public override bool Focusable => false;
    public override double DrawOrder => 0.5;

    public BuildwrightMaterialList(ICoreClientAPI capi, ElementBounds bounds,
        Func<IReadOnlyList<MaterialRequirement>> rowsProvider, Func<int> scrollProvider,
        Action<int> scrollChanged, Func<int> maximumScrollProvider,
        System.Func<string, ItemStack?> stackResolver, System.Func<string, ItemStack?> iconResolver,
        Lazy<Dictionary<string, Block>> inventoryBlocks,
        IReadOnlyList<string> missingMods) : base(capi, bounds)
    {
        this.rowsProvider = rowsProvider;
        this.scrollProvider = scrollProvider;
        this.scrollChanged = scrollChanged;
        this.maximumScrollProvider = maximumScrollProvider;
        this.stackResolver = stackResolver;
        this.iconResolver = iconResolver;
        this.inventoryBlocks = inventoryBlocks;
        this.missingMods = missingMods;
    }

    internal void AddTextRows(GuiComposer composer)
    {
        int count = Math.Max(1, (int)Bounds.fixedHeight / BuildwrightHud.MaterialRowHeight);
        int x = (int)Bounds.fixedX, y = (int)Bounds.fixedY, width = (int)Bounds.fixedWidth;
        for (int i = 0; i < count; i++)
        {
            string key = "material-row-" + i;
            iconBounds.Add(ElementBounds.Fixed(1, i * BuildwrightHud.MaterialRowHeight + 1, 36, 36).WithParent(Bounds));
            var bounds = ElementBounds.Fixed(x + 44, y + i * BuildwrightHud.MaterialRowHeight + 8,
                width - 44, BuildwrightHud.MaterialRowHeight - 4);
            composer.AddDynamicText("", BuildwrightUiStyle.HudFont(), bounds, key);
            composer.AddHoverText("", BuildwrightUiStyle.HudFont(), 420,
                ElementBounds.Fixed(x, y + i * BuildwrightHud.MaterialRowHeight, width, BuildwrightHud.MaterialRowHeight),
                key + "-hint");
            composer.GetHoverText(key + "-hint").SetAutoWidth(true);
            textRows.Add((composer.GetDynamicText(key), composer.GetHoverText(key + "-hint")));
            renderedText.Add("");
        }
    }

    public void Refresh()
    {
        var rows = rowsProvider();
        int first = Math.Clamp(scrollProvider(), 0, maximumScrollProvider());
        if (Scrollbar != null && scrollbarRows != rows.Count + missingMods.Count)
        {
            scrollbarRows = rows.Count + missingMods.Count;
            Scrollbar.SetHeights((float)GuiElement.scaled(textRows.Count * BuildwrightHud.MaterialRowHeight),
                (float)GuiElement.scaled(Math.Max(1, rows.Count + missingMods.Count) * BuildwrightHud.MaterialRowHeight));
            scrollChanged(first);
        }
        for (int i = 0; i < textRows.Count; i++)
        {
            int index = first + i;
            string text = "";
            if (index < rows.Count)
            {
                var row = rows[index];
                var stack = stackResolver(row.DisplayCode.Length > 0 ? row.DisplayCode : row.Code);
                text = BuildwrightLang.Get("ui.hud.material-missing", BuildwrightLang.MaterialName(stack, row.Code), stack?.Id ?? 0, row.Missing);
            }
            else if (index - rows.Count < missingMods.Count)
                text = BuildwrightLang.Get("ui.hud.missing-mod", missingMods[index - rows.Count]);
            else if (i == 0 && rows.Count == 0) text = BuildwrightLang.Get("ui.hud.no-materials");
            if (renderedText[i] == text) continue;
            renderedText[i] = text;
            textRows[i].Text.SetNewText(FitText(text, GuiElement.scaled(textRows[i].Text.Bounds.fixedWidth)));
            textRows[i].Hint.SetNewText(System.Security.SecurityElement.Escape(text) ?? "");
        }
        if (Scrollbar != null)
            Scrollbar.CurrentYPosition = (float)GuiElement.scaled(first * BuildwrightHud.MaterialRowHeight);
    }

    internal void ScrollTo(int offset)
    {
        scrollChanged(Math.Clamp(offset, 0, maximumScrollProvider()));
        Refresh();
    }

    public override void RenderInteractiveElements(float deltaTime)
    {
        Bounds.CalcWorldBounds();
        var rows = rowsProvider();
        int first = Math.Clamp(scrollProvider(), 0, maximumScrollProvider());
        int last = Math.Min(rows.Count, first + textRows.Count);
        for (int index = first; index < last; index++)
        {
            var row = rows[index];
            string code = row.DisplayCode.Length > 0 ? row.DisplayCode : row.Code;
            if (!icons.TryGetValue(code, out var icon))
                icons[code] = icon = new MaterialIcon(api, iconResolver(code), inventoryBlocks);
            icon.Render(iconBounds[index - first], deltaTime);
        }
    }

    public override void Dispose()
    {
        foreach (var icon in icons.Values) icon.Dispose();
        icons.Clear();
        base.Dispose();
    }

    public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs args)
    {
        if (args.IsHandled || !Bounds.PointInside(api.Input.MouseX, api.Input.MouseY) || maximumScrollProvider() <= 0) return;
        int amount = args.delta != 0 ? args.delta : Math.Sign(args.deltaPrecise);
        if (amount == 0) return;
        ScrollTo(scrollProvider() - Math.Sign(amount));
        args.SetHandled(true);
    }

    internal static string FitText(string text, double maxWidth, CairoFont? font = null)
    {
        font ??= BuildwrightUiStyle.HudFont();
        if (font.GetTextExtents(text).XAdvance <= maxWidth) return text;
        int length = text.Length;
        while (length > 0 && font.GetTextExtents(text[..length] + "…").XAdvance > maxWidth) length--;
        if (length > 0 && char.IsHighSurrogate(text[length - 1])) length--;
        return text[..length] + "…";
    }
}
