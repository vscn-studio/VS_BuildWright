using System.Net;
using System.Reflection;
using System.Text;
using Buildwright.Client;
using Buildwright.Core;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using static SpecialBlockMeshSmoke;

internal static class CommunityUploadSmoke
{
    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidDataException(message);
    }

    internal static async Task Run(string directory, List<BlueprintPreviewMesh.AtlasFile> atlases)
    {
        var source = new BlueprintDocument
        {
            Metadata = new() { Name = "木屋 东", Author = "Ada", Description = "Oak house", GameVersion = "1.22.7" },
            Schematic = new JObject { ["SizeX"] = 3, ["SizeY"] = 4, ["SizeZ"] = 5, ["Indices"] = new JArray(0) }
        };
        var files = BlueprintPreviewExport.WriteManifest(Proxy<ICoreClientAPI>((_, _) => null), directory, source, atlases);
        Check(files.SequenceEqual(["木屋 东.vsbp", "preview.json", "preview.mesh", "atlas-0.png", "atlas-1.png"]),
            "The website must receive the full generated package");
        var manifest = JObject.Parse(File.ReadAllText(Path.Combine(directory, files[1])));
        Check((string?)manifest["blueprintFile"] == files[0] && (string?)manifest["name"] == source.Metadata.Name &&
            (string?)manifest["description"] == "Oak house" && (string?)manifest["author"] == "Ada" &&
            (int?)manifest["dimensions"]?["y"] == 4 && source.Metadata.Dimensions.Y == 0 &&
            new BlueprintCodec().Read(Path.Combine(directory, files[0])).Metadata.Name == source.Metadata.Name,
            "Export must keep the original document unchanged and match the reviewed details");
        File.WriteAllText(Path.Combine(directory, "unrelated.txt"), "not part of the export");
        var handler = new Forum(directory, files);
        using var session = new CommunitySession(handler);
        var folder = new DirectoryInfo(directory);
        Task<string> Upload() => session.Publish(folder, files, default);
        Task<string> Login() => session.Login(" Ada ", "form + & test", "012345", default);
        await ExpectError(Upload(), "expired");
        handler.Reject = true;
        await ExpectError(Login(), "login-error");
        Check(session.Username == null && handler.Posts == 0, "Failed sign-in cannot publish");
        handler.Reject = false;
        handler.Sso = true;
        await ExpectError(Login(), "browser-login");
        Check(session.Username == null && handler.Posts == 0, "SSO sign-in must use the browser path");
        handler.Sso = false;
        Check(await Login() == "Ada" && handler.Posts == 0, "Signing in never publishes");
        handler.Expired = true;
        await ExpectError(Upload(), "expired");
        Check(handler.Posts == 0, "Check the session before uploading any files");
        handler.Expired = false;
        Check(await Upload() == "https://vintagestory.top/schematics/42" && handler.Posts == 1, "Use only the created ID");
        handler.Status = HttpStatusCode.TooManyRequests;
        await ExpectError(Upload(), "limit");
        handler.Status = HttpStatusCode.RequestEntityTooLarge;
        await ExpectError(Upload(), "large");
        handler.Status = HttpStatusCode.UnprocessableEntity;
        await ExpectError(Upload(), "invalid");
        handler.Status = HttpStatusCode.Redirect;
        await ExpectError(Upload(), "unknown");
        Check(handler.Posts == 5, "Do not retry publication automatically");
        var downloaded = await CommunityCatalog.Download(new CommunityItem(42, "木屋 东", "Ada", "", "", "", 0, 0, "", "", []),
            default, handler);
        Check(downloaded.SequenceEqual(File.ReadAllBytes(Path.Combine(directory, files[0]))),
            "Download must fetch the original blueprint package from the fixed community endpoint");
        await session.Logout();
        await ExpectError(Upload(), "expired");
        Check(session.Username == null && handler.LoggedOut, "Logout invalidates both sessions");
        await CheckDialog(directory, files, source);
        Console.WriteLine("Community login, upload, errors and logout passed with a simulated Discourse server.");
    }

    private static async Task CheckDialog(string directory, string[] files, BlueprintDocument source)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var links = new List<string>();
        var gui = Proxy<IGuiAPI>((method, args) =>
        {
            if (method.Name == "OpenLink") links.Add((string)args[0]!);
            return null;
        });
        var api = Proxy<ICoreClientAPI>((method, _) => method.Name == "get_Gui" ? gui : null);
        using var dialog = new BuildwrightWorkspaceDialog(api, new BuildwrightModSystem(), "");
        void Set(string key, object? value) => dialog.GetType().GetField(key, flags)!.SetValue(dialog, value);
        object? Get(string key) => dialog.GetType().GetField(key, flags)!.GetValue(dialog);
        void Invoke(string name, params object[] args) => dialog.GetType().GetMethod(name, flags)!.Invoke(dialog, args);
        Set("opened", true);
        dialog.ShowPage(BuildwrightWorkspacePage.Library);
        dialog.ShowPage(BuildwrightWorkspacePage.Community);
        var enter = new KeyEvent { KeyCode = (int)GlKeys.Enter };
        dialog.OnKeyDown(enter);
        Check(enter.Handled && dialog.Confirming && dialog.CaptureAllInputs() &&
            dialog.Page == BuildwrightWorkspacePage.Library && Get("communityRequest") == null,
            "Opening the community must wait for explicit consent before loading any cards");
        Check(dialog.OnEscapePressed() && !dialog.Confirming && dialog.Page == BuildwrightWorkspacePage.Library,
            "Escape keeps the local page open");
        Set("selectedPath", "local.vsbp");
        Invoke("OpenCommunityUpload");
        Check(Get("communityNotice") != null && Get("shareDocument") == null, "Ask before preparing an upload");
        Invoke("FinishCommunityNotice", false);
        Invoke("OpenCommunityAccount");
        Check(Get("communityNotice") != null && Get("communityPopup") == null, "Cancellation grants no access");
        Invoke("FinishCommunityNotice", true);
        Check(Get("communityPopup")?.ToString() == "Login", "Consent must resume the requested action");
        dialog.OnEscapePressed();
        dialog.ShowPage(BuildwrightWorkspacePage.Community);
        Check(!dialog.Confirming && dialog.Page == BuildwrightWorkspacePage.Community, "Reuse access within the workbench");
        dialog.OnGuiClosed();
        Check(links.Count == 0 && dialog.Page == BuildwrightWorkspacePage.Library && !dialog.Confirming,
            "Closing the workbench prevents automatic requests on reopen");
        dialog.ShowPage(BuildwrightWorkspacePage.Community);
        Check(dialog.Confirming && Get("communityRequest") == null, "Reopening requires fresh consent");
        Invoke("FinishCommunityNotice", true);
        Check(dialog.Page == BuildwrightWorkspacePage.Community, "Consent opens the requested catalog");
        Set("opened", false);
        var handler = new Forum(directory, files);
        var session = new CommunitySession(handler);
        Invoke("OpenCommunityAccount");
        Check(dialog.Confirming && dialog.CaptureAllInputs(), "Login must capture keyboard input");
        Invoke("FinishCommunityNotice", true);
        Set("communitySession", session);
        var signIn = session.Login("Ada", "form + & test", "012345", default);
        Set("communityAction", signIn);
        await signIn;
        Invoke("PollCommunityAction");
        Check(!dialog.Confirming && session.Username == "Ada", "Closing the login form must keep the session");
        dialog.OnGuiClosed();
        Check(session.Username == "Ada", "The login lasts across workbench openings");
        Invoke("OpenCommunityAccount");
        Check(Get("communityNotice") != null, "The session does not store network consent");
        Invoke("FinishCommunityNotice", true);
        Invoke("SignOut");
        await (Task)dialog.GetType().GetField("communityAction", flags)!.GetValue(dialog)!;
        Invoke("PollCommunityAction");
        Check(handler.LoggedOut && session.Username == null && !dialog.Confirming, "Account menu signs out");

        Invoke("OpenCommunityAccount");
        session = new CommunitySession(new Forum(directory, files));
        Set("shareDocument", source);
        Set("communitySession", session);
        signIn = session.Login("Ada", "form + & test", "012345", default);
        Set("communityAction", signIn);
        await signIn;
        Invoke("PollCommunityAction");
        Check(dialog.Confirming && dialog.GetType().GetField("communityPopup", flags)!.GetValue(dialog)?.ToString() == "Share",
            "Login from the library must return to the review form");
        Check(dialog.OnEscapePressed() && !dialog.Confirming && session.Username == "Ada",
            "Escape dismisses the review without logging out");
        dialog.Dispose();
        Check(session.Username == null, "Leaving the world must clear the in-memory session");
    }

    private static async Task ExpectError(Task task, string key)
    {
        try { await task; }
        catch (CommunityError e) when (e.Key == "ui.community." + key) { return; }
        throw new InvalidDataException("Expected community error " + key);
    }

    private sealed class Forum(string directory, string[] files) : HttpMessageHandler
    {
        internal bool Reject, Sso, Expired, LoggedOut;
        internal int Posts;
        internal HttpStatusCode Status = HttpStatusCode.Created;
        private int csrf;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
                new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            var uri = request.RequestUri!;
            Check(uri.GetLeftPart(UriPartial.Authority) == "https://vintagestory.top" && uri.Query.Length == 0,
                "Use the community origin only");
            if (request.Headers.TryGetValues("X-Requested-With", out var requested))
                Check(requested.Single() == "XMLHttpRequest", "Use the community request header");
            if (request.Method != HttpMethod.Get)
                Check(request.Headers.GetValues("X-CSRF-Token").Single() == "test" + csrf, "Use the current CSRF token");
            switch ((request.Method.Method, uri.AbsolutePath))
            {
                case ("GET", "/session/csrf.json"):
                    return Json("{\"csrf\":\"test" + ++csrf + "\"}");
                case ("GET", "/session/current.json"):
                    return Expired ? Json("{}", HttpStatusCode.NotFound) : Json("""{"current_user":{"username":"Ada"}}""");
                case ("POST", "/session.json"):
                    if (Sso) return Json("""{"error":"SSO takes over local login"}""", HttpStatusCode.Forbidden);
                    var fields = await request.Content!.ReadAsStringAsync(token);
                    Check(fields.Contains("login=Ada&") && fields.Contains("password=form+%2B+%26+test") &&
                        fields.Contains("second_factor_token=012345"), "Form encoding or authenticator code missing");
                    return Json(Reject ? """{"error":"Login failed"}""" : """{"user":{"username":"Ada"}}""");
                case ("POST", "/schematics/publish.json"):
                    Posts++;
                    var form = (MultipartFormDataContent)request.Content!;
                    var serialized = Encoding.UTF8.GetString(await form.ReadAsByteArrayAsync(token));
                    Check(form.Count() == files.Length && !serialized.Contains("unrelated.txt"), "Do not upload unrelated files");
                    for (int i = 0; i < files.Length; i++)
                    {
                        Check(serialized.Contains($"name=\"files[]\"; filename=\"{files[i]}\"") &&
                            (await form.ElementAt(i).ReadAsByteArrayAsync(token)).SequenceEqual(File.ReadAllBytes(Path.Combine(directory, files[i]))),
                            "Unexpected multipart name or data for " + files[i]);
                    }
                    return Json("""{"id":42}""", Status);
                case ("GET", "/schematics/42/download.json"):
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(File.ReadAllBytes(Path.Combine(directory, files[0])))
                    };
                case ("DELETE", "/session/Ada.json"):
                    LoggedOut = true;
                    return Json("{}");
                default: throw new InvalidOperationException("Unexpected community request");
            }
        }
    }
}
