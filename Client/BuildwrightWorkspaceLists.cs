using Buildwright.Core;

namespace Buildwright.Client;

internal sealed partial class BuildwrightWorkspaceDialog
{
    private string directory = "", query = "", search = "", folder = "";
    private int materialPage, diffPage;

    private void FileRows()
    {
        const int width = 276;
        void Export(BlueprintModelFormat? format = null, BlueprintFileKind kind = BlueprintFileKind.NativeJson) =>
            owner.WorkspaceExportBlueprint(blueprintName, format, selectedPath, kind);

        void Load()
        {
            if (selectedPath != null) owner.LoadBlueprintFromLibraryPath(selectedPath);
            else if (owner.WorkspaceLoadBlueprint(blueprintName) is { } loaded) SelectFile(loaded);
        }

        void Reveal(string? path)
        {
            if (path == null) return;
            Navigate(path[..Math.Max(0, path.LastIndexOf('/'))]);
            SelectFile(path);
            revealPath = path;
        }

        void Rename()
        {
            if (selectedPath == null) { capi.ShowBuildwrightError(L("ui.library.select-file")); return; }
            if (string.IsNullOrWhiteSpace(targetName)) { capi.ShowBuildwrightError(L("chat.enter-blueprint-name")); return; }
            Reveal(owner.LibraryRename(selectedPath, targetName));
        }

        void Delete()
        {
            if (selectedPath is not { } path) return;
            Confirm(L("ui.library.confirm-delete", path), () =>
            {
                if (!owner.LibraryDelete(path)) return;
                selectedPath = null;
                blueprintName = targetName = "";
                libraryEntries = null;
                fileScroll.Offset = 0;
            });
        }

        string destination = Page == BuildwrightWorkspacePage.Library ? directory : "";
        void Duplicate(bool template) =>
            Reveal(owner.WorkspaceDuplicateBlueprint(blueprintName, targetName, template, selectedPath, destination));

        if (selectedPath is { } file)
            rows.Add((c, y) =>
            {
                Label(c, y, file, 0, width - 76);
                Icon(c, 218, y, "load", W("load-preview"), Load);
                Icon(c, 256, y, "trash-can", L("ui.library.delete"), Delete);
            });
        if (selectedPath == null || Page != BuildwrightWorkspacePage.Library)
            rows.Add((c, y) =>
            {
                bool showLibraryButton = Page != BuildwrightWorkspacePage.Library;
                int fieldWidth = width - (showLibraryButton ? 76 : 38);
                Input(c, y, 0, fieldWidth, W("blueprint-name"), blueprintName, ChangeFileName);
                Icon(c, fieldWidth + 18, y, "load", W("load-preview"), Load);
                if (showLibraryButton)
                    Icon(c, 256, y, "bookshelf", W("open-library"), () => ShowPage(BuildwrightWorkspacePage.Library));
            });
        rows.Add((c, y) => Button(c, y, 0, width, L("ui.community.upload"), OpenCommunityUpload));
        rows.Add((c, y) =>
        {
            Input(c, y, 0, 174, L("ui.library.new-name"), targetName, v => targetName = v);
            Button(c, y, 180, 96, L("ui.library.rename"), Rename);
        });
        rows.Add((c, y) =>
        {
            Button(c, y, 0, 135, W("duplicate"), () => Duplicate(false));
            Button(c, y, 141, 135, W("template"), () => Duplicate(true));
        });
        rows.Add((c, y) =>
        {
            Input(c, y, 0, width - 38, W("import-path"), importPath, v => importPath = v);
            Icon(c, 256, y, "import", W("import"), () =>
            {
                var path = owner.WorkspaceImportBlueprint(importPath, selectedPath == null ? blueprintName : "", destination);
                if (path != null) importPath = "";
                Reveal(path);
            });
        });
        rows.Add((c, y) =>
        {
            Label(c, y, W("export-title"), 0, width - 38);
            Icon(c, 256, y, "open-folder", L("ui.library.open-exports"), owner.OpenExportDirectory);
        });
        rows.Add((c, y) =>
        {
            Button(c, y, 0, 88, ".vsbp", () => Export(kind: BlueprintFileKind.BuildwrightZip), L("ui.library.export"));
            Button(c, y, 94, 88, "JSON", () => Export(), L("ui.library.export-native"));
            Button(c, y, 188, 88, W("preview"), () => Export(BlueprintModelFormat.PreviewFolder), L("ui.library.export-preview"));
        });
        rows.Add((c, y) =>
        {
            Button(c, y, 0, 135, "Blockbench", () => Export(BlueprintModelFormat.Blockbench), L("ui.library.export-blockbench"));
            Button(c, y, 141, 135, "Blender", () => Export(BlueprintModelFormat.BlenderGlb), L("ui.library.export-blender"));
        });
        rows.Add((c, y) =>
        {
            Button(c, y, 0, 135, W("item-model"), () => Export(BlueprintModelFormat.ItemShape), L("ui.library.export-model"));
            Button(c, y, 141, 135, "STL", () => Export(BlueprintModelFormat.PrintStl), L("ui.library.export-print"));
        });
    }

