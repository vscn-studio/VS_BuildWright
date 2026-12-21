using System.Security.Cryptography;
using System.IO.Compression;
using Vintagestory.API.Client;
using SkiaSharp;
using System.Text;

using Newtonsoft.Json.Linq;

namespace Buildwright.Client;

internal sealed record CommunityAtlas(int Id, string File, int Width, int Height);
internal sealed record CommunityPreview(MeshData Mesh, List<byte[]> Pixels, CommunityAtlas[] Atlases);

internal sealed record CommunityItem(long Id, string Name, string Author, string Description, string GameVersion,
    string Dimensions, int Blocks, int Favorites, string Mods, string Digest, CommunityAtlas[] Atlases)
{
    internal string Link => $"{CommunityCatalog.Site}/{Id}";
}

internal sealed record CommunityCatalog(int Page, int Pages, int Total, List<CommunityItem> Items)
{
    // DiscourseVsSchematics::BlueprintsController::PAGE_SIZE.
    internal const int BatchSize = 18;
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
        foreach (var row in items.OfType<JObject>().Take(BatchSize))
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
                row.Value<int>("favorite_count"), string.Join(", ", mods), m.Value<string>("meshSha256") ?? "",
                (m["atlases"] as JArray ?? []).OfType<JObject>().Select(a => new CommunityAtlas(a.Value<int>("textureId"),
                    a.Value<string>("file") ?? "", a.Value<int>("width"), a.Value<int>("height"))).ToArray()));
        }
        int pages = Math.Max(1, data.Value<int>("pages"));
        return new(Math.Clamp(data.Value<int>("page"), 1, pages), pages, data.Value<int>("total"), results);
    }

    private static readonly SemaphoreSlim Slots = new(3);

    internal static async Task<CommunityPreview> Preview(CommunityItem item, CancellationToken token)
    {
        await Slots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            string assets = item.Link + "/assets/";
            if (item.Atlases.Length is < 1 or > 37 ||
                item.Atlases.Any(a => a.Width is < 1 or > 4096 || a.Height is < 1 or > 4096 ||
                    !System.Text.RegularExpressions.Regex.IsMatch(a.File, @"\Aatlas-[0-9]{1,10}\.png\z")) ||
                item.Atlases.Sum(a => (long)a.Width * a.Height) > 4194304)
                throw new InvalidDataException("Invalid or oversized preview atlas");
            var mesh = Decode(await Fetch(assets + "preview.mesh", 12 << 20, token).ConfigureAwait(false), item);
            var pixels = new List<byte[]>();
            foreach (var atlas in item.Atlases)
            {
                var png = await Fetch(assets + atlas.File, 12 << 20, token).ConfigureAwait(false);
                using var codec = SKCodec.Create(new MemoryStream(png, false));
                if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png ||
                    codec.Info.Width != atlas.Width || codec.Info.Height != atlas.Height)
                    throw new InvalidDataException("Invalid preview texture");
                using var bitmap = SKBitmap.Decode(codec, new SKImageInfo(atlas.Width, atlas.Height,
                    SKColorType.Rgba8888, SKAlphaType.Unpremul)) ?? throw new InvalidDataException("Invalid PNG");
                pixels.Add(AtlasPixels(bitmap));
            }
            return new(mesh, pixels, item.Atlases);
        }
        finally { Slots.Release(); }
    }

    internal static async Task<byte[]> Download(CommunityItem item, CancellationToken token, HttpMessageHandler? handler = null)
    {
        // The download endpoint returns the original .vsbp package. Keep the
        // endpoint fixed to the community origin and reject oversized archives
        // before handing them to the blueprint codec.
        using var testClient = handler == null ? null : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        var data = await Fetch(item.Link + "/download.json", 64 << 20, token, testClient).ConfigureAwait(false);
        ValidateBlueprintPackage(data);
        return data;
    }

    private static void ValidateBlueprintPackage(byte[] data)
    {
        try
        {
            using var archive = new ZipArchive(new MemoryStream(data, writable: false), ZipArchiveMode.Read, leaveOpen: false);
            if (archive.Entries.Count is < 1 or > 16 || archive.GetEntry("schematic.json") == null)
                throw new InvalidDataException("Invalid blueprint package");
            long expanded = 0;
            foreach (var entry in archive.Entries)
            {
                if (entry.Length < 0 || entry.Length > 64L * 1024 * 1024 ||
                    (expanded += entry.Length) > 128L * 1024 * 1024)
                    throw new InvalidDataException("Blueprint package is too large");
            }
        }
        catch (InvalidDataException) { throw; }
        catch (Exception exception) when (exception is IOException or NotSupportedException or ArgumentException)
        {
            throw new InvalidDataException("Invalid blueprint package", exception);
        }
    }

    internal static byte[] AtlasPixels(SKBitmap bitmap)
    {
        // BWPM row zero is the bottom of the PNG. Match the website's flipY on upload.
        // Keep UVs unchanged so exact texel boundaries and atlas padding are sampled identically.
        int stride = bitmap.Width * 4;
        var pixels = new byte[stride * bitmap.Height];
        var source = bitmap.GetPixelSpan();
        for (int y = 0; y < bitmap.Height; y++)
            source.Slice((bitmap.Height - 1 - y) * bitmap.RowBytes, stride).CopyTo(pixels.AsSpan(y * stride));
        return pixels;
    }

    internal static MeshData Decode(byte[] data, CommunityItem item)
    {
        if (!Convert.ToHexString(SHA256.HashData(data)).Equals(item.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Preview checksum mismatch");
        using var r = new BinaryReader(new MemoryStream(data, false));
        if (!r.ReadBytes(4).AsSpan().SequenceEqual("BWPM"u8) || r.ReadInt32() != 1)
            throw new InvalidDataException("Invalid preview format");
        int n = r.ReadInt32(), count = r.ReadInt32(), textures = r.ReadInt32(), faces = r.ReadInt32(), stride = r.ReadInt32();
        if (n is < 1 or > 1_000_000 || count < 1 || textures != item.Atlases.Length || stride is not (3 or 6) ||
            count != (long)faces * stride || data.Length != 28L + n * 24L + count * 4L + textures * 4L + faces)
            throw new InvalidDataException("Invalid preview layout");
        var m = new MeshData(false)
        {
            xyz = new float[n * 3], Uv = new float[n * 2], Indices = new int[count],
            VerticesCount = n, IndicesCount = count, TextureIndicesCount = faces, IndicesPerFace = stride
        };
        foreach (var array in new[] { m.xyz, m.Uv })
            for (int i = 0; i < array.Length; i++)
                if (!float.IsFinite(array[i] = r.ReadSingle())) throw new InvalidDataException("Invalid preview coordinate");
        m.Rgba = r.ReadBytes(n * 4);
        for (int i = 0; i < count; i++)
            if ((uint)(m.Indices[i] = r.ReadInt32()) >= n) throw new InvalidDataException("Invalid preview index");
        foreach (var atlas in item.Atlases)
            if (atlas.Id != r.ReadInt32()) throw new InvalidDataException("Invalid atlas order");
        m.TextureIndices = r.ReadBytes(faces);
        if (m.TextureIndices.Any(i => i >= textures)) throw new InvalidDataException("Invalid atlas index");
        return m;
    }

    private static async Task<byte[]> Fetch(string url, int limit, CancellationToken token, HttpClient? client = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var response = await (client ?? Client).GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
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
