using System.Numerics;
using System.Text;
using Buildwright.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkiaSharp;
using Vintagestory.API.Client;

namespace Buildwright.Client;

/// <summary>Writes an editable Blockbench free model from the same cell meshes as the editor viewport.</summary>
internal static class BlueprintBbmodelExport
{
    internal static string Export(ICoreClientAPI api, string directory, BlueprintBlockEditSession session,
        Action<BlueprintCell, string> issue)
    {
        var document = session.BuildDocument(false);
        var elements = new JArray();
        var outliner = new JArray();
        var groups = session.Groups.Values.ToDictionary(g => g.Id, g => new JObject
        {
            ["name"] = g.Name,
            ["uuid"] = g.Id.ToString(),
            ["origin"] = new JArray(0, 0, 0),
            ["visibility"] = !g.Hidden,
            ["children"] = new JArray()
        });
        JArray Children(Guid? parent) => parent.HasValue ? (JArray)groups[parent.Value]["children"]! : outliner;
        foreach (var group in session.Groups.Values) Children(group.Parent).Add(groups[group.Id]);
        using var textures = new AtlasPatches();
        var schematic = BlueprintPreviewRenderer.MeshSchematic(document);
        foreach (var packed in schematic.DecorIndices.Distinct())
            issue(session.Stable(BlueprintCell.From(BlueprintEditor.Unpack(packed))),BuildwrightLang.Get("ui.editor.decor-export"));
        BuildwrightGhostMesh.VisitEditorCells(api, schematic, document, (packed, id, mesh) =>
        {
            var cell = BlueprintCell.From(BlueprintEditor.Unpack(packed));
            var stable = session.Stable(cell);
            var name = session.BlockCode(id) ?? $"#{id}";
            var uuid = Guid.NewGuid().ToString();
            var offset = new Vector3(cell.X * 16, cell.Y * 16, cell.Z * 16);
            JObject element;
            if (mesh == null)
            {
                issue(stable, BuildwrightLang.Get("ui.editor.placeholder", name));
                element = new JObject
                {
                    ["type"] = "cube",
                    ["from"] = Point(offset),
                    ["to"] = Point(offset + new Vector3(16)),
                    ["color"] = 3,
                    ["faces"] = new JObject(new[] { "north", "south", "east", "west", "up", "down" }.Select(f =>
                        new JProperty(f, new JObject { ["uv"] = new JArray(0, 0, 16, 16) })))
                };
            }
            else element = Mesh(mesh, textures, () => issue(stable, BuildwrightLang.Get("ui.editor.texture-failed", name)));
            element["origin"] = Point(offset + new Vector3(8));
            element["name"] = $"{name} ({cell.X}, {cell.Y}, {cell.Z})";
            element["uuid"] = uuid;
            elements.Add(element);
            Children(session.Tile(stable)?.Group).Add(uuid);
        });
        var model = new JObject
        {
            ["meta"] = new JObject { ["format_version"] = "4.10", ["model_format"] = "free", ["box_uv"] = false },
            ["name"] = document.Metadata.Name,
            ["resolution"] = new JObject { ["width"] = 16, ["height"] = 16 },
            ["elements"] = elements,
            ["outliner"] = outliner,
            ["textures"] = textures.Assets
        };
        return BlueprintExporter.ExportBinary(directory, document.Metadata.Name, ".bbmodel", Encoding.UTF8.GetBytes(model.ToString(Formatting.None)));
    }

