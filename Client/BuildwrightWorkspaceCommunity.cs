using Buildwright.Core;
using Vintagestory.API.Client;

namespace Buildwright.Client;

internal sealed partial class BuildwrightWorkspaceDialog
{
    private readonly RowScroll communityScroll = new();
    private CancellationTokenSource? communityRequest;
    private Task<CommunityCatalog>? catalogRequest;
    private Task<BlueprintDocument>? modelRequest;
    private CommunityCatalog? catalog;
    private CommunityItem? communitySelection;
    private BlueprintDocument? communityModel;
    private string communityQuery = "", submittedQuery = "";
    private string? communityError;

    private void CancelCommunityRequest()
    {
        communityRequest?.Cancel();
        communityRequest?.Dispose();
        communityRequest = null;
        catalogRequest = null;
        modelRequest = null;
    }

    private void CloseCommunity()
    {
        CancelCommunityRequest();
        communityScroll.Bar = null;
        communitySelection = null;
        communityModel = null;
        catalog = null;
        communityError = null;
    }

    private void FindCommunity(int page, string queryText)
    {
        CloseCommunity();
        RefreshPreviews();
        communityScroll.Offset = 0;
        submittedQuery = queryText.Trim();
        var token = (communityRequest = new()).Token;
        catalogRequest = Task.Run(() => CommunityCatalog.Search(submittedQuery, page, token), token);
        dirty = true;
    }

