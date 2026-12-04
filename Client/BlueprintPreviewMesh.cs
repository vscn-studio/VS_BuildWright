using System.Numerics;
using Buildwright.Core;
using SkiaSharp;
using Vintagestory.API.Client;

namespace Buildwright.Client;

/// <summary>Compacts runtime UV regions and writes the blueprint site's BWPM v1 geometry.</summary>
internal sealed class BlueprintPreviewMesh(Func<int, SKSizeI> textureSize)
{
    private const int Padding = 2;
    internal sealed record AtlasFile(int TextureId, string File, int Width, int Height);
    private sealed class Region(SKRectI source)
    {
        internal readonly SKRectI Source = source;
        internal SKPointI Origin;
        internal SKSizeI PageSize;
    }
    private sealed class Atlas(int texture, byte index, SKSizeI size)
    {
        internal readonly int Texture = texture;
        internal readonly byte Index = index;
        internal readonly SKSizeI Size = size;
        internal readonly Dictionary<SKRectI, Region> Regions = [];
    }
    private readonly record struct Vertex(Vector3 Position, Vector2 Texel, uint Color, Region Region);
    private readonly List<Vertex> vertices = [];
    private readonly List<int> indices = [];
    private readonly List<byte> triangleTextures = [];
    private readonly Dictionary<int, Atlas> atlases = [];
    private readonly Dictionary<(int SourceIndex, Region Region), int> cellVertices = [];
    private bool allQuads = true;

