using Newtonsoft.Json.Linq;

namespace Buildwright.Core;

internal sealed record BlueprintClipboard(Dictionary<BlueprintCell, EditorTile> Cells, Dictionary<Guid, EditorGroup> Groups);

public sealed partial class BlueprintBlockEditSession
{
    internal IEnumerable<EditorGroup> Ancestors(Guid? id)
    {
        var visited = new HashSet<Guid>();
        while (id is Guid key && visited.Add(key) && groups.TryGetValue(key, out var group))
        {
            yield return group;
            id = group.Parent;
        }
    }

    internal IEnumerable<BlueprintCell> Members(Guid id) =>
        tiles.Where(p => Ancestors(p.Value.Group).Any(g => g.Id == id)).Select(p => p.Key);

    internal Guid GroupCells(IEnumerable<BlueprintCell> selection, string name, Guid? parent)
    {
        var group = new EditorGroup(Guid.NewGuid(), name, parent);
        var changes = selection.Distinct().Where(tiles.ContainsKey)
            .ToDictionary(p => p, p => (EditorTile?)(tiles[p] with { Group = group.Id }));
        Commit(changes, new(groups) { [group.Id] = group });
        return group.Id;
    }

    internal void UpdateGroup(EditorGroup group)
    {
        if (groups.ContainsKey(group.Id) && group != groups[group.Id] && (!group.Parent.HasValue || groups.ContainsKey(group.Parent.Value)) &&
            !Ancestors(group.Parent).Any(g => g.Id == group.Id))
            Commit([], new(groups) { [group.Id] = group });
    }

    internal void AssignGroup(IEnumerable<BlueprintCell> selection, Guid? id) =>
        Commit(selection.Distinct().Where(p => tiles.TryGetValue(p, out var tile) && tile.Group != id)
            .ToDictionary(p => p, p => (EditorTile?)(tiles[p] with { Group = id })));

    internal void RemoveGroup(Guid id, bool deleteContents)
    {
        if (!groups.TryGetValue(id, out var group)) return;
        var updated = new Dictionary<Guid, EditorGroup>(groups);
        var affected = new Dictionary<BlueprintCell, EditorTile?>();
        if (deleteContents)
        {
            foreach (var p in Members(id)) affected[p] = null;
            foreach (var key in groups.Keys.Where(k => Ancestors(k).Any(g => g.Id == id))) updated.Remove(key);
        }
        else
        {
            updated.Remove(id);
            foreach (var child in groups.Values.Where(g => g.Parent == id)) updated[child.Id] = child with { Parent = group.Parent };
            foreach (var (p, tile) in tiles.Where(e => e.Value.Group == id)) affected[p] = tile with { Group = group.Parent };
        }
        Commit(affected, updated);
    }

    internal BlueprintClipboard? CopyCells(IEnumerable<BlueprintCell> selection)
    {
        var chosen = selection.Distinct().Where(tiles.ContainsKey).ToArray();
        if (chosen.Length == 0) return null;
        var origin = chosen.Aggregate(BlueprintCell.Min);
        var data = chosen.ToDictionary(p => p - origin, p => tiles[p]);
        return new(data, data.Values.SelectMany(t => Ancestors(t.Group)).DistinctBy(g => g.Id).ToDictionary(g => g.Id));
    }

    internal bool Paste(BlueprintClipboard clipboard, BlueprintCell at, out BlueprintCell[] placed)
    {
        placed = [];
        var changes = new Dictionary<BlueprintCell, EditorTile?>();
        var groupIds = clipboard.Groups.Keys.ToDictionary(id => id, _ => Guid.NewGuid());
        var updated = new Dictionary<Guid, EditorGroup>(groups);
        foreach (var group in clipboard.Groups.Values)
        {
            var id = groupIds[group.Id];
            updated[id] = group with { Id = id, Parent = group.Parent is Guid parent ? groupIds[parent] : null };
        }
        foreach (var (relative, tile) in clipboard.Cells)
        {
            var p = at + relative;
            if (Tile(p)?.Occupied == true) return false;
            changes[p] = tile with
            {
                Blocks = tile.Blocks.OrderBy(b => b.Order).Select(b => b with { Order = Order() }).ToArray(),
                Decors = tile.Decors.Select(d => d with { Order = Order() }).ToArray(),
                Group = tile.Group is Guid group ? groupIds[group] : null
            };
        }
        if (!Commit(changes, groupIds.Count > 0 ? updated : null)) return false;
        placed = changes.Keys.ToArray();
        return true;
    }

    internal bool DeleteCells(IEnumerable<BlueprintCell> selection) =>
        Commit(selection.Distinct().ToDictionary(p => p, _ => (EditorTile?)null));

    internal bool TransformCells(IEnumerable<BlueprintCell> selection, Func<BlueprintCell, BlueprintCell> destination,
        Func<BlueprintCell, EditorTile, EditorTile>? transform, out BlueprintCell[] placed)
    {
        placed = [];
        var chosen = selection.Distinct().Where(tiles.ContainsKey).ToHashSet();
        var changes = chosen.ToDictionary(p => p, _ => (EditorTile?)null);
        var targets = new HashSet<BlueprintCell>();
        foreach (var p in chosen)
        {
            var target = destination(p);
            if (!targets.Add(target) || !chosen.Contains(target) && Tile(target)?.Occupied == true) return false;
            changes[target] = transform?.Invoke(p, tiles[p]) ?? tiles[p];
        }
        if (!Commit(changes)) return false;
        placed = targets.ToArray();
        return true;
    }

    private void ReadGroups(JObject schematic)
    {
        if (schematic["BuildwrightGroups"] is not JArray entries) return;
        foreach (var entry in entries.OfType<JObject>())
        {
            if (!Guid.TryParse(entry["id"]?.Value<string>(), out var id)) continue;
            groups[id] = new(id, entry["name"]?.Value<string>() ?? "", Guid.TryParse(entry["parent"]?.Value<string>(), out var parent) ? parent : null,
                entry["hidden"]?.Value<bool>() == true);
            foreach (var index in entry["cells"]?.Values<uint>() ?? [])
            {
                var p = Unpack(index);
                if (Tile(p) is { } tile) tiles[p] = tile with { Group = id };
            }
        }
        // Repair orphaned or cyclic parent links in imported editor metadata.
        foreach (var g in groups.Values.ToArray())
            if (g.Parent is Guid p && (!groups.ContainsKey(p) || Ancestors(p).Any(a => a.Id == g.Id))) groups[g.Id] = g with { Parent = null };
    }

    private void WriteGroups(JObject schematic)
    {
        if (groups.Count == 0) { schematic.Remove("BuildwrightGroups"); return; }
        var children = tiles.Where(e => e.Value.Group.HasValue).ToLookup(e => e.Value.Group!.Value, e => BlueprintEditor.Pack(Local(e.Key).ToInt3()));
        schematic["BuildwrightGroups"] = new JArray(groups.Values.Select(g => new JObject
        {
            ["id"] = g.Id.ToString(),
            ["name"] = g.Name,
            ["parent"] = g.Parent?.ToString(),
            ["hidden"] = g.Hidden,
            ["cells"] = new JArray(children[g.Id])
        }));
    }
}
