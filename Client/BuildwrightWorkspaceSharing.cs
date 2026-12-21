using Buildwright.Core;
using Vintagestory.API.Client;

namespace Buildwright.Client;

internal sealed partial class BuildwrightWorkspaceDialog
{
    private enum Popup { Login, Account, Share, Published, Download, Downloaded }
    private Popup? communityPopup;
    private CommunitySession? communitySession;
    private string? CommunityUser => communitySession?.Username;
    private CancellationTokenSource? communityActionStop;
    private Task<string>? communityAction;
    private string loginName = "", publishedUrl = "";
    private string? shareError;
    private bool browserLogin;
    private BlueprintDocument? shareDocument;
    private int missingPreviewBlocks;
    private CommunityItem? downloadItem;
    private Task<byte[]>? communityDownload;
    private string downloadName = "", downloadedPath = "";

    private void OpenCommunityAccount() => RequestCommunityAccess(() =>
    {
        communityPopup = CommunityUser == null ? Popup.Login : Popup.Account;
        dirty = true;
    });

    private void OpenCommunityUpload()
    {
        if (selectedPath == null)
        {
            capi.ShowBuildwrightError(L("ui.library.select-file"));
            return;
        }
        RequestCommunityAccess(PrepareCommunityUpload);
    }

    private void OpenCommunityDownload(CommunityItem item)
    {
        if (communityPopup != null || communityDownload != null) return;
        downloadItem = item;
        downloadName = item.Name;
        communityPopup = Popup.Download;
        dirty = true;
    }

    private void PrepareCommunityUpload()
    {
        if (selectedPath == null) return;
        try
        {
            // Hold the exact file reviewed by the player. Edits apply only to this copy.
            shareDocument = owner.ReadLibraryPreview(selectedPath);
            communityPopup = CommunityUser == null ? Popup.Login : Popup.Share;
            dirty = true;
        }
        catch (Exception ex)
        {
            capi.Logger.Warning("[buildwright] Cannot read blueprint for sharing: {0}", ex.GetType().Name);
            capi.ShowBuildwrightError(L("ui.library.select-file"));
        }
    }

    private void CloseCommunityPopup()
    {
        if (communityPopup == null) return;
        if (communityAction != null && communityPopup == Popup.Share && IsOpened())
            capi.ShowBuildwrightError(L("ui.community.unknown"));
        communityActionStop?.Cancel();
        communityActionStop?.Dispose();
        communityActionStop = null;
        communityAction = null;
        communityDownload = null;
        if (communityPopup == Popup.Login)
        {
            communitySession?.Dispose();
            communitySession = null;
        }
        communityPopup = null;
        loginName = publishedUrl = "";
        shareDocument = null;
        shareError = null;
        browserLogin = false;
        missingPreviewBlocks = 0;
        downloadItem = null;
        downloadName = downloadedPath = "";
        dirty = true;
    }

    private void SignIn()
    {
        if (communityAction != null || communityPopup != Popup.Login) return;
        string password = SingleComposer.GetTextInput("password").GetText();
        string code = SingleComposer.GetTextInput("code").GetText();
        if (string.IsNullOrWhiteSpace(loginName) || password.Length == 0)
        {
            shareError = L("ui.community.required");
            dirty = true;
            return;
        }
        communitySession = new();
        communityActionStop = new();
        communityAction = communitySession.Login(loginName, password, code, communityActionStop.Token);
        dirty = true;
    }

    private void SignOut()
    {
        if (communitySession == null || communityAction != null) return;
        communityAction = EndSession(communitySession);
        communitySession = null;
        dirty = true;

        static async Task<string> EndSession(CommunitySession session)
        {
            using (session) await session.Logout().ConfigureAwait(false);
            return "";
        }
    }

    private void StartCommunityDownload()
    {
        if (communityDownload != null || communityPopup != Popup.Download || downloadItem == null) return;
        try { downloadName = BlueprintRepository.SanitizeName(downloadName); }
        catch
        {
            shareError = L("ui.community.download-name-required");
            dirty = true;
            return;
        }
        communityActionStop = new();
        communityDownload = CommunityCatalog.Download(downloadItem, communityActionStop.Token);
        shareError = null;
        dirty = true;
    }

