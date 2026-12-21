using Buildwright.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Buildwright.Client;

internal sealed partial class BuildwrightWorkspaceDialog
{
    internal sealed class RowScroll
    {
        public int Offset;
        public int Maximum;
        public GuiElementScrollbar? Bar;

        public int Clamp(int total, int visible)
        {
            Maximum = Math.Max(0, total - visible);
            return Offset = Math.Clamp(Offset, 0, Maximum);
        }
    }

    private readonly RowScroll galleryScroll = new(), fileScroll = new();

    private void ScrollTo(RowScroll scroll, int offset)
    {
        int next = Math.Clamp(offset, 0, scroll.Maximum);
        if (scroll.Offset == next) return;
        scroll.Offset = next;
        dirty = true;
    }

    private void AddRowScroll(GuiComposer c, RowScroll scroll, int total, int visible, int x, int y, int step)
    {
        scroll.Clamp(total, visible);
        bool dragging = scroll.Bar?.mouseDownOnScrollbarHandle == true;
        int dragStart = scroll.Bar?.mouseDownStartY ?? 0;
        scroll.Bar = null;
        if (scroll.Maximum == 0) return;
        float unit = (float)GuiElement.scaled(step);
        bool ready = false;
        c.AddVerticalScrollbar(value =>
        {
            if (ready) ScrollTo(scroll, (int)Math.Round(value / unit));
        }, ElementBounds.Fixed(x, y, 14, visible * step - 4), "row-scroll");
        restoreInputs.Add(() =>
        {
            var bar = scroll.Bar = c.GetScrollbar("row-scroll");
            bar.SetHeights(visible * unit, total * unit);
            bar.CurrentYPosition = scroll.Offset * unit;
            // Rebuilding a row while dragging must not release the native handle.
            if (dragging)
            {
                bar.mouseDownOnScrollbarHandle = true;
                bar.mouseDownStartY = dragStart;
            }
            ready = true;
        });
    }

    private RowScroll? HoveredList()
    {
        if (playerControl || Confirming || !IsOpened()) return null;
        int x = capi.Input.MouseX, y = capi.Input.MouseY;
        if (Page == BuildwrightWorkspacePage.Community && SingleComposer?.Bounds.PointInside(x, y) == true)
            return communityScroll;
        if (Page is not (BuildwrightWorkspacePage.Library or BuildwrightWorkspacePage.Blueprints)) return null;
        if (Composers["library"]?.Bounds.PointInside(x, y) == true) return galleryScroll;
        return SingleComposer?.Bounds.PointInside(x, y) == true ? fileScroll : null;
    }

    internal bool IsMouseOverFilePanels() => HoveredList() != null;

    public override void OnMouseWheel(MouseWheelEventArgs args)
    {
        if (args.IsHandled) return;
        if (HoveredList() is { } scroll)
        {
            int amount = args.delta != 0 ? args.delta : Math.Sign(args.deltaPrecise);
            ScrollTo(scroll, scroll.Offset - Math.Sign(amount));
            args.SetHandled(true);
        }
        else if (Page is not (BuildwrightWorkspacePage.Library or BuildwrightWorkspacePage.Blueprints or BuildwrightWorkspacePage.Community))
            base.OnMouseWheel(args);
    }

    private string selectionName = "";
    private string? selectedPath, revealPath;
    private List<BlueprintLibraryEntry>? libraryEntries;
    private (int X, int Y, int Z, int Dimension)? selectionOrigin;
    private bool allowPreviewLoad;
    private readonly Dictionary<string, Thumbnail> previews = new();

    private void ChangeFileName(string value)
    {
        if (value != blueprintName) selectedPath = null;
        blueprintName = value;
    }

    private void SelectFile(string path)
    {
        selectedPath = path;
        targetName = "";
        fileScroll.Offset = 0;
        blueprintName = Path.GetFileNameWithoutExtension(path);
        sectionIndex = 0;
    }

    private void SaveSelection(string destination)
    {
        if (owner.WorkspaceSaveBlueprint(selectionName, destination) is not { } path) return;
        Navigate(destination);
        SelectFile(path);
        revealPath = path;
        selectionName = "";
        RefreshPreviews();
    }

