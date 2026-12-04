using Newtonsoft.Json.Linq;

namespace Buildwright.Core;

public readonly record struct BlueprintCell(int X, int Y, int Z)
{
    public static BlueprintCell operator +(BlueprintCell a, BlueprintCell b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static BlueprintCell operator -(BlueprintCell a, BlueprintCell b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    internal static BlueprintCell From(Int3 p) => new(p.X, p.Y, p.Z);
    internal Int3 ToInt3() => new(X, Y, Z);
    internal static BlueprintCell Min(BlueprintCell a, BlueprintCell b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
    internal static BlueprintCell Max(BlueprintCell a, BlueprintCell b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
    public int Axis(int axis) => axis switch { 0 => X, 1 => Y, _ => Z };
}

internal sealed record EditorBlock(int Id, long Order);
internal sealed record EditorDecor(long Value, long Order);
internal sealed record EditorTile
{
    public EditorBlock[] Blocks { get; init; } = [];
    public EditorDecor[] Decors { get; init; } = [];
    public BlockEntityRecord? Entity { get; init; }
    public string? Payload { get; init; }
    public ChiselVoxelData? Chisel { get; init; }
    public int[] ItemIds { get; init; } = [];
    public JToken? ModData { get; init; }
    public Guid? Group { get; init; }
    public bool Occupied => Blocks.Any(b => b.Id > 0) || Decors.Length > 0 || Entity != null || Chisel != null || Payload != null || ModData != null;
    public EditorTile WithoutAttachments() => new() { Blocks = Blocks, Group = Group };
}

internal sealed record EditorGroup(Guid Id, string Name, Guid? Parent = null, bool Hidden = false);

/// <summary>All edits share one sparse, atomic history. Coordinates stay stable as the native bounds grow.</summary>
public sealed partial class BlueprintBlockEditSession
{
    private readonly record struct Bounds(BlueprintCell Min, BlueprintCell Max)
    {
        public BlueprintCell Size => Max - Min;
        public Bounds Include(BlueprintCell p) => new(BlueprintCell.Min(Min, p), BlueprintCell.Max(Max, p + new BlueprintCell(1, 1, 1)));
    }
    private sealed record TileChange(BlueprintCell Position, EditorTile? Before, EditorTile? After);
    private sealed record Change(TileChange[] Tiles, Bounds Before, Bounds After,
        Dictionary<Guid, EditorGroup> OldGroups, Dictionary<Guid, EditorGroup> NewGroups);

    private readonly BlueprintDocument source;
    private readonly Func<string, bool> isFluid;
    private readonly Func<string, BlueprintCell, string>? shiftEntity;
    private readonly Dictionary<BlueprintCell, EditorTile> tiles = [];
    private Dictionary<Guid, EditorGroup> groups = [];
    private readonly Dictionary<int, string> codes = [];
    private readonly Dictionary<string, int> ids = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, string> itemCodes = [];
    private readonly List<Change> history = [];
    private Bounds bounds;
    private int cursor, savedCursor, nextId = 1;
    private long nextOrder;
    public bool CanUndo => cursor > 0;
    public bool CanRedo => cursor < history.Count;
    public bool IsDirty => cursor != savedCursor;
    public int Revision { get; private set; }
    public BlueprintCell Dimensions => bounds.Size;
    public IEnumerable<string> Materials => ids.Keys;
    internal IEnumerable<BlueprintCell> Positions => tiles.Where(p => p.Value.Occupied).Select(p => p.Key);
    internal IReadOnlyDictionary<Guid, EditorGroup> Groups => groups;
    internal BlueprintCell Stable(BlueprintCell p) => p + bounds.Min;
    internal BlueprintCell Local(BlueprintCell p) => p - bounds.Min;
    internal EditorTile? Tile(BlueprintCell stable) => tiles.GetValueOrDefault(stable);

    public BlueprintBlockEditSession(BlueprintDocument source, Func<string, bool> isFluid,
        Func<string, BlueprintCell, string>? shiftEntity = null)
    {
        this.source = source;
        this.isFluid = isFluid;
        this.shiftEntity = shiftEntity;
        var size = BlueprintEditor.Dimensions(source);
        bounds = new(default, new(Math.Max(1, size.X), Math.Max(1, size.Y), Math.Max(1, size.Z)));
        var s = source.Schematic;
        foreach (var entry in (s["BlockCodes"] as JObject ?? []).Properties())
        {
            int id = int.Parse(entry.Name);
            string code = entry.Value.Value<string>()!;
            codes.Add(id, code);
            if (id > 0) ids.TryAdd(code, id);
        }
        foreach (var entry in (s["ItemCodes"] as JObject ?? []).Properties())
            itemCodes[int.Parse(entry.Name)] = entry.Value.Value<string>()!;
        EditorTile At(BlueprintCell p) => Tile(p) ?? new();
        ReadPairs("Indices", "BlockIds", (p, value, i) =>
        {
            var tile = At(p);
            int id = value.Value<int>();
            tiles[p] = tile with { Blocks = [.. tile.Blocks, new(id, i * 4L)] };
            codes.TryAdd(id, string.Empty);
        });
        ReadPairs("DecorIndices", "DecorIds", (p, value, i) =>
        {
            var tile = At(p);
            var id = value.Value<long>();
            tiles[p] = tile with { Decors = [.. tile.Decors, new(id, i * 4L)] };
            codes.TryAdd((int)(id & 0xffffff), string.Empty);
        });
        foreach (var prop in (s["BlockEntities"] as JObject ?? []).Properties())
        {
            var p = Unpack(uint.Parse(prop.Name));
            tiles[p] = At(p) with { Payload = prop.Value.Value<string>() };
        }
        foreach (var prop in (s["ModData"] as JObject ?? []).Properties())
        {
            var p = Unpack(uint.Parse(prop.Name));
            tiles[p] = At(p) with { ModData = prop.Value };
        }
        foreach (var entity in source.BlockEntities)
        {
            var p = BlueprintCell.From(entity.Position);
            tiles[p] = At(p) with { Entity = entity };
        }
        foreach (var chisel in source.ChiselData)
        {
            var p = BlueprintCell.From(chisel.Position);
            tiles[p] = At(p) with { Chisel = chisel };
            foreach (int id in chisel.BlockIds.Concat(chisel.DecorIds ?? [])) codes.TryAdd(id, string.Empty);
        }
        ReadGroups(s);
        void ReadPairs(string indicesKey, string valuesKey, Action<BlueprintCell, JToken, int> read)
        {
            var indices = s[indicesKey] as JArray ?? [];
            var values = s[valuesKey] as JArray ?? [];
            if (indices.Count != values.Count) throw new InvalidDataException($"{indicesKey} and {valuesKey} have different lengths.");
            for (int i = 0; i < indices.Count; i++) read(Unpack(indices[i].Value<uint>()), values[i], i);
            nextOrder = Math.Max(nextOrder, indices.Count * 4L);
        }
    }

    private static BlueprintCell Unpack(uint index) => BlueprintCell.From(BlueprintEditor.Unpack(index));
    public string? BlockCode(int id) => codes.GetValueOrDefault(id);
    internal string? ItemCode(int id) => itemCodes.GetValueOrDefault(id);
    internal int PaletteId(string code)
    {
        if (ids.TryGetValue(code, out var id)) return id;
        while (codes.ContainsKey(nextId)) nextId++;
        codes[nextId] = code;
        return ids[code] = nextId++;
    }
    internal int ItemPaletteId(string code, int preferred)
    {
        foreach (var pair in itemCodes) if (pair.Value == code) return pair.Key;
        while (itemCodes.ContainsKey(preferred)) preferred++;
        itemCodes[preferred] = code;
        return preferred;
    }
    internal bool Fluid(int id) => BlockCode(id) is { Length: > 0 } code && isFluid(code);
    private long Order() => nextOrder += 4;

    internal EditorTile WithSolid(EditorTile tile, string code)
    {
        var solid = tile.Blocks.FirstOrDefault(b => b.Id > 0 && !Fluid(b.Id));
        var water = tile.Blocks.FirstOrDefault(b => b.Id > 0 && Fluid(b.Id));
        long order = solid?.Order ?? (water == null ? Order() : water.Order - 1);
        return tile with { Blocks = [.. tile.Blocks.Where(b => b.Id > 0 && Fluid(b.Id)), new(PaletteId(code), order)] };
    }

    public bool Add(BlueprintCell local, string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return false;
        var p = Stable(local);
        var tile = Tile(p) ?? new();
        bool fluid = isFluid(code);
        if (tile.Blocks.Any(b => b.Id > 0 && Fluid(b.Id) == fluid)) return false;
        var water = tile.Blocks.FirstOrDefault(b => b.Id > 0 && Fluid(b.Id));
        long order = !fluid && water != null ? water.Order - 1 : Order();
        return Put(p, tile with { Blocks = [.. tile.Blocks.Where(b => b.Id != 0), new(PaletteId(code), order)] });
    }
    public bool Remove(BlueprintCell local, int id) => Edit(local, id, null);
    public bool Replace(BlueprintCell local, int id, string code) => !string.IsNullOrWhiteSpace(code) && Edit(local, id, code);
    private bool Edit(BlueprintCell local, int id, string? code)
    {
        var p = Stable(local);
        return Tile(p) is { } tile && EditedBlock(tile, id, code) is { } replacement && Put(p, replacement);
    }
    internal bool ReplaceCells(IEnumerable<BlueprintCell> selection, string code)
    {
        var changes = new Dictionary<BlueprintCell, EditorTile?>();
        foreach (var p in selection)
        {
            if (Tile(p) is not { } tile) continue;
            var block = tile.Blocks.FirstOrDefault(b => b.Id > 0 && Fluid(b.Id) == isFluid(code)) ?? tile.Blocks.FirstOrDefault(b => b.Id > 0);
            if (block != null && EditedBlock(tile, block.Id, code) is { } replacement) changes[p] = replacement;
        }
        return Commit(changes);
    }
    private EditorTile? EditedBlock(EditorTile tile, int id, string? code)
    {
        if (tile.Blocks.FirstOrDefault(b => b.Id == id) is not { } block) return null;
        if (code != null && (string.Equals(BlockCode(id), code, StringComparison.OrdinalIgnoreCase) ||
            tile.Blocks.Any(b => b != block && b.Id > 0 && Fluid(b.Id) == isFluid(code)))) return null;
        var others = tile.Blocks.Where(b => b != block).ToList();
        if (!Fluid(id) || !others.Any(b => b.Id > 0 && !Fluid(b.Id))) tile = tile.WithoutAttachments();
        if (code != null) others.Add(new(PaletteId(code), block.Order));
        return tile with { Blocks = others.ToArray() };
    }

    internal bool Put(BlueprintCell stable, EditorTile tile) => Commit(new() { [stable] = tile });
    internal bool Commit(Dictionary<BlueprintCell, EditorTile?> updates, Dictionary<Guid, EditorGroup>? newGroups = null)
    {
        var next = bounds;
        var changes = new List<TileChange>();
        foreach (var (p, value) in updates)
        {
            var after = value is { Occupied: true } || value?.Blocks.Length > 0 ? value : null;
            var before = Tile(p);
            if (before == after) continue;
            if (after != null) next = next.Include(p);
            changes.Add(new(p, before, after));
        }
        if (next.Size.X > 1024 || next.Size.Y > 1024 || next.Size.Z > 1024) return false;
        if (changes.Count == 0 && newGroups == null) return false;
        if (savedCursor > cursor) savedCursor = -1;
        history.RemoveRange(cursor, history.Count - cursor);
        history.Add(new(changes.ToArray(), bounds, next, groups, newGroups ?? groups));
        Redo();
        return true;
    }
    private void Apply(Change change, bool forward)
    {
        foreach (var entry in change.Tiles)
        {
            var tile = forward ? entry.After : entry.Before;
            if (tile == null) tiles.Remove(entry.Position);
            else tiles[entry.Position] = tile;
        }
        bounds = forward ? change.After : change.Before;
        groups = forward ? change.NewGroups : change.OldGroups;
        Revision++;
    }
    public void Undo() { if (CanUndo) Apply(history[--cursor], false); }
    public void Redo() { if (CanRedo) Apply(history[cursor++], true); }
    private Dictionary<BlueprintCell, EditorTile>? savedTiles;
    private Dictionary<Guid, EditorGroup>? savedGroups;
    private Bounds savedBounds;
    public void MarkSaved()
    {
        savedCursor = cursor;
        savedTiles = new(tiles);
        savedGroups = groups;
        savedBounds = bounds;
    }
    internal bool ResetToSaved()
    {
        if (!IsDirty) return false;
        var snapshot = savedTiles;
        if (snapshot == null)
        {
            var initial = new BlueprintBlockEditSession(source, isFluid, shiftEntity);
            snapshot = initial.tiles;
            savedGroups = initial.groups;
            savedBounds = initial.bounds;
        }
        var changes = tiles.Keys.Union(snapshot.Keys).Select(p => new TileChange(p, Tile(p), snapshot.GetValueOrDefault(p)))
            .Where(c => c.Before != c.After).ToArray();
        history.RemoveRange(cursor, history.Count - cursor);
        history.Add(new(changes, bounds, savedBounds, groups, savedGroups!));
        Redo();
        MarkSaved();
        return true;
    }

    public BlueprintDocument BuildDocument() => BuildDocument(true);
    internal BlueprintDocument BuildDocument(bool includeWorldEntities)
    {
        var s = (JObject)source.Schematic.DeepClone();
        var doc = new BlueprintDocument
        {
            Schematic = s,
            NativeEnvelope = source.NativeEnvelope,
            Metadata = JObject.FromObject(source.Metadata).ToObject<BlueprintMetadata>()!
        };
        var size = Dimensions;
        s["SizeX"] = size.X; s["SizeY"] = size.Y; s["SizeZ"] = size.Z;
        doc.Metadata.Dimensions = size.ToInt3();
        var indices = new JArray(); var blockIds = new JArray();
        var palette = (JObject)(s["BlockCodes"] ??= new JObject());
        void MapBlock(int id)
        {
            if (palette[id.ToString()] == null && BlockCode(id) is { Length: > 0 } code) palette[id.ToString()] = code;
        }
        var be = new JObject(); var mods = new JObject();
        var entries = new List<(long Order, uint P, int Id)>();
        var decors = new List<(long Order, uint P, long Id)>();
        foreach (var (stable, tile) in tiles)
        {
            var p = Local(stable).ToInt3();
            uint index = BlueprintEditor.Pack(p);
            foreach (var block in tile.Blocks) { entries.Add((block.Order, index, block.Id)); MapBlock(block.Id); }
            foreach (var decor in tile.Decors)
            {
                decors.Add((decor.Order, index, decor.Value));
                MapBlock((int)(decor.Value & 0xffffff));
            }
            if (tile.Payload != null) be[index.ToString()] = tile.Payload;
            if (tile.ModData != null) mods[index.ToString()] = tile.ModData.DeepClone();
            foreach (int id in tile.ItemIds)
                ((JObject)(s["ItemCodes"] ??= new JObject()))[id.ToString()] = itemCodes[id];
            if (tile.Entity != null) doc.BlockEntities.Add(BlueprintEditor.Copy(tile.Entity, p));
            if (tile.Chisel != null)
            {
                doc.ChiselData.Add(BlueprintEditor.Copy(tile.Chisel, p));
                foreach (int id in tile.Chisel.BlockIds) MapBlock(id);
                foreach (int id in tile.Chisel.DecorIds ?? []) MapBlock(id);
            }
        }
        foreach (var e in entries.OrderBy(e => e.Order)) { indices.Add(e.P); blockIds.Add(e.Id); }
        s["Indices"] = indices; s["BlockIds"] = blockIds;
        if (s["BlockEntities"] != null || be.Count > 0) s["BlockEntities"] = be;
        if (s["ModData"] != null || mods.Count > 0) s["ModData"] = mods;
        if (s["DecorIndices"] != null || decors.Count > 0)
        {
            var ordered = decors.OrderBy(e => e.Order).ToArray();
            s["DecorIndices"] = new JArray(ordered.Select(e => e.P));
            s["DecorIds"] = new JArray(ordered.Select(e => e.Id));
        }
        WriteGroups(s);
        if (!includeWorldEntities) s.Remove("Entities");
        if (bounds.Min != default)
        {
            doc.Metadata.AnchorOffset = Local(BlueprintCell.From(doc.Metadata.AnchorOffset)).ToInt3();
            if (s["OriginalPos"] is JObject origin)
                foreach (var (axis, offset) in new[] { ("X", bounds.Min.X), ("Y", bounds.Min.Y), ("Z", bounds.Min.Z) })
                    if (origin.GetValue(axis, StringComparison.OrdinalIgnoreCase) is JValue v) v.Value = v.Value<int>() + offset;
            if (s["Entities"] is JArray entities)
                for (int i = 0; i < entities.Count; i++)
                    entities[i] = (shiftEntity ?? throw new InvalidOperationException("A game entity resolver is required."))(entities[i].Value<string>()!, default(BlueprintCell) - bounds.Min);
        }
        doc.Metadata.BlockCount = indices.Count;
        doc.Metadata.MaterialCount = CountMaterials(doc);
        if (be.Count == 0 && doc.BlockEntities.Count == 0) doc.Metadata.Capabilities.Remove("blockentities");
        else if (!doc.Metadata.Capabilities.Contains("blockentities")) doc.Metadata.Capabilities.Add("blockentities");
        if (doc.ChiselData.Count == 0) doc.Metadata.Capabilities.Remove("chisel-voxels");
        else if (!doc.Metadata.Capabilities.Contains("chisel-voxels")) doc.Metadata.Capabilities.Add("chisel-voxels");
        doc.Metadata.SchematicSha256 = null;
        return doc;
    }

    internal static int CountMaterials(BlueprintDocument doc)
    {
        var used = new HashSet<int>(doc.Schematic["BlockIds"]?.Values<int>() ?? []);
        foreach (var decor in doc.Schematic["DecorIds"]?.Values<long>() ?? []) used.Add((int)(decor & 0xffffff));
        foreach (var chisel in doc.ChiselData) { used.UnionWith(chisel.BlockIds); used.UnionWith(chisel.DecorIds ?? []); }
        var palette = doc.Schematic["BlockCodes"] as JObject;
        return used.Where(id => id > 0).Select(id => palette?[id.ToString()]?.Value<string>())
            .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Count();
    }
}
