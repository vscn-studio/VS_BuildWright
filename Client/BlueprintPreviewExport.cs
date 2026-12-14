using System.Security.Cryptography;
using Buildwright.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace Buildwright.Client;

internal static class BlueprintPreviewExport
{
    internal static string Export(ICoreClientAPI api, string directory, BlueprintDocument source)
    {
        var schematic = BlueprintPreviewRenderer.MeshSchematic(source);
        using var textures = new AtlasRegionReader();
        var mesh = new BlueprintPreviewMesh(textures.Size);
        int missingMeshes = 0;
        BuildwrightGhostMesh.VisitEditorCells(api, schematic, source, (packed, _, cellMesh) =>
        {
            if (cellMesh == null || cellMesh.IndicesCount == 0) { missingMeshes++; return; }
            var cell = BlueprintCell.From(BlueprintEditor.Unpack(packed));
            try { mesh.Add(cell, cellMesh); }
            catch (Exception ex) { ex.Data["BlueprintCell"] = cell; throw; }
        });

        // The codec normalizes metadata on write. Exporting an active projection must leave its document intact.
        var document = new BlueprintDocument
        {
            Metadata = JObject.FromObject(source.Metadata).ToObject<BlueprintMetadata>()!,
            Schematic = source.Schematic, BlockEntities = source.BlockEntities, ChiselData = source.ChiselData
        };
        var meta = document.Metadata;
        if (string.IsNullOrWhiteSpace(meta.GameVersion))
            meta.GameVersion = document.Schematic["GameVersion"]?.Value<string>() is { Length: > 0 } version ? version : GameVersion.ShortGameVersion;
        string name = BlueprintRepository.SanitizeName(meta.Name);
        string blueprintFile = name + ".vsbp";
        const string meshFile = "preview.mesh";
        string staging = Path.Combine(directory, ".preview-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        string result;
        try
        {
            var atlases = mesh.Write(staging, textures.Read);
            new BlueprintCodec().Write(Path.Combine(staging, blueprintFile), document);
            string hash;
            using (var stream = File.OpenRead(Path.Combine(staging, meshFile)))
                hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            var requiredMods = meta.Dependencies.Where(id => !string.IsNullOrWhiteSpace(id) && !id.Equals("game", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).Select(id =>
                {
                    var info = api.ModLoader.GetMod(id.ToLowerInvariant())?.Info;
                    return new { id, name = info?.Name ?? id, version = info?.Version ?? "" };
                });
            var manifest = new
            {
                formatVersion = 1, meta.Name, meta.Author, meta.Description, meta.GameVersion,
                blueprintFile, meshFile, meshSha256 = hash, meta.Dimensions, meta.BlockCount, meta.MaterialCount, requiredMods, atlases
            };
            File.WriteAllText(Path.Combine(staging, "preview.json"), JsonConvert.SerializeObject(manifest, Formatting.Indented,
                new JsonSerializerSettings { ContractResolver = new CamelCasePropertyNamesContractResolver() }));
            result = Publish(staging, directory, name);
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
        var message = BuildwrightLang.Get("ui.library.exported", result);
        if (missingMeshes > 0) message += "\n" + BuildwrightLang.Get("ui.preview.missing-meshes", missingMeshes);
        return message;
    }

    private static string Publish(string staging, string parent, string name)
    {
        for (int copy = 1; ; copy++)
        {
            string destination = Path.Combine(parent, copy == 1 ? name : $"{name} ({copy})");
            try { Directory.Move(staging, destination); return destination; }
            catch (IOException) when (File.Exists(destination) || Directory.Exists(destination)) { }
        }
    }
}