    private void PublishBlueprint()
    {
        if (communityAction != null || communityPopup != Popup.Share || shareDocument == null ||
            communitySession is not { Username: not null } session) return;
        var meta = shareDocument.Metadata;
        meta.Name = meta.Name?.Trim() ?? "";
        meta.Author ??= "";
        meta.Description ??= "";
        if (meta.Name.Length == 0)
        {
            shareError = L("ui.community.name-required");
            return;
        }
        DirectoryInfo? staging = null;
        try
        {
            staging = Directory.CreateTempSubdirectory("buildwright-share-");
            var package = BlueprintPreviewExport.WritePackage(capi, staging.FullName, shareDocument);
            missingPreviewBlocks = package.MissingMeshes;
            communityActionStop = new();
            communityAction = SendPackage(session, staging, package.Files, communityActionStop.Token);
        }
        catch (Exception ex)
        {
            capi.Logger.Warning("[buildwright] Cannot build community preview: {0}", ex.GetType().Name);
            if (staging != null) RemovePackage(staging);
            shareError = L("ui.community.export-error");
        }
        dirty = true;
    }

    private static async Task<string> SendPackage(CommunitySession session, DirectoryInfo directory, string[] files,
        CancellationToken token)
    {
        try { return await session.Publish(directory, files, token).ConfigureAwait(false); }
        finally { RemovePackage(directory); }
    }