    private static JArray Point(Vector3 p) => new(p.X, p.Y, p.Z);
    private static JObject Mesh(MeshData mesh, AtlasPatches textures, Action textureFailed)
    {
        var vertices = new JObject(); var faces = new JObject();
        var vertexNames = new string[mesh.VerticesCount];
        // The game duplicates vertices at UV seams. Blockbench keeps UVs per face.
        var names = new Dictionary<Vector3, string>();
        for (int i = 0; i < mesh.VerticesCount; i++)
        {
            var p = new Vector3(mesh.xyz[i * 3], mesh.xyz[i * 3 + 1], mesh.xyz[i * 3 + 2]);
            if (!names.TryGetValue(p, out var key))
            {
                names[p] = key = "v" + names.Count;
                vertices[key] = Point(p * 16 - new Vector3(8));
            }
            vertexNames[i] = key;
        }
        int stride = Math.Max(3, mesh.IndicesPerFace);
        for (int first = 0; first < mesh.IndicesCount; first += stride)
        {
            int end = Math.Min(first + stride, mesh.IndicesCount);
            int face = first / stride;
            int atlas = mesh.TextureIds is { Length: > 0 } ids
                ? ids[face < mesh.TextureIndicesCount ? mesh.TextureIndices[face] : 0] : 0;
            Vector2 UV(int i) => mesh.Uv == null ? default : new(mesh.Uv[i * 2], mesh.Uv[i * 2 + 1]);
            var lo = new Vector2(float.MaxValue); var hi = new Vector2(float.MinValue);
            for (int j = first; j < end; j++)
            {
                var uv = UV(mesh.Indices[j]); lo = Vector2.Min(lo, uv); hi = Vector2.Max(hi, uv);
            }
            var patch = atlas > 0 ? textures.Get(atlas, lo, hi) : null;
            if (atlas > 0 && patch == null) textureFailed();
            for (int j = first; j + 2 < end; j += 3)
            {
                var corners = new JArray(); var uvs = new JObject();
                for (int k = 0; k < 3; k++)
                {
                    int index = mesh.Indices[j + k];
                    string key = vertexNames[index];
                    var uv = patch?.Map(UV(index)) ?? Vector2.Zero;
                    corners.Add(key); uvs[key] = new JArray(uv.X, uv.Y);
                }
                if (uvs.Count == 3) faces["f" + faces.Count] = new JObject
                { ["vertices"] = corners, ["uv"] = uvs, ["texture"] = patch?.Index };
            }
        }
        return new JObject { ["type"] = "mesh", ["vertices"] = vertices, ["faces"] = faces };
    }

    private sealed record Patch(int Index, Vector2 Start, Vector2 Size)
    {
        public Vector2 Map(Vector2 uv) => (uv - Start) / Size * 16;
    }

    // Each embedded PNG contains only the UV rectangle actually used by a model face.
    private sealed class AtlasPatches : IDisposable
    {
        internal JArray Assets { get; } = [];
        private readonly Dictionary<(int Atlas, int X, int Y, int W, int H), Patch?> patches = [];
        private readonly AtlasRegionReader reader = new();

        internal Patch? Get(int texture, Vector2 lo, Vector2 hi)
        {
            var atlas = reader.Size(texture);
            if (atlas.Width <= 0 || atlas.Height <= 0) return null;
            var rect = AtlasRegionReader.Bounds(atlas,lo,hi);
            var key = (texture,rect.Left,rect.Top,rect.Width,rect.Height);
            if (patches.TryGetValue(key,out var patch)) return patch;
            using var bitmap = reader.Read(texture,rect);
            if (bitmap == null) return patches[key] = null;
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            int index = Assets.Count;
            Assets.Add(new JObject
            {
                ["id"] = index.ToString(),
                ["name"] = $"material_{index}.png",
                ["uuid"] = Guid.NewGuid().ToString(),
                ["uv_width"] = 16,
                ["uv_height"] = 16,
                ["mode"] = "bitmap",
                ["source"] = "data:image/png;base64," + Convert.ToBase64String(png.ToArray())
            });
            var size = new Vector2(atlas.Width, atlas.Height);
            return patches[key] = new(index, new Vector2(rect.Left, rect.Top) / size, new Vector2(rect.Width, rect.Height) / size);
        }
        public void Dispose() => reader.Dispose();
    }
}
