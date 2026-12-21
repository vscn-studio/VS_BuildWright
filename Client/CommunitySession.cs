using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;

namespace Buildwright.Client;

internal sealed class CommunityError(string key, string? detail = null) : Exception(key)
{
    internal string Key { get; } = "ui.community." + key;
    internal string? Detail { get; } = detail;
}

// Each sign-in gets a fresh, memory-only cookie jar. Public catalog requests use a separate client.
internal sealed class CommunitySession : IDisposable
{
    private readonly HttpClient client;
    internal string? Username { get; private set; }

    internal CommunitySession(HttpMessageHandler? handler = null)
    {
        client = new HttpClient(handler ?? new HttpClientHandler
        {
            AllowAutoRedirect = false, CookieContainer = new CookieContainer(),
            AutomaticDecompression = DecompressionMethods.All
        })
        {
            BaseAddress = new Uri(CommunityCatalog.Site),
            Timeout = TimeSpan.FromMinutes(2),
            MaxResponseContentBufferSize = 2 << 20
        };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        client.DefaultRequestHeaders.Add("Accept", "application/json");
        client.DefaultRequestHeaders.Add("Origin", client.BaseAddress.GetLeftPart(UriPartial.Authority));
        client.DefaultRequestHeaders.Referrer = client.BaseAddress;
    }

    private async Task<JObject> Get(string path, CancellationToken token)
    {
        using var response = await client.GetAsync(path, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new CommunityError("limit");
        if (!response.IsSuccessStatusCode)
        {
            string detail = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Forbidden &&
                (detail.Contains("local login", StringComparison.OrdinalIgnoreCase) ||
                 detail.Contains("SSO takes over", StringComparison.OrdinalIgnoreCase)))
                throw new CommunityError("browser-login", detail);
            throw new CommunityError(path == "/session/current.json" &&
                response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? "expired" : "connection", detail);
        }
        return JObject.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
    }

    private async Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken token)
    {
        var csrf = (await Get("/session/csrf.json", token).ConfigureAwait(false)).Value<string>("csrf");
        if (string.IsNullOrWhiteSpace(csrf)) throw new CommunityError("connection");
        request.Headers.Add("X-CSRF-Token", csrf);
        return await client.SendAsync(request, token).ConfigureAwait(false);
    }

    private async Task<string> CurrentUser(CancellationToken token)
    {
        var data = await Get("/session/current.json", token).ConfigureAwait(false);
        string? user = data["current_user"]?.Value<string>("username");
        if (string.IsNullOrWhiteSpace(user) || user.Length > 128 || user.Any(char.IsControl))
            throw new CommunityError("expired");
        return user;
    }

    internal async Task<string> Login(string login, string password, string code, CancellationToken token)
    {
        var fields = new Dictionary<string, string> { ["login"] = login.Trim(), ["password"] = password };
        if (!string.IsNullOrWhiteSpace(code))
        {
            fields["second_factor_method"] = "1";
            fields["second_factor_token"] = code.Trim();
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, "/session.json")
            { Content = new FormUrlEncodedContent(fields) };
        using var response = await Send(request, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new CommunityError("limit");
        string body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == HttpStatusCode.Forbidden &&
                (body.Contains("local login", StringComparison.OrdinalIgnoreCase) ||
                 body.Contains("SSO takes over", StringComparison.OrdinalIgnoreCase)))
                throw new CommunityError("browser-login", body);
            throw new CommunityError("login-error", body);
        }
        var data = JObject.Parse(body);
        if (data["error"] != null || data["errors"] != null)
            throw new CommunityError("login-error", data["error"]?.ToString() ?? data["errors"]?.ToString());
        if (data["user"] is not JObject && data.Value<bool?>("success") != true)
            throw new CommunityError("login-error", body);
        // A 200 response can also represent an incomplete sign-in challenge.
        var user = await CurrentUser(token).ConfigureAwait(false);
        if (data["user"]?.Value<string>("username") is { } reported && reported != user)
            throw new CommunityError("login-error");
        return Username = user;
    }

    internal async Task Logout()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        if (Username == null) return;
        using var request = new HttpRequestMessage(HttpMethod.Delete, "/session/" + Uri.EscapeDataString(Username) + ".json");
        Username = null;
        using var response = await Send(request, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    // The website reads the editable fields from preview.json when no details override is supplied.
    // Send only the files produced by this export, never a listing of the player's blueprint directory.
    internal async Task<string> Publish(DirectoryInfo folder, string[] files, CancellationToken token)
    {
        if (Username == null || await CurrentUser(token).ConfigureAwait(false) != Username)
            throw new CommunityError("expired");
        using var form = new MultipartFormDataContent { HeaderEncodingSelector = (_, _) => Encoding.UTF8 };
        foreach (var name in files)
        {
            if (name.IndexOfAny(['/', '\\', '"']) >= 0 || name.Any(char.IsControl) || name is "." or "..")
                throw new CommunityError("invalid");
            var file = new FileInfo(Path.Combine(folder.FullName, name));
            if (name == "preview.json" && file.Length > 512 * 1024) throw new CommunityError("large");
            var part = new StreamContent(file.OpenRead());
            // Rack expects UTF-8 filenames as sent by a browser, including Chinese blueprint names.
            part.Headers.TryAddWithoutValidation("Content-Disposition", $"form-data; name=\"files[]\"; filename=\"{name}\"");
            part.Headers.ContentType = new(name.EndsWith(".png", StringComparison.Ordinal) ? "image/png" :
                name == "preview.json" ? "application/json" : "application/octet-stream");
            form.Add(part);
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, CommunityCatalog.Site + "/publish.json") { Content = form };
        using var response = await Send(request, token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Created)
            throw new CommunityError(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "expired",
                HttpStatusCode.RequestEntityTooLarge => "large",
                HttpStatusCode.TooManyRequests => "limit",
                HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => "invalid",
                _ => "unknown"
            });
        var result = JObject.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        if (result.Value<long>("id") is not > 0) throw new CommunityError("unknown");
        return CommunityCatalog.Site + "/" + result.Value<long>("id");
    }

    public void Dispose()
    {
        Username = null;
        client.Dispose();
    }
}