    internal void Add(BlueprintCell cell, MeshData mesh)
    {
        if (mesh.IndicesCount == 0) return;
        int stride = mesh.IndicesPerFace;
        if (stride <= 0 || stride % 3 != 0 || mesh.IndicesCount % stride != 0)
            throw new InvalidDataException("Invalid triangle count in a preview mesh.");
        allQuads &= stride == 6;
        cellVertices.Clear();
        var offset = new Vector3(cell.X, cell.Y, cell.Z);
        for (int first = 0; first < mesh.IndicesCount; first += stride)
        {
            int face = first / stride;
            int textureIndex = face < mesh.TextureIndicesCount ? mesh.TextureIndices[face] : 0;
            int texture = mesh.TextureIds is { Length: > 0 } ids ? ids[textureIndex] : 0;
            var atlas = GetAtlas(texture);
            Vector2 UV(int i) => texture == 0 ? new(.5f) : new(mesh.Uv[i * 2], mesh.Uv[i * 2 + 1]);
            var lo = new Vector2(float.MaxValue);
            var hi = new Vector2(float.MinValue);
            for (int j = first; j < first + stride; j++)
            {
                int v = mesh.Indices[j];
                if ((uint)v >= (uint)mesh.VerticesCount) throw new InvalidDataException("Invalid vertex index in a preview mesh.");
                var uv = UV(v);
                if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y)) throw new InvalidDataException("Non-finite preview UV.");
                lo = Vector2.Min(lo, uv);
                hi = Vector2.Max(hi, uv);
            }
            var rect = AtlasRegionReader.Bounds(atlas.Size, lo, hi);
            if (!atlas.Regions.TryGetValue(rect, out var region)) atlas.Regions[rect] = region = new(rect);
            for (int j = first; j < first + stride; j++)
            {
                int v = mesh.Indices[j];
                // A shared vertex on two differently cropped faces needs a separate UV in the packaged mesh.
                if (!cellVertices.TryGetValue((v, region), out int index))
                {
                    cellVertices[(v, region)] = index = vertices.Count;
                    var position = offset + new Vector3(mesh.xyz[v * 3], mesh.xyz[v * 3 + 1], mesh.xyz[v * 3 + 2]);
                    var texel = UV(v) * new Vector2(atlas.Size.Width, atlas.Size.Height) - new Vector2(rect.Left, rect.Top);
                    uint color = mesh.Rgba != null && v * 4 + 3 < mesh.Rgba.Length ? BitConverter.ToUInt32(mesh.Rgba, v * 4) : uint.MaxValue;
                    vertices.Add(new(position, texel, color, region));
                }
                indices.Add(index);
            }
            for (int j = 0; j < stride; j += 3) triangleTextures.Add(atlas.Index);
        }
    }

    private Atlas GetAtlas(int texture)
    {
        if (atlases.TryGetValue(texture, out var atlas)) return atlas;
        var size = texture == 0 ? new SKSizeI(1, 1) : textureSize(texture);
        if (size.Width <= 0 || size.Height <= 0) throw MissingTexture(texture);
        // The website accepts up to 40 files, including the three non-image files.
        if (atlases.Count >= 37) throw new InvalidDataException(BuildwrightLang.Get("ui.preview.atlas-limit"));
        return atlases[texture] = new(texture, (byte)atlases.Count, size);
    }

    private static InvalidDataException MissingTexture(int texture) => new(BuildwrightLang.Get("ui.preview.texture-error", texture));

    internal List<AtlasFile> Write(string directory, Func<int, SKRectI, SKBitmap?> readPixels)
    {
        if (indices.Count == 0) throw new InvalidDataException(BuildwrightLang.Get("ui.preview.empty"));
        var files = new List<AtlasFile>();
        foreach (var atlas in atlases.Values.OrderBy(a => a.Index))
        {
            var size = Pack(atlas.Regions.Values);
            using var page = new SKBitmap(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            page.Erase(SKColors.Transparent);
            foreach (var region in atlas.Regions.Values)
            {
                using var pixels = atlas.Texture == 0 ? new SKBitmap(1, 1, SKColorType.Rgba8888, SKAlphaType.Unpremul)
                    : readPixels(atlas.Texture, region.Source) ?? throw MissingTexture(atlas.Texture);
                if (atlas.Texture == 0) pixels.Erase(SKColors.White);
                CopyPadded(pixels, page, region.Origin);
            }
            var file = $"atlas-{atlas.Index}.png";
            using var png = page.Encode(SKEncodedImageFormat.Png, 100);
            using var output = File.Create(Path.Combine(directory, file));
            png.SaveTo(output);
            files.Add(new(atlas.Texture, file, size.Width, size.Height));
        }
        using var writer = new BinaryWriter(File.Create(Path.Combine(directory, "preview.mesh")));
        int stride = allQuads ? 6 : 3;
        writer.Write("BWPM"u8);
        writer.Write(1);
        writer.Write(vertices.Count);
        writer.Write(indices.Count);
        writer.Write(files.Count);
        writer.Write(indices.Count / stride);
        writer.Write(stride);
        foreach (var v in vertices) { writer.Write(v.Position.X); writer.Write(v.Position.Y); writer.Write(v.Position.Z); }
        foreach (var v in vertices)
        {
            var region = v.Region;
            writer.Write((region.Origin.X + v.Texel.X) / region.PageSize.Width);
            writer.Write((region.Origin.Y + v.Texel.Y) / region.PageSize.Height);
        }
        foreach (var v in vertices) writer.Write(v.Color);
        foreach (int i in indices) writer.Write(i);
        foreach (var file in files) writer.Write(file.TextureId);
        for (int i = 0; i < triangleTextures.Count; i += stride / 3) writer.Write(triangleTextures[i]);
        return files;
    }

    private static SKSizeI Pack(IEnumerable<Region> regions)
    {
        var sorted = regions.OrderByDescending(r => r.Source.Height).ThenByDescending(r => r.Source.Width).ToArray();
        long area = sorted.Sum(r => (long)(r.Source.Width + 2 * Padding) * (r.Source.Height + 2 * Padding));
        int width = PowerOfTwo(Math.Max(sorted.Max(r => r.Source.Width) + 2 * Padding, (int)Math.Ceiling(Math.Sqrt(area))));
        int x = 0, y = 0, rowHeight = 0;
        foreach (var region in sorted)
        {
            int w = region.Source.Width + 2 * Padding, h = region.Source.Height + 2 * Padding;
            if (x + w > width) { x = 0; y += rowHeight; rowHeight = 0; }
            region.Origin = new(x + Padding, y + Padding);
            x += w;
            rowHeight = Math.Max(rowHeight, h);
        }
        var size = new SKSizeI(width, PowerOfTwo(y + rowHeight));
        foreach (var region in sorted) region.PageSize = size;
        return size;
    }

    private static int PowerOfTwo(int length)
    {
        if (length > 16384) throw new InvalidDataException(BuildwrightLang.Get("ui.preview.image-limit"));
        return (int)BitOperations.RoundUpToPowerOf2((uint)length);
    }

    private static unsafe void CopyPadded(SKBitmap source, SKBitmap page, SKPointI origin)
    {
        // WebGL flips a loaded PNG. Store the GL bottom row at the bottom of the PNG.
        for (int y = -Padding; y < source.Height + Padding; y++)
        {
            int sy = Math.Clamp(y, 0, source.Height - 1);
            int targetY = page.Height - 1 - (origin.Y + y);
            var row = new ReadOnlySpan<uint>((byte*)source.GetPixels() + sy * source.RowBytes, source.Width);
            var target = new Span<uint>((byte*)page.GetPixels() + targetY * page.RowBytes, page.Width);
            row.CopyTo(target.Slice(origin.X, source.Width));
            target.Slice(origin.X - Padding, Padding).Fill(row[0]);
            target.Slice(origin.X + source.Width, Padding).Fill(row[^1]);
        }
    }
}
