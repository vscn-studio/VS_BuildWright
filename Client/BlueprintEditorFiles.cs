using System.Numerics;
using Buildwright.Core;
using ImGuiNET;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Buildwright.Client;

internal sealed partial class BlueprintBlockEditorDialog
{
    private static readonly string[] FormatKeys = ["ui.library.export","ui.library.export-native","ui.editor.bbmodel",
        "ui.library.export-model","ui.library.export-blockbench","ui.library.export-blender","ui.library.export-print"];
    private int format, checkedRevision = -1;
    private readonly Dictionary<BlueprintCell, string> issues = [];
    private BlueprintCell? locate, centerAfterRender;
    private string fileMessage = "";
    private bool fileFailed;

    private void OpenFiles() { exportOpen = focusExport = true; }
    private void DrawFiles()
    {
        InspectDraft();
        Text(path);
        ActionButton("ui.editor.save", () => Save(), session.IsDirty);
        ImGui.Separator();
        ActionButton("ui.library.export-preview", () => Export(true));
        Combo("ui.editor.format", FormatKeys.Select(L).ToArray(), format, i => format = i);
        ActionButton("ui.editor.export-draft", () => Export(false));
        Button("ui.library.open-exports", owner.OpenExportDirectory);
        if (fileMessage.Length > 0)
        {
            if (fileFailed) ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1, .4f, .39f, 1));
            try { Text(fileMessage); }
            finally { if (fileFailed) ImGui.PopStyleColor(); }
        }
        if (issues.Count == 0) return;
        ImGui.Separator();
        Text(BuildwrightLang.Get("ui.editor.issues", issues.Count));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1, .4f, .39f, 1));
        try
        {
            foreach (var (p, reason) in issues)
            {
                var cell = session.Local(p);
                if (ImGui.Selectable($"({cell.X}, {cell.Y}, {cell.Z})  {reason}", locate == p))
                {
                    locate = centerAfterRender = p;
                    SetSelection([p]);
                    preview.InvalidateGeometry();
                    failedRevision = -1;
                }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(reason);
            }
        }
        finally { ImGui.PopStyleColor(); }
    }

    private void AddIssue(BlueprintCell p, string reason)
    {
        if (!issues.TryGetValue(p, out var old)) issues[p] = reason;
        else if (!old.Contains(reason, StringComparison.Ordinal)) issues[p] = old + " / " + reason;
    }

    private void InspectDraft()
    {
        if (checkedRevision == session.Revision) return;
        checkedRevision = session.Revision;
        issues.Clear();
        locate = null;
        var resolved = new Dictionary<int, bool>();
        foreach (var p in session.Positions)
        {
            var tile = session.Tile(p)!;
            foreach (int id in tile.Blocks.Select(b => b.Id).Concat(tile.Decors.Select(d => (int)(d.Value & 0xffffff)))
                .Concat(tile.Chisel?.BlockIds ?? []).Concat(tile.Chisel?.DecorIds ?? []))
            {
                if (id == 0) continue;
                var code = session.BlockCode(id);
                if (!resolved.TryGetValue(id, out bool found))
                {
                    var loc = string.IsNullOrWhiteSpace(code) ? null : new AssetLocation(code);
                    resolved[id] = found = loc != null && capi.World.GetBlock(loc) is { Id: > 0 } block && block.Code == loc;
                }
                if (!found) AddIssue(p, BuildwrightLang.Get("ui.editor.missing-code", code ?? $"#{id}"));
            }
            if (tile.Payload != null)
            {
                var tree = BlockEntityCapture.Decode(tile.Payload);
                if (tree == null) AddIssue(p, E("bad-entity"));
                if (tree?.GetTreeAttribute("inventory")?.GetTreeAttribute("slots") is { } slots)
                    foreach (var pair in slots)
                        if (pair.Value is ItemstackAttribute { value: { } stack } && stack.Class == EnumItemClass.Item)
                        {
                            var code = session.ItemCode(stack.Id);
                            if (code == null || capi.World.GetItem(new AssetLocation(code)) == null)
                                AddIssue(p, BuildwrightLang.Get("ui.editor.missing-code", code ?? $"#{stack.Id}"));
                        }
            }
            if (tile.Chisel is { } data && data.VoxelCuboids.Any(v => (v >> 24) >= data.BlockIds.Length))
                AddIssue(p, E("bad-voxel"));
            if (tile.ModData != null)
            {
                try { tile.ModData.ToObject<Dictionary<string, byte[]>>(); }
                catch (Exception ex) { AddIssue(p, BuildwrightLang.Get("ui.editor.bad-mod-data", ex.Message)); }
            }
            if (tile.Entity?.CompatData.Count > 0) AddIssue(p, E("sidecar-only"));
        }
    }

    private BlueprintDocument DraftForFile(bool native)
    {
        var doc = session.BuildDocument();
        if (!native) return doc;
        bool incompatible = false;
        foreach (var p in session.Positions)
        {
            var tile = session.Tile(p)!;
            string key = BlueprintEditor.Pack(session.Local(p).ToInt3()).ToString();
            string? payload = tile.Payload ?? tile.Entity?.TreeAscii85;
            if (tile.Payload == null && tile.Chisel is { } chisel)
            {
                var solid = tile.Blocks.FirstOrDefault(b => b.Id > 0 && !session.Fluid(b.Id));
                if (solid != null && session.BlockCode(solid.Id) is { Length: > 0 } code &&
                    capi.World.GetBlock(new AssetLocation(code)) is { Id: > 0 } block)
                    payload = BlueprintEditorTools.WriteChisel(tile with { Payload = payload }, block, chisel).Payload;
            }
            if (tile.Entity?.CompatData.Count > 0 || (tile.Chisel != null || tile.Entity != null) && string.IsNullOrEmpty(payload))
            { AddIssue(p, E("sidecar-only")); incompatible = true; }
            if (payload != null && tile.Payload == null) ((JObject)(doc.Schematic["BlockEntities"] ??= new JObject()))[key] = payload;
        }
        if (incompatible) throw new InvalidDataException(E("native-sidecar-error"));
        if (doc.Metadata.AnchorOffset is not { X: 0, Y: 0, Z: 0 } || doc.Schematic["anchorOffset"] != null)
            doc.Schematic["anchorOffset"] = JObject.FromObject(doc.Metadata.AnchorOffset);
        BuildwrightModSystem.ParseSchematic(doc);
        return doc;
    }

    private bool Save()
    {
        try
        {
            InspectDraft();
            save(DraftForFile(Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase)));
            session.MarkSaved();
            fileFailed = false;
            notice = fileMessage = E("saved");
            return true;
        }
        catch (Exception ex)
        {
            fileFailed = true;
            notice = fileMessage = BuildwrightLang.Get("ui.editor.save-error", ex.GetBaseException().Message);
            OpenFiles();
            return false;
        }
    }

    private void Export(bool previewFolder)
    {
        var directory = BuildwrightModSystem.ExportDirectory;
        try
        {
            InspectDraft();
            if (previewFolder)
                fileMessage = BlueprintPreviewExport.Export(capi, directory, DraftForFile(false));
            else if (format == 2)
            {
                var output = BlueprintBbmodelExport.Export(capi, directory, session, AddIssue);
                fileMessage = BuildwrightLang.Get("ui.library.exported", output) + "\n" + L("ui.model.material-rights");
            }
            else if (format < 2)
            {
                var kind = format == 0 ? BlueprintFileKind.BuildwrightZip : BlueprintFileKind.NativeJson;
                var output = BlueprintExporter.Export(directory, DraftForFile(format == 1), kind);
                fileMessage = BuildwrightLang.Get("ui.library.exported", output);
            }
            else
            {
                BlueprintModelFormat[] formats = [BlueprintModelFormat.ItemShape,BlueprintModelFormat.Blockbench,
                    BlueprintModelFormat.BlenderGlb,BlueprintModelFormat.PrintStl];
                fileMessage = BlueprintItemModelExport.Export(capi, directory, session.BuildDocument(false), formats[format - 3]);
            }
            fileFailed = false;
        }
        catch (Exception ex)
        {
            if (ex.Data["BlueprintCell"] is BlueprintCell local) AddIssue(session.Stable(local), ex.Message);
            fileFailed = true;
            fileMessage = BuildwrightLang.Get("ui.library.export-failed", ex.Message);
        }
    }
}
