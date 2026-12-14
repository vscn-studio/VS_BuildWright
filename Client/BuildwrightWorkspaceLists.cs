using Buildwright.Core;

namespace Buildwright.Client;

internal sealed partial class BuildwrightWorkspaceDialog
{
    private string directory = "", query = "", search = "", folder = "";
    private int libraryPage, materialPage, diffPage;

    private void FileRows()
    {
        Line(state.BlueprintName ?? W("blueprint-empty"));
        rows.Add((c, y) =>
        {
            Input(c, y, 0, 220, W("blueprint-name"), blueprintName, v => blueprintName = v);
            Icon(c, 238, y, "load", W("load-preview"), () => owner.WorkspaceLoadBlueprint(blueprintName));
            Icon(c, 276, y, "bookshelf", W("open-library"), () => ShowPage(BuildwrightWorkspacePage.Library));
        });
        rows.Add((c, y) =>
        {
            Input(c, y, 0, 258, W("import-path"), importPath, v => importPath = v);
            Icon(c, 276, y, "import", W("import"), () => owner.WorkspaceImportBlueprint(importPath, blueprintName));
        });
        rows.Add((c, y) =>
        {
            Label(c, y, W("export-title"), 0, 258, W("export-hint"));
            Icon(c, 276, y, "open-folder", L("ui.library.open-exports"), owner.OpenExportDirectory);
        });
        Pair("JSON", () => owner.WorkspaceExportBlueprint(blueprintName),
            W("preview"), () => owner.WorkspaceExportBlueprint(blueprintName, BlueprintModelFormat.PreviewFolder),
            L("ui.library.export-native"), L("ui.library.export-preview"));
        Pair("Blockbench", () => owner.WorkspaceExportBlueprint(blueprintName, BlueprintModelFormat.Blockbench),
            "Blender", () => owner.WorkspaceExportBlueprint(blueprintName, BlueprintModelFormat.BlenderGlb),
            L("ui.library.export-blockbench"), L("ui.library.export-blender"));
        Pair(W("item-model"), () => owner.WorkspaceExportBlueprint(blueprintName, BlueprintModelFormat.ItemShape),
            "STL", () => owner.WorkspaceExportBlueprint(blueprintName, BlueprintModelFormat.PrintStl),
            L("ui.library.export-model"), L("ui.library.export-print"));
        rows.Add((c, y) => Input(c, y, 0, Width, W("copy-name"), targetName, v => targetName = v));
        Pair(W("duplicate"), () => owner.WorkspaceDuplicateBlueprint(blueprintName, targetName, false),
            W("template"), () => owner.WorkspaceDuplicateBlueprint(blueprintName, targetName, true));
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

    private void LibraryRows(int capacity)
    {
        var entries = owner.GetBlueprintLibraryEntries(directory, search, 0);
        void Navigate(string path)
        {
            directory = path;
            query = search = "";
            libraryPage = sectionIndex = 0;
        }
        rows.Add((c, y) =>
        {
            Label(c, y, "/" + directory, 0, 258);
            if (directory.Length > 0)
                Icon(c, 276, y, "arrow-up", L("ui.library.up"), () => Navigate(directory[..Math.Max(0, directory.LastIndexOf('/'))]));
        });
        rows.Add((c, y) =>
        {
            Input(c, y, 0, 258, L("ui.library.search"), query, v => query = v);
            Icon(c, 276, y, "magnifying-glass", L("ui.library.search"), () => { search = query; libraryPage = 0; });
        });
        if (entries.Count == 0) Line(L("ui.library.empty"));
        ListRows(entries, Math.Min(10, capacity - 4), libraryPage, i => libraryPage = i, entry =>
        {
            string tip = entry.RelativePath;
            if (entry.Summary is { } summary) tip += "\n" + W("selection-state", summary.Dimensions, summary.BlockCount);
            if (entry.IsUnreadable) tip += "\n" + L("ui.library.unreadable");
            rows.Add((c, y) =>
            {
                if (entry.IsUnreadable) { Label(c, y, entry.Name, tip: tip); return; }
                void Open()
                {
                    if (entry.IsDirectory) Navigate(entry.RelativePath);
                    else owner.LoadBlueprintFromLibraryPath(entry.RelativePath);
                }
                Icon(c, 12, y, entry.IsDirectory ? "open-folder" : "blueprint", tip, Open);
                Button(c, y, 38, 258, entry.Name, Open, tip);
            });
        });
        rows.Add((c, y) =>
        {
            Input(c, y, 0, 258, L("ui.library.new-folder"), folder, v => folder = v);
            Icon(c, 276, y, "full-folder", L("ui.library.new-folder"), () =>
            {
                var result = owner.LibraryCreateFolder(directory, folder);
                capi.ShowChatMessage(result.Message);
                if (result.Success) { folder = ""; Navigate(directory); }
            });
        });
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
            string name = item.DisplayCode.Length == 0 ? item.Code : item.DisplayCode;
            string tip = name + "\n" + L("ui.materials.summary", item.Completed, item.Required, item.Missing);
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