    private void ListRows<T>(IReadOnlyList<T> items, int size, int current, Action<int> select, Action<T> add)
    {
        size = Math.Max(1, size);
        int pages = Math.Max(1, (items.Count + size - 1) / size);
        int index = Math.Clamp(current, 0, pages - 1);
        select(index);
        foreach (var item in items.Skip(index * size).Take(size)) add(item);
        if (pages > 1) rows.Add((c, y) => Pager(c, y, index, pages, select));
    }

    private void MaterialRows(int capacity)
    {
        var materials = owner.GetWorkspaceMaterials();
        if (materials.Count == 0) { Line(state.BlueprintName ?? W("blueprint-empty")); return; }
        rows.Add((c, y) =>
        {
            Label(c, y, L("ui.materials.summary", materials.Sum(m => m.Completed), materials.Sum(m => m.Required),
                materials.Sum(m => m.Missing)), 0, 258);
            Icon(c, 276, y, "files", W("copy-materials"), owner.WorkspaceCopyMaterials);
        });
        ListRows(materials, Math.Min(14, capacity - 2), materialPage, i => materialPage = i, item =>
        {
            string code = item.DisplayCode.Length == 0 ? item.Code : item.DisplayCode;
            string name = owner.GetMaterialDisplayName(item);
            string tip = (name == code ? code : name + "\n" + code) + "\n" +
                L("ui.materials.summary", item.Completed, item.Required, item.Missing);
            rows.Add((c, y) =>
            {
                Label(c, y, name, 0, 176, tip);
                Label(c, y, $"{item.Completed}/{item.Required}  −{item.Missing}", 181, 115, tip);
            });
        });
    }

    private void DiffRows(int capacity)
    {
        var diff = owner.GetWorkspaceDiff();
        if (diff == null) { Line(L("ui.diff.waiting")); return; }
        rows.Add((c, y) =>
        {
            Label(c, y, L("ui.diff.summary", diff.Progress.ToString("P0"), diff.MissingCount, diff.WrongCount, diff.ExtraCount), 0, 258);
            Icon(c, 276, y, "cycle", L("ui.diff.refresh"), () => dirty = true);
        });
        ListRows(diff.Cells, Math.Min(14, capacity - 2), diffPage, i => diffPage = i, cell =>
        {
            string kind = cell.Kind is DiffKind.Missing or DiffKind.Wrong or DiffKind.Extra
                ? L("ui.diff." + cell.Kind.ToString().ToLowerInvariant()) : cell.Kind.ToString();
            string label = $"{kind}  {cell.Position}";
            Line(label, label + "\n" + L("ui.diff.header.expected") + "  " + cell.ExpectedCode +
                "\n" + L("ui.diff.header.actual") + "  " + cell.ActualCode);
        });
    }
}