    private void PreviewCommunity(CommunityItem item)
    {
        if (communitySelection == item && communityError == null) return;
        CancelCommunityRequest();
        RefreshPreviews();
        communitySelection = item;
        communityModel = null;
        communityError = null;
        var token = (communityRequest = new()).Token;
        modelRequest = Task.Run(() => CommunityCatalog.Download(item, token), token);
        dirty = true;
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
                catalog = request.Result;
                if (catalog.Items.FirstOrDefault() is { } first) PreviewCommunity(first);
            }
            else
            {
                communityError = L("ui.community.offline");
                capi.Logger.Warning("[buildwright] Catalog unavailable: {0}", request.Exception?.GetBaseException().Message);
            }
        }
        if (modelRequest is { IsCompleted: true } model)
        {
            modelRequest = null;
            dirty = true;
            if (model.IsCompletedSuccessfully) communityModel = model.Result;
            else
            {
                communityError = L("ui.community.failed");
                capi.Logger.Warning("[buildwright] Community preview unavailable: {0}", model.Exception?.GetBaseException().Message);
            }
        }
    }

    private void SaveCommunity()
    {
        if (communitySelection == null || communityModel == null) return;
        try
        {
            var path = owner.SaveCommunityBlueprint(communityModel, communitySelection.Name);
            Navigate("");
            SelectFile(path);
            revealPath = path;
            RefreshPreviews();
            ShowPage(BuildwrightWorkspacePage.Library);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            capi.ShowBuildwrightError(L("ui.community.save-failed"));
        }
    }

    internal static (int Width, int Height, int ListWidth, int Rows) CommunityLayout(int width, int height)
    {
        int w = Math.Clamp(width - 28, 460, 840);
        int h = Math.Clamp(height - 180, 310, 556);
        return (w, h, Math.Clamp(w * 2 / 5, 160, 312), (h - 102) / Step);
    }

    private void ComposeCommunity()
    {
        if (catalog == null && catalogRequest == null && communityError == null)
            FindCommunity(1, communityQuery);
        var (sw, sh, scale) = Viewport;
        int screenWidth = (int)(sw / scale), screenHeight = (int)(sh / scale);
        var (w, h, list, count) = CommunityLayout(screenWidth, screenHeight);
        var c = Panel("community", EnumDialogArea.None, Math.Max(0, (screenWidth - w) / 2),
            Math.Max(68, (screenHeight - h) / 2 - 18), w, h);
        int right = list + 30, detail = w - right - 24;
        int field = Math.Min(230, w / 3);
        var title = BuildwrightUiStyle.SectionFont();
        c.AddStaticText(Fit(W("dock.community"), title, w - field - 150), title, Box(0, 13, w - field - 150));
        Input(c, 10, w - field - 136, field, L("ui.community.search"), communityQuery, v => communityQuery = v);
        Icon(c, w - 118, 10, "magnifying-glass", W("dock.community") + " · " + L("ui.library.search"),
            () => FindCommunity(1, communityQuery));
        Icon(c, w - 81, 10, "cycle", L("ui.community.refresh"), () => FindCommunity(catalog?.Page ?? 1, submittedQuery));
        Icon(c, w - 44, 10, "wireframe-globe", CommunityCatalog.Site, () => capi.Gui.OpenLink(CommunityCatalog.Site));
        if (catalog == null || catalog.Items.Count == 0)
        {
            Caption(c, communityError ?? L(catalog == null ? "ui.community.loading" : "ui.community.empty"), 0, h / 2 - 12, w - 24);
            Button(c, h - 44, (w - 224) / 2, 200, L("ui.community.site"), () => capi.Gui.OpenLink(CommunityCatalog.Site));
        }
        else
        {
            AddRowScroll(c, communityScroll, catalog.Items.Count, count, list + 16, 54, Step);
            for (int i = 0; i < count && i + communityScroll.Offset < catalog.Items.Count; i++)
            {
                var item = catalog.Items[communityScroll.Offset + i];
                Button(c, 54 + i * Step, 0, list, item.Name, () => PreviewCommunity(item),
                    item.Name + " · " + item.Author, item == communitySelection);
            }
            if (catalog.Page > 1)
                Icon(c, 12, h - 44, "previous-button", L("ui.library.previous"), () => FindCommunity(catalog.Page - 1, submittedQuery));
            Caption(c, $"{catalog.Page} / {catalog.Pages}  ·  {catalog.Total}", 34, h - 38, list - 68);
            if (catalog.Page < catalog.Pages)
                Icon(c, list - 20, h - 44, "next-button", L("ui.library.next"), () => FindCommunity(catalog.Page + 1, submittedQuery));
            if (communitySelection is { } selected)
            {
                int infoRows = (selected.Description.Length > 0 ? 1 : 0) + (selected.Mods.Length > 0 ? 1 : 0);
                int previewHeight = h - 163 - infoRows * 23;
                var box = ElementBounds.Fixed(right + 12, 54, detail, previewHeight);
                if (communityModel is { } model && model.Schematic["Indices"]?.Count() <= 100_000)
                    AddPreview(c, box, $"community:{selected.Id}", () => model, null, "");
                else
                {
                    c.AddInset(box);
                    Caption(c, communityError ?? L(communityModel == null ? "ui.community.loading" : "ui.library.large-selection"),
                        right, 44 + previewHeight / 2, detail);
                }
                int y = 58 + previewHeight;
                Label(c, y, selected.Name + "   ·   " + selected.Author, right, detail);
                Label(c, y + 25, L("ui.community.stats", selected.Dimensions, selected.Blocks, selected.GameVersion, selected.Favorites),
                    right, detail);
                if (selected.Description.Length > 0) { y += 23; Label(c, y + 25, selected.Description, right, detail); }
                if (selected.Mods.Length > 0) Label(c, y + 48, selected.Mods, right, detail);
                int half = (detail - 8) / 2;
                Button(c, h - 44, right, half, L("ui.community.details"), () => capi.Gui.OpenLink(selected.Link), selected.Link);
                if (communityModel != null)
                    Button(c, h - 44, right + half + 8, half, L("ui.community.save"), SaveCommunity);
                else if (communityError != null)
                    Button(c, h - 44, right + half + 8, half, L("ui.community.retry"), () => PreviewCommunity(selected));
            }
        }
        SingleComposer = c.Compose(false);
    }
}
