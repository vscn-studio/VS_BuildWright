using Vintagestory.API.Client;

namespace Buildwright.Client;

internal sealed partial class BuildwrightWorkspaceDialog
{
    private readonly RowScroll communityScroll = new();
    private CancellationTokenSource? communityRequest;
    private Task<CommunityCatalog>? catalogRequest;
    private readonly Dictionary<long, CommunityCard> communityCards = new();
    private sealed class CommunityCard(CommunityItem item) : IDisposable
    {
        private readonly CancellationTokenSource stop = new();
        internal readonly Thumbnail Thumbnail = new();
        internal Task<CommunityPreview>? Request;
        internal void Start()
        {
            var token = stop.Token;
            Request = Task.Run(() => CommunityCatalog.Preview(item, token), token);
        }
        public void Dispose()
        {
            stop.Cancel();
            stop.Dispose();
            Thumbnail.Dispose();
        }
    }
    private readonly Dictionary<int, CommunityCatalog> catalogBatches = new();
    private int? catalogTotal;
    private int requestedBatch;
    private readonly HashSet<int> failedBatches = [];
    private CommunityItem? communitySelection;
    private string communityQuery = "", submittedQuery = "";
    private string? communityError;

    private void CancelCommunityRequest()
    {
        communityRequest?.Cancel();
        communityRequest?.Dispose();
        communityRequest = null;
        catalogRequest = null;
        foreach (var card in communityCards.Values) card.Dispose();
        communityCards.Clear();
    }

    private void CloseCommunity()
    {
        CancelCommunityRequest();
        communityScroll.Bar = null;
        communitySelection = null;
        catalogBatches.Clear();
        failedBatches.Clear();
        catalogTotal = null;
        communityError = null;
    }

    private void FindCommunity(string queryText)
    {
        if (!communityAllowed || Confirming) return;
        CloseCommunity();
        communityScroll.Offset = 0;
        submittedQuery = queryText.Trim();
        communityRequest = new();
        RequestBatch(1);
        dirty = true;
    }

    private void RequestBatch(int batch)
    {
        if (catalogRequest != null || failedBatches.Contains(batch)) return;
        var token = communityRequest!.Token;
        var searchText = submittedQuery;
        requestedBatch = batch;
        catalogRequest = Task.Run(() => CommunityCatalog.Search(searchText, batch, token), token);
    }

    // Absolute slot indices keep the scrollbar and selection stable even when a row crosses two HTTP responses.
    internal static (int Batch, int Slot) CatalogSlot(int row, int columns, int index)
    {
        int absolute = row * columns + index;
        return (absolute / CommunityCatalog.BatchSize + 1, absolute % CommunityCatalog.BatchSize);
    }

    // Only consume completed tasks during the GUI update. Requests from a closed tab are detached.
    private void PollCommunity()
    {
        if (catalogRequest is { IsCompleted: true } request)
        {
            catalogRequest = null;
            dirty = true;
            if (request.IsCompletedSuccessfully)
            {
                var result = request.Result;
                catalogTotal = result.Total;
                catalogBatches[result.Page] = result;
            }
            else
            {
                failedBatches.Add(requestedBatch);
                communityError = L("ui.community.offline");
                capi.Logger.Warning("[buildwright] Catalog unavailable: {0}", request.Exception?.GetBaseException().Message);
            }
        }
    }

    private const int CommunityPanelGap = 10;

    internal static (int X, int Y, int Width, int Height, int Columns, int Rows, int DetailWidth) CommunityLayout(
        int width, int height, bool showDetails)
    {
        int detail = Math.Clamp(width / 3, 208, 320);
        // Keep grid dimensions stable so opening details never reflows the scrolled cards.
        int w = Math.Clamp(width - detail - CommunityPanelGap - 28, 260, 960);
        int groupWidth = w + (showDetails ? CommunityPanelGap + detail : 0);
        int h = Math.Clamp(height - MenuClearance - BottomClearance, 206, 580);
        return (Math.Max(0, (width - groupWidth) / 2), Math.Max(MenuClearance, Math.Min((height - h) / 2, height - BottomClearance - h)),
            w, h, Math.Clamp((w - 34) / 155, 1, 6), Math.Clamp((h - (w < 510 ? 99 : 62)) / 142, 1, 3), detail);
    }