    private void Navigate(string path)
    {
        if (directory != path)
        {
            selectedPath = null;
            blueprintName = targetName = "";
            fileScroll.Offset = 0;
        }
        directory = path;
        query = search = "";
        galleryScroll.Offset = 0;
        libraryEntries = null;
    }

    private void RefreshPreviews()
    {
        foreach (var preview in previews.Values) preview.Dispose();
        previews.Clear();
        libraryEntries = null;
    }

    private void ClearLibrary()
    {
        Composers["library"]?.Dispose();
        Composers.Remove("library");
        galleryScroll.Bar = null;
        RefreshPreviews();
    }

    public override void Dispose()
    {
        ResetCommunityAccess();
        CloseCommunityPopup();
        communitySession?.Dispose();
        communitySession = null;
        CloseCommunity();
        RefreshPreviews();
        base.Dispose();
    }

    internal readonly record struct GalleryLayout(int X, int Y, int Width, int Height, int CardWidth,
        int CardHeight, int Columns, int Rows, int GridTop)
    {
        public int GridX => CardWidth + 16;
        public int GridWidth => Columns * (CardWidth + 8) - 8;
        public int RowHeight => CardHeight + 32;
    }

    internal static GalleryLayout LibraryLayout(int screenWidth, int screenHeight, int sideX)
    {
        int height = Math.Clamp(screenHeight - MenuClearance - BottomClearance, 206, 584);
        int y = Math.Max(MenuClearance, Math.Min((screenHeight - height) / 2, screenHeight - BottomClearance - height));
        int available = Math.Clamp(sideX - 20, 290, 1000);
        int columns = Math.Clamp((available - 44) / 154 - 1, 1, 5);
        int cardWidth = (available - 44) / (columns + 1) - 8;
        int width = 44 + (columns + 1) * (cardWidth + 8);
        int x = Math.Clamp((screenWidth - width) / 2, 10, Math.Max(10, sideX - width - 10));
        int top = columns == 1 ? 86 : 48;
        int rows = Math.Clamp((height - top - 8) / 145, 1, 3);
        int cardHeight = Math.Min(height - (height < 256 ? 134 : 184), (height - top - 8) / rows - 32);
        return new(x, y, width, height, cardWidth, cardHeight, columns, rows, top);
    }

    private void ComposeLibrary(int sideX)
    {
        Composers["library"]?.Dispose();
        var (screenWidth, screenHeight, scale) = Viewport;
        var layout = LibraryLayout((int)(screenWidth / scale), (int)(screenHeight / scale), sideX);
        var c = Panel("library", EnumDialogArea.None, layout.X, layout.Y, layout.Width, layout.Height);
        foreach (var preview in previews.Values) preview.Visible = false;
        ComposeSelection(c, layout);
        ComposePath(c, layout);
        if (libraryEntries == null)
        {
            try { libraryEntries = owner.GetBlueprintLibraryEntries(directory, search, 0); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                capi.Logger.Warning("[buildwright] Library folder unavailable: {0}", ex);
                capi.ShowBuildwrightError(L("ui.library.refresh-failed"));
                libraryEntries = [];
            }
        }
        int columns = layout.Columns;
        if (revealPath != null)
        {
            galleryScroll.Offset = libraryEntries.FindIndex(entry => entry.RelativePath == revealPath) / columns;
            revealPath = null;
        }
        int totalRows = (libraryEntries.Count + columns - 1) / columns;
        AddRowScroll(c, galleryScroll, totalRows, layout.Rows, layout.Width - 24, layout.GridTop, layout.RowHeight);
        int first = galleryScroll.Offset * columns;
        if (libraryEntries.Count == 0)
            Label(c, layout.GridTop + layout.CardHeight / 2 - 16, L("ui.library.empty"), layout.GridX, layout.GridWidth);
        for (int i = 0; i < columns * layout.Rows && first + i < libraryEntries.Count; i++)
        {
            int x = layout.GridX + i % columns * (layout.CardWidth + 8);
            int y = layout.GridTop + i / columns * layout.RowHeight;
            AddLibraryCard(c, libraryEntries[first + i], x, y, layout.CardWidth, layout.CardHeight);
        }
        foreach (var key in previews.Keys.Where(k => !previews[k].Visible).ToArray())
        {
            previews[key].Dispose();
            previews.Remove(key);
        }
        Composers["library"] = c.Compose(false);
    }

