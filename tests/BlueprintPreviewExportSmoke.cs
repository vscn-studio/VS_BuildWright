using System.Numerics;
using Buildwright.Client;
using Buildwright.Core;
using SkiaSharp;
using Vintagestory.API.Client;

internal static class BlueprintPreviewExportSmoke
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);
        const int width = 64, height = 32;
        int[] texelX = [4, 6, 6, 4, 8, 8];
        int[] texelY = [6, 6, 8, 8, 6, 8];
        var source = new MeshData(6, 24)
        {
            IndicesPerFace = 6,
            xyz = [0,0,0, 1,0,0, 1,1,0, 0,1,0, 2,0,0, 2,1,0],
            Indices = [0,1,2,0,2,3, 1,4,5,1,5,2, 0,1,2,0,2,3, 0,1,2,0,2,3]
        };
        source.SetVerticesCount(6);
        source.SetIndicesCount(source.Indices.Length);
        for (int i = 0; i < source.VerticesCount; i++)
        {
            source.Uv[i * 2] = (texelX[i] + .5f) / width;
            source.Uv[i * 2 + 1] = (texelY[i] + .5f) / height;
            for (int k = 0; k < 4; k++) source.Rgba[i * 4 + k] = (byte)(100 + i * 4 + k);
        }
        foreach (int texture in new[] { 17, 17, 43, 17 }) source.AddTextureId(texture);
        var cell = new BlueprintCell(3, 5, 7);
        var mesh = new BlueprintPreviewMesh(_ => new SKSizeI(width, height));
        mesh.Add(cell, source);

        static SKColor ColorAt(int texture, int x, int y) => new((byte)(texture == 17 ? 255 : 0),
            (byte)(x * 18), (byte)(y * 24), (byte)(y == 6 ? 85 : 255));
        var reads = new HashSet<(int, SKRectI)>();
        SKBitmap Read(int texture, SKRectI rect)
        {
            Check(reads.Add((texture, rect)), "A reused atlas region was read twice.");
            var bitmap = new SKBitmap(rect.Width, rect.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            for (int y = 0; y < rect.Height; y++)
            for (int x = 0; x < rect.Width; x++)
                bitmap.SetPixel(x, y, ColorAt(texture, rect.Left + x, rect.Top + y));
            return bitmap;
        }

        var atlases = mesh.Write(directory, Read);
        CommunityUploadSmoke.Run(directory, atlases).GetAwaiter().GetResult();
        var bytes = File.ReadAllBytes(Path.Combine(directory, "preview.mesh"));
        var item = new CommunityItem(1, "Test", "", "", "", "", 0, 0, "",
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),
            atlases.Select(a => new CommunityAtlas(a.TextureId, a.File, a.Width, a.Height)).ToArray());
        var decoded = CommunityCatalog.Decode(bytes, item);
        Check(decoded.VerticesCount == 12 && decoded.IndicesCount == 24 && decoded.TextureIndices.SequenceEqual(new byte[] { 0, 0, 1, 0 }),
            "Community cards must retain both atlas pages");
        bytes[^1] ^= 1;
        try { CommunityCatalog.Decode(bytes, item); throw new Exception("Expected checksum failure"); }
        catch (InvalidDataException) { }
        var left = new SKRectI(4, 6, 7, 9);
        var right = new SKRectI(6, 6, 9, 9);
        Check(reads.SetEquals([(17, left), (17, right), (43, left)]), "Export read unused source texels.");
        Check(atlases.Select(a => a.TextureId).SequenceEqual([17, 43]) &&
            atlases.All(a => a.Width * a.Height < width * height), "Used atlas order or compact dimensions were lost.");
        using var first = SKBitmap.Decode(Path.Combine(directory, atlases[0].File));
        using var second = SKBitmap.Decode(Path.Combine(directory, atlases[1].File));
        var textureBytes = atlases.Select(atlas =>
        {
            using var bitmap = SKBitmap.Decode(Path.Combine(directory, atlas.File),
                new SKImageInfo(atlas.Width, atlas.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            return CommunityCatalog.AtlasPixels(bitmap);
        }).ToArray();
        using (var stream = File.OpenRead(Path.Combine(directory, "preview.mesh")))
        using (var r = new BinaryReader(stream))
        {
            Check(r.ReadBytes(4).AsSpan().SequenceEqual("BWPM"u8) && r.ReadInt32() == 1, "Invalid preview signature.");
            int n = r.ReadInt32();
            Check(n == 12 && r.ReadInt32() == 24 && r.ReadInt32() == 2 && r.ReadInt32() == 4 && r.ReadInt32() == 6,
                "Preview counts must preserve quads and split shared vertices with different UV crops.");
            var positions = Enumerable.Range(0, n).Select(_ => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle())).ToArray();
            var uv = Enumerable.Range(0, n).Select(_ => new Vector2(r.ReadSingle(), r.ReadSingle())).ToArray();
            var colors = r.ReadBytes(n * 4);
            var indices = Enumerable.Range(0, 24).Select(_ => r.ReadInt32()).ToArray();
            Check(r.ReadInt32() == 17 && r.ReadInt32() == 43, "BWPM atlas IDs do not match PNGs.");
            var faceAtlases = r.ReadBytes(4);
            Check(faceAtlases.SequenceEqual(new byte[] { 0, 0, 1, 0 }) && stream.Position == stream.Length, "Invalid BWPM face table.");
            for (int i = 0; i < indices.Length; i++)
            {
                int original = source.Indices[i], v = indices[i], page = faceAtlases[i / 6];
                Check(positions[v] == new Vector3(cell.X + source.xyz[3 * original], cell.Y + source.xyz[3 * original + 1],
                    cell.Z + source.xyz[3 * original + 2]), "Preview vertex moved out of blueprint space.");
                Check(colors.AsSpan(v * 4, 4).SequenceEqual(source.Rgba.AsSpan(original * 4, 4)), "Preview vertex lost RGBA.");
                var png = page == 0 ? first : second;
                int x = (int)(uv[v].X * png.Width), y = png.Height - 1 - (int)(uv[v].Y * png.Height);
                var expected = ColorAt(atlases[page].TextureId, texelX[original], texelY[original]);
                int texel = ((int)(decoded.Uv[v * 2 + 1] * png.Height) * png.Width +
                    (int)(decoded.Uv[v * 2] * png.Width)) * 4;
                Check(textureBytes[page].AsSpan(texel, 4).SequenceEqual(new byte[] { expected.Red, expected.Green, expected.Blue, expected.Alpha }),
                    "Community GPU upload must match the website's bottom-up atlas rows, including transparency");
                Check(png.GetPixel(x, y) == expected, "The website's UV convention must recover the original RGBA texel.");
                int outwardX = i / 6 == 1 ? (texelX[original] == 6 ? -1 : 1) : (texelX[original] == 4 ? -1 : 1);
                int outwardY = texelY[original] == 6 ? 1 : -1;
                Check(png.GetPixel(x + 2 * outwardX, y + 2 * outwardY) == expected, "Atlas padding must repeat the edge texels.");
            }
        }

        var triangle = new MeshData(3, 3) { IndicesPerFace = 3, xyz = [0,0,0, 1,0,0, 0,1,0], Indices = [0,1,2] };
        triangle.SetVerticesCount(3);
        triangle.SetIndicesCount(3);
        mesh.Add(cell, triangle);
        source.Dispose();
        triangle.Dispose();
        reads.Clear();
        atlases = mesh.Write(directory, Read);
        using var white = SKBitmap.Decode(Path.Combine(directory, atlases[2].File));
        Check(white.Pixels.Contains(SKColors.White), "An untextured face needs a white swatch for vertex colors.");
        using var binary = new BinaryReader(File.OpenRead(Path.Combine(directory, "preview.mesh")));
        binary.BaseStream.Position = 20;
        Check(binary.ReadInt32() == 9 && binary.ReadInt32() == 3, "Mixed triangle/quad meshes must use triangle groups.");
        binary.BaseStream.Seek(-9, SeekOrigin.End);
        Check(binary.ReadBytes(9).SequenceEqual(new byte[] { 0, 0, 0, 0, 1, 1, 0, 0, 2 }), "Mixed faces lost their atlas assignments.");
    }
}