    private static void RemovePackage(DirectoryInfo directory)
    {
        try { directory.Delete(recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void PollCommunityAction()
    {
        if (communityPopup == Popup.Download && communityDownload is { IsCompleted: true } download)
        {
            communityDownload = null;
            communityActionStop?.Dispose();
            communityActionStop = null;
            if (!download.IsCompletedSuccessfully)
            {
                capi.Logger.Warning("[buildwright] Community download failed: {0}",
                    download.Exception?.GetBaseException().Message);
                shareError = L("ui.community.download-failed");
                dirty = true;
                return;
            }
            try
            {
                downloadedPath = owner.WorkspaceImportCommunityBlueprint(download.Result, downloadName);
                communityPopup = Popup.Downloaded;
                shareError = null;
            }
            catch (IOException)
            {
                shareError = L("ui.community.download-exists");
            }
            catch (Exception exception)
            {
                capi.Logger.Warning("[buildwright] Cannot save community download: {0}", exception.GetType().Name);
                shareError = L("ui.community.download-failed");
            }
            dirty = true;
            return;
        }
        if (communityAction is not { IsCompleted: true } action) return;
        communityAction = null;
        communityActionStop?.Dispose();
        communityActionStop = null;
        dirty = true;
        if (communityPopup == Popup.Account)
        {
            if (!action.IsCompletedSuccessfully) capi.ShowBuildwrightError(L("ui.community.logout-error"));
            CloseCommunityPopup();
            return;
        }
        if (!action.IsCompletedSuccessfully)
        {
            var error = action.Exception?.GetBaseException() as CommunityError;
            capi.Logger.Warning("[buildwright] Community request failed: {0}", error?.Key ?? "unknown");
            browserLogin = error?.Key == "ui.community.browser-login";
            if (communityPopup == Popup.Login || error?.Key == "ui.community.expired")
            {
                communitySession?.Dispose();
                communitySession = null;
                communityPopup = Popup.Login;
            }
            shareError = L(error?.Key ?? (communityPopup == Popup.Login ? "ui.community.connection" : "ui.community.unknown"));
            return;
        }
        shareError = null;
        if (communityPopup == Popup.Login)
        {
            loginName = "";
            communityPopup = shareDocument == null ? Popup.Account : Popup.Share;
            if (shareDocument == null) CloseCommunityPopup();
            return;
        }
        publishedUrl = action.Result;
        shareDocument = null;
        communityPopup = Popup.Published;
    }

    private void ComposeCommunityPopup()
    {
        bool busy = communityAction != null || communityDownload != null;
        var popup = communityPopup!.Value;
        int w = Math.Clamp((int)(viewport.Width / viewport.Scale) - 48, 320, 460);
        int h = busy ? 158 : popup switch { Popup.Login => 316, Popup.Share => 366, Popup.Download => 286, _ => 210 };
        if (shareError != null && !busy) h += browserLogin ? 88 : 50;
        var c = Panel("community-action", EnumDialogArea.CenterMiddle, 0, 0, w + 24, h);
        string Text(string key) => L("ui.community." + key);
        string title = Text(popup switch
        {
            Popup.Login => "account", Popup.Account => "account-title", Popup.Share => "upload",
            Popup.Download => "download-title", Popup.Downloaded => "downloaded-title", _ => "published"
        });
        c.AddStaticText(title, BuildwrightUiStyle.SectionFont(), Box(0, 12, w));
        int bottom = h - 46;
        if (popup != Popup.Downloaded)
            Button(c, bottom, 0, 106, popup is Popup.Login or Popup.Share ? W("cancel") : W("close"), CloseCommunityPopup);
        void Primary(string key, Action action) => Button(c, bottom, w - 164, 164, Text(key), action);
        void Field(string key, int y, string value, Action<string> change, bool secret = false)
        {
            Label(c, y, Text(key), 0, 112);
            c.AddTextInput(Box(116, y, w - 116), change, key: key);
            if (secret) c.GetTextInput(key).HideCharacters();
            restoreInputs.Add(() =>
            {
                if (!string.IsNullOrEmpty(value)) SetTextInputValue(c.GetTextInput(key), value);
            });
        }
        if (busy)
        {
            Label(c, 53, Text(popup switch
            {
                Popup.Share => "uploading", Popup.Login => "signing-in", Popup.Download => "downloading", _ => "signing-out"
            }), 0, w);
        }
        else if (popup == Popup.Login)
        {
            Label(c, 44, Text("login-hint"), 0, w);
            Field("username", 82, loginName, v => loginName = v);
            Field("password", 122, "", _ => { }, true);
            Field("code", 162, "", _ => { }, true);
            Primary("login", SignIn);
            restoreInputs.Add(() => FocusElement(SingleComposer.GetTextInput(loginName.Length == 0 ? "username" : "password").TabIndex));
            if (browserLogin)
                Button(c, bottom - 42, 0, w, Text("browser-login-button"),
                    () => capi.Gui.OpenLink(new Uri(new Uri(CommunityCatalog.Site), "/login").AbsoluteUri));
        }
        else if (popup == Popup.Account)
        {
            Label(c, 52, L("ui.community.account-identity", CommunityUser!, L("ui.community.site-domain")), 0, w);
            Button(c, 100, 0, w, Text("pick"), () =>
            {
                CloseCommunityPopup();
                ShowPage(BuildwrightWorkspacePage.Library);
            });
            Primary("logout", SignOut);
        }
        else if (popup == Popup.Share)
        {
            var meta = shareDocument!.Metadata;
            Label(c, 44, L("ui.community.account-identity", CommunityUser!, L("ui.community.site-domain")), 0, w);
            Label(c, 76, selectedPath!, 0, w);
            Field("name", 114, meta.Name ?? "", v => meta.Name = v);
            Field("creator", 154, meta.Author ?? "", v => meta.Author = v);
            Field("description", 194, meta.Description ?? "", v => meta.Description = v);
            Primary("publish", PublishBlueprint);
        }
        else if (popup == Popup.Download)
        {
            Label(c, 44, downloadItem!.Name, 0, w);
            Label(c, 76, L("ui.community.author", downloadItem.Author), 0, w);
            Field("name", 114, downloadName, v => downloadName = v);
            Primary("download", StartCommunityDownload);
        }
        else if (popup == Popup.Downloaded)
        {
            Label(c, 46, L("ui.community.downloaded", downloadedPath), 0, w);
            Button(c, bottom, w - 164, 164, W("close"), CloseCommunityPopup);
        }
        if (!busy && popup is Popup.Login or Popup.Share or Popup.Download)
        {
            string key = popup switch { Popup.Login => "privacy", Popup.Share => "public", _ => "download-info" };
            int infoY = popup switch { Popup.Login => 202, Popup.Share => 240, _ => 160 };
            c.AddStaticText(Text(key), BuildwrightUiStyle.DetailFont(), ElementBounds.Fixed(12, infoY, w, 62));
            if (shareError != null)
                c.AddStaticText(shareError, BuildwrightUiStyle.DetailFont().WithColor(GuiStyle.ErrorTextColor),
                    ElementBounds.Fixed(12, bottom - 50, w, 46));
        }
        SingleComposer = c.Compose(false);
    }

}
