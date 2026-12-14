using System.IO.Compression;
using System.Text;
using Buildwright.Core;
using Newtonsoft.Json.Linq;

namespace Buildwright.Client;

internal sealed record CommunityItem(long Id, string Name, string Author, string Description, string GameVersion,
    string Dimensions, int Blocks, int Favorites, string Mods)
{
    internal string Link => $"{CommunityCatalog.Site}/{Id}";
}

internal sealed record CommunityCatalog(int Page, int Pages, int Total, List<CommunityItem> Items)
{
    internal const string Site = "https://vintagestory.top/schematics";
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.All
    }) { Timeout = TimeSpan.FromSeconds(20) };

    internal static async Task<CommunityCatalog> Search(string query, int page, CancellationToken token)
    {
        var url = $"{Site}/catalog.json?page={Math.Max(1, page)}&q={Uri.EscapeDataString(Short(query, 200))}";
        var bytes = await Fetch(url, 10 << 20, token).ConfigureAwait(false);
        return Parse(Encoding.UTF8.GetString(bytes));
    }

    private static string Short(string? text, int limit)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        int length = Math.Min(text.Length, limit);
        if (char.IsHighSurrogate(text[length - 1])) length--;
        return new string(text.Take(length).Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
    }

    internal static CommunityCatalog Parse(string json)
    {
        var data = JObject.Parse(json);
        if (data["items"] is not JArray items) throw new InvalidDataException("Invalid schematics catalog");
        var results = new List<CommunityItem>();
        foreach (var row in items.OfType<JObject>().Take(18))
        {
            if (row.Value<long>("id") is not > 0 || row["manifest"] is not JObject m ||
                m["dimensions"] is not JObject d) continue;
            var name = Short(m.Value<string>("name"), 160);
            if (name.Length == 0) continue;
            var author = Short(m.Value<string>("author"), 100);
            var mods = (m["requiredMods"] as JArray ?? []).OfType<JObject>().Take(32)
                .Select(mod => Short(mod.Value<string>("id"), 64) + "@" + Short(mod.Value<string>("version"), 32));
            results.Add(new(row.Value<long>("id"), name, author.Length == 0 ? Short(row.Value<string>("uploader"), 100) : author,
                Short(m.Value<string>("description"), 600), Short(m.Value<string>("gameVersion"), 32),
                $"{d.Value<int>("x")}×{d.Value<int>("y")}×{d.Value<int>("z")}", m.Value<int>("blockCount"),
                row.Value<int>("favorite_count"), string.Join(", ", mods)));
        }
        int pages = Math.Max(1, data.Value<int>("pages"));
        return new(Math.Clamp(data.Value<int>("page"), 1, pages), pages, data.Value<int>("total"), results);
    }

    internal static async Task<BlueprintDocument> Download(CommunityItem item, CancellationToken token)
    {
        var data = await Fetch(item.Link + "/download", 16 << 20, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return Decode(data);
    }

    internal static BlueprintDocument Decode(byte[] data)
    {
        using var archive = new ZipArchive(new MemoryStream(data, false), ZipArchiveMode.Read);
        if (archive.Entries.Count > 32 || archive.Entries.Sum(e => e.Length) > 32 << 20 ||
            archive.GetEntry("manifest.json") == null) throw new InvalidDataException("Invalid or oversized blueprint");
        var doc = BlueprintCodec.ReadArchive(archive);
        var s = doc.Schematic;
        if (s["Indices"] is not JArray indices || s["BlockIds"] is not JArray ids || ids.Count != indices.Count ||
            s["BlockCodes"] is not JObject || new[] { "SizeX", "SizeY", "SizeZ" }.Any(k => s.Value<int>(k) is < 1 or > 1024))
            throw new InvalidDataException("Invalid schematic");
        return doc;
    }

    private static async Task<byte[]> Fetch(string url, int limit, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Response too large");
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var bytes = new MemoryStream();
        var chunk = new byte[65536];
        int count;
        while ((count = await stream.ReadAsync(chunk, timeout.Token).ConfigureAwait(false)) > 0)
        {
            if (bytes.Length + count > limit) throw new InvalidDataException("Response too large");
            bytes.Write(chunk, 0, count);
        }
        return bytes.ToArray();
    }
}