    private void ComposeSelection(GuiComposer c, GalleryLayout layout)
    {
        selectionOrigin = owner.SelectionOrigin;
        int width = layout.CardWidth, height = layout.CardHeight;
        var font = BuildwrightUiStyle.SectionFont();
        c.AddStaticText(Fit(L("ui.library.current-selection"), font, width), font, Box(0, 14, width));
        var box = ElementBounds.Fixed(12, 48, width, height);
        if (state.HasSelection && state.SelectionCells <= 1_048_576)
        {
            string key = $"selection:{selectionOrigin}:{state.Dimensions}";
            AddPreview(c, box, key, owner.CaptureSelection, null, W("selection-state", state.Dimensions, state.SelectionCells));
        }
        else
        {
            c.AddInset(box);
            Caption(c, state.HasSelection ? L("ui.library.large-selection") : W("selection-empty"), 0,
                48 + height / 2 - 10, width);
        }
        bool compact = layout.Height < 256;
        int inputY = (compact ? 52 : 56) + height;
        Input(c, inputY, 0, compact ? width - 38 : width, W("blueprint-name"), selectionName, value => selectionName = value);
        if (compact) Icon(c, width - 20, inputY, "save", W("save"), () => SaveSelection(directory));
        else Button(c, 94 + height, 0, width, W("save"), () => SaveSelection(directory));
        int y = layout.Height - 44;
        Input(c, y, 0, width - 38, L("ui.library.new-folder"), folder, value => folder = value);
        Icon(c, width - 20, y, "full-folder", L("ui.library.new-folder"), () =>
        {
            var result = owner.LibraryCreateFolder(directory, folder);
            if (!result.Success) capi.ShowBuildwrightError(result.Message);
            if (result.Success) { folder = ""; Navigate(directory); }
        });
    }

    private void ComposePath(GuiComposer c, GalleryLayout layout)
    {
        int gx = layout.GridX, right = layout.Width - 12;
        bool compact = layout.Columns == 1;
        int field = compact ? right - gx - 50 : Math.Min(180, layout.GridWidth / 3);
        int searchY = layout.GridTop - 39;
        Input(c, searchY, right - field - 50, field, L("ui.library.search"), query, value => query = value);
        Icon(c, right - 32, searchY, "magnifying-glass", L("ui.library.search"), () =>
        {
            search = query;
            galleryScroll.Offset = 0;
            libraryEntries = null;
        });
        int refreshX = compact ? right - 32 : right - field - 76;
        Icon(c, refreshX, 9, "cycle", L("ui.library.refresh"), RefreshPreviews);
        if (directory.Length > 0)
        {
            Icon(c, gx + 12, 9, "arrow-up", L("ui.library.up"),
                () => Navigate(directory[..Math.Max(0, directory.LastIndexOf('/'))]));
            gx += 38;
        }
        var font = BuildwrightUiStyle.SectionFont();
        int space = refreshX - gx - 18;
        string title = W("dock.library");
        string path = directory.Length == 0 ? title : title + "  /  " + directory.Replace("/", "  /  ");
        string label = Fit(path, font, space);
        if (label != path && directory.Length > 0)
            label = Fit("… / " + directory[(directory.LastIndexOf('/') + 1)..], font, space);
        c.AddStaticText(label, font, Box(gx, 14, space));
        if (label != path) Hint(c, Box(gx, 9, space), path);
    }

    private static void Caption(GuiComposer c, string name, int x, int y, int width, bool selected = false)
    {
        var font = BuildwrightUiStyle.BodyFont();
        if (selected) font.WithColor(GuiStyle.SuccessTextColor);
        var box = ElementBounds.Fixed(x + 12, y, width, 24);
        string caption = Fit(name, font, width);
        c.AddStaticText(caption, font, EnumTextOrientation.Center, box);
        if (caption != name) Hint(c, box, name);
    }