    private void ComposeCommunity()
    {
        if (communityRequest == null) FindCommunity(communityQuery);
        var (sw, sh, scale) = Viewport;
        var (x, y, w, h, columns, count, detail) = CommunityLayout((int)(sw / scale), (int)(sh / scale),
            communitySelection != null && catalogTotal > 0);
        var c = Panel("community", EnumDialogArea.None, x, y, w, h);
        int field = Math.Min(230, w - 140);
        int top = w < 510 ? 91 : 54;
        var title = BuildwrightUiStyle.SectionFont();
        c.AddStaticText(Fit(W("dock.community"), title, w - 32), title, Box(0, 13, w - 32));
        Input(c, top - 44, w - field - 136, field, L("ui.community.search"), communityQuery, v => communityQuery = v);
        Icon(c, w - 118, top - 44, "magnifying-glass", L("ui.library.search"), () => FindCommunity(communityQuery));
        Icon(c, w - 81, top - 44, "cycle", L("ui.community.refresh"), () => FindCommunity(submittedQuery));
        Icon(c, w - 44, top - 44, "wireframe-globe", CommunityCatalog.Site, () => capi.Gui.OpenLink(CommunityCatalog.Site));
        if (catalogTotal is null or 0)
        {
            Caption(c, communityError ?? L(catalogTotal == null ? "ui.community.loading" : "ui.community.empty"), 0, h / 2 - 12, w - 24);
            Button(c, h - 44, (w - 224) / 2, 200, L("ui.community.site"), () => capi.Gui.OpenLink(CommunityCatalog.Site));
        }
        else
        {
            int stride = (h - top - 8) / count;
            int cardWidth = (w - 34) / columns - 8;
            int total = catalogTotal.Value;
            AddRowScroll(c, communityScroll, (total + columns - 1) / columns, count, w - 24, top, stride);
            var visible = new HashSet<long>();
            int length = Math.Min(count * columns, total - communityScroll.Offset * columns);
            for (int i = 0; i < length; i++)
            {
                int left = i % columns * (cardWidth + 8), row = top + i / columns * stride;
                var (batch, slot) = CatalogSlot(communityScroll.Offset, columns, i);
                if (!catalogBatches.TryGetValue(batch, out var data))
                {
                    RequestBatch(batch);
                    Caption(c, failedBatches.Contains(batch) ? L("ui.community.offline") : "…",
                        left, row + stride / 2 - 20, cardWidth);
                    continue;
                }
                if (slot >= data.Items.Count) continue;
                var item = data.Items[slot];
                visible.Add(item.Id);
                var box = ElementBounds.Fixed(left + 12, row, cardWidth, stride - 32);
                void Select() { communitySelection = item; dirty = true; }
                CommunityModel(c, item, box, Select);
                Caption(c, item.Name, left, row + stride - 29, cardWidth, item == communitySelection);
                c.AddInteractiveElement(new PreviewControl(capi, ElementBounds.Fixed(left + 12, row + stride - 30,
                    cardWidth, 26), Select, () => { }));
            }
            foreach (var id in communityCards.Keys.Where(id => !visible.Contains(id) && communitySelection?.Id != id).ToArray())
            {
                communityCards[id].Dispose();
                communityCards.Remove(id);
            }
            if (communitySelection is { } selected) CommunityInfo(selected, x + w + CommunityPanelGap, y, detail, h);
        }
        SingleComposer = c.Compose(false);
    }

    private void CommunityInfo(CommunityItem item, int x, int y, int width, int height)
    {
        var c = Panel("community-info", EnumDialogArea.None, x, y, width, height);
        int w = width - 24;
        int infoRows = (item.Description.Length > 0 ? 1 : 0) + (item.Mods.Length > 0 ? 1 : 0);
        int modelHeight = height - 184 - infoRows * 25;
        Label(c, 9, item.Name, 0, w);
        // On short screens the selected card already provides the model beside the details.
        if (modelHeight >= 64) CommunityModel(c, item, ElementBounds.Fixed(12, 44, w, modelHeight), null);
        int row = modelHeight >= 64 ? 48 + modelHeight : 40;
        int spacing = height < 222 ? 21 : 25;
        Label(c, row, L("ui.community.author", item.Author), 0, w);
        Label(c, row += spacing, L("ui.community.size", item.Dimensions, item.Blocks), 0, w);
        Label(c, row += spacing, L("ui.community.version", item.GameVersion, item.Favorites), 0, w);
        if (item.Description.Length > 0) Label(c, row += spacing, item.Description, 0, w);
        if (item.Mods.Length > 0) Label(c, row + spacing, item.Mods, 0, w);
        int actionWidth = w - 48;
        int buttonWidth = Math.Max(64, (actionWidth - 8) / 2);
        Button(c, height - 44, 0, buttonWidth, L("ui.community.download"), () => OpenCommunityDownload(item));
        Button(c, height - 44, buttonWidth + 8, actionWidth - buttonWidth - 8,
            L("ui.community.details"), () => capi.Gui.OpenLink(item.Link), item.Link);
        Icon(c, width - 44, height - 44, "cancel", W("close"), () => communitySelection = null);
        Composers["community-info"] = c.Compose(false);
    }

    private void CommunityModel(GuiComposer c, CommunityItem item, ElementBounds box, Action? select)
    {
        if (!communityCards.TryGetValue(item.Id, out var card))
        {
            communityCards[item.Id] = card = new CommunityCard(item);
            card.Start();
        }
        c.AddInset(box.FlatCopy(), 3, .66f);
        double size = Math.Min(box.fixedWidth, box.fixedHeight);
        var square = ElementBounds.Fixed(box.fixedX + (box.fixedWidth - size) / 2,
            box.fixedY + (box.fixedHeight - size) / 2, size, size);
        if (select != null)
            c.AddInteractiveElement(new PreviewControl(capi, box, select, () => { }));
        string key = $"model-{item.Id}";
        c.AddInteractiveElement(new PreviewControl(capi, square, select, () =>
        {
            var thumb = card.Thumbnail;
            if (card.Request is { } task)
            {
                if (!task.IsCompleted || !allowPreviewLoad) return;
                allowPreviewLoad = false;
                card.Request = null;
                if (!task.IsCompletedSuccessfully)
                {
                    capi.Logger.Warning("[buildwright] Preview {0} failed: {1}", item.Id, task.Exception?.GetBaseException().Message);
                    thumb.Message = L("ui.library.no-preview");
                }
                else thumb.Load(capi, renderer => renderer.LoadCommunity(task.Result));
            }
            thumb.Render(capi, square, item == communitySelection ? 300 : 0);
            c.GetDynamicText(key).SetNewText(thumb.Message ?? "");
        }));
        c.AddDynamicText("…", BuildwrightUiStyle.DetailFont().WithOrientation(EnumTextOrientation.Center),
            ElementBounds.Fixed(box.fixedX + 3, box.fixedY + box.fixedHeight / 2 - 12, box.fixedWidth - 6, 26), key);
    }
}