    private void AddLibraryCard(GuiComposer c, BlueprintLibraryEntry entry, int x, int y, int width, int height)
    {
        string path = entry.RelativePath;
        void Open()
        {
            if (entry.IsDirectory) Navigate(path);
            else
            {
                SelectFile(path);
                owner.LoadBlueprintFromLibraryPath(path);
            }
            dirty = true;
        }
        var box = ElementBounds.Fixed(x + 12, y, width, height);
        if (entry.IsDirectory)
        {
            c.AddInset(box);
            int size = Math.Min(56, height - 6);
            Icon(c, x + 12 + (width - size) / 2, y + (height - size) / 2, "open-folder", "", Open, false, size);
            c.AddInteractiveElement(new PreviewControl(capi, box.FlatCopy(), Open, () => { }));
        }
        else if (entry.Summary is { } summary)
        {
            string tip = path + "\n" + L("ui.library.entry-details", summary.Dimensions, summary.BlockCount, summary.MaterialCount, summary.Author);
            AddPreview(c, box, $"file:{path}:{entry.ModifiedUtc.Ticks}", () => owner.ReadLibraryPreview(path), Open, tip);
        }
        else
        {
            c.AddInset(box);
            Caption(c, L("ui.library.unreadable"), x, y + height / 2 - 10, width);
        }
        Caption(c, entry.Name, x, y + height + 3, width, selectedPath == path);
    }

    private void AddPreview(GuiComposer c, ElementBounds box, string key, Func<BlueprintDocument> load, Action? click, string tip)
    {
        if (!previews.TryGetValue(key, out var item)) previews[key] = item = new Thumbnail();
        item.Visible = true;
        c.AddInset(box.FlatCopy(), 3, .66f);
        string id = $"status-{box.fixedX}-{box.fixedY}";
        var statusBox = ElementBounds.Fixed(box.fixedX + 4, box.fixedY + box.fixedHeight / 2 - 12, box.fixedWidth - 8, 28);
        c.AddInteractiveElement(new PreviewControl(capi, box, click, () =>
        {
            if (item.Renderer == null && item.Message == null && !allowPreviewLoad) return;
            if (item.Renderer == null && item.Message == null) allowPreviewLoad = false;
            if (item.Renderer == null && item.Message == null) item.Load(capi, renderer => renderer.Load(capi, load()));
            item.Render(capi, box);
            c.GetDynamicText(id).SetNewText(item.Message ?? "");
        }), "preview-" + id);
        c.AddDynamicText("…", BuildwrightUiStyle.DetailFont().WithOrientation(EnumTextOrientation.Center), statusBox, id);
        Hint(c, box, tip);
    }

    private sealed class PreviewControl(ICoreClientAPI api, ElementBounds bounds, Action? click, Action draw)
        : GuiElementControl(api, bounds)
    {
        public override bool Focusable => false;
        public override void RenderInteractiveElements(float deltaTime)
        {
            Bounds.CalcWorldBounds();
            draw();
        }
        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            if (args.Button == EnumMouseButton.Left) click?.Invoke();
            args.Handled = true;
        }
    }

    private sealed class Thumbnail : IDisposable
    {
        internal bool Visible;
        internal BlueprintPreviewRenderer? Renderer;
        internal string? Message;
        private long lastDraw;
        public void Load(ICoreClientAPI api, Action<BlueprintPreviewRenderer> load)
        {
            try
            {
                Renderer = new BlueprintPreviewRenderer();
                load(Renderer);
                if (Renderer.Empty) Message = L("ui.library.empty-model");
            }
            catch (Exception ex)
            {
                api.Logger.Warning("[buildwright] Preview failed: {0}", ex);
                Message = L("ui.library.no-preview");
                Dispose();
            }
        }

        public void Render(ICoreClientAPI api, ElementBounds box, int minSize = 0)
        {
            if (Renderer == null || Message != null) return;
            try
            {
                long now = api.ElapsedMilliseconds;
                if (Renderer.Texture == 0 || now - lastDraw >= 40)
                {
                    lastDraw = now;
                    int minimum = Math.Clamp((int)GuiElement.scaled(minSize) * 2, 1, 1024);
                    Renderer.Render(Math.Clamp((int)box.OuterWidth * 2, minimum, 1024),
                        Math.Clamp((int)box.OuterHeight * 2, minimum, 1024), .72f + (now % 20000) * MathF.Tau / 20000);
                }
                api.Render.Render2DTexture(Renderer.Texture, box);
            }
            catch (Exception ex)
            {
                api.Logger.Warning("[buildwright] Library preview failed: {0}", ex);
                Message = L("ui.library.no-preview");
                Dispose();
            }
        }
        public void Dispose() => Renderer?.Dispose();
    }
}
