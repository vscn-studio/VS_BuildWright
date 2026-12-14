using Buildwright.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Buildwright.Client;

internal readonly record struct ChiselBrush(int Size, bool Paint = false)
{
    // TrueChisel inherits ItemChisel, but its draw modes use the hit point instead of the selection box.
    internal static ChiselBrush? Resolve(string? mode) => mode switch
    {
        "1size" => new(1), "2size" => new(2), "4size" => new(4), "8size" => new(8),
        "draw1" => new(1, true), "draw2" => new(2, true), "draw4" => new(4, true), "draw8" => new(8, true),
        _ => null
    };

    internal static ChiselBrush? Active(IClientPlayer player, BlockSelection selection)
    {
        var slot = player.InventoryManager?.ActiveHotbarSlot;
        var item = slot?.Itemstack?.Collectible;
        if (item is ItemChisel chisel)
        {
            int mode = chisel.GetToolMode(slot, player, selection);
            return chisel.ToolModes is { } modes && (uint)mode < modes.Length ? Resolve(modes[mode]?.Code?.Path) : null;
        }
        // Whole-plane, wedge and copy tools can inspect differences, but have no single cubic stroke.
        if (item?.Code?.Domain != "chiseltools") return null;
        return item.Code.Path.Split('-')[0] switch
        {
            "handplaner" or "handwedge" or "paintbrush" or "jonaspaintbrush" or "pantograph"
                or "megapantograph" or "simplepantograph" => new(0),
            _ => null
        };
    }

    internal VoxelPoint Target(BlockSelection selection, Cuboidf? box)
    {
        if (Size == 0) return default;
        if (!Paint && box != null && Math.Abs((box.X2 - box.X1) * 16 - Size) < .001 &&
            Math.Abs((box.Y2 - box.Y1) * 16 - Size) < .001 && Math.Abs((box.Z2 - box.Z1) * 16 - Size) < .001)
            return new((int)(box.X1 * 16), (int)(box.Y1 * 16), (int)(box.Z1 * 16));

        var hit = selection.HitPosition;
        var n = selection.Face.Normali;
        int size = Size;
        bool paint = Paint;
        int Snap(double value, int normal)
        {
            // QP subtracts one cell on positive faces before aligning to the draw size.
            int index = paint ? (int)(value * 16) - Math.Max(0, normal)
                : (int)Math.Floor(value * 16 - normal * .0001);
            return Math.Clamp(index, 0, 15) / size * size;
        }
        return new(Snap(hit.X, n.X), Snap(hit.Y, n.Y), Snap(hit.Z, n.Z));
    }
}

internal readonly record struct VoxelPoint(int X, int Y, int Z)
{
    internal VoxelPoint Step(BlockFacing face, int count) =>
        new(X + face.Normali.X * count, Y + face.Normali.Y * count, Z + face.Normali.Z * count);
    internal bool Inside => (uint)X < 16 && (uint)Y < 16 && (uint)Z < 16;
}

internal readonly record struct ChiselStroke(VoxelPoint Start, ChiselVoxelDiffKind Kind, bool Mixed, int? Material);

internal readonly record struct ChiselSuggestion(ChiselStroke Stroke, int Size, int Count);

internal sealed class ChiselGuide
{
    private readonly ChiselVoxelComparer.Snapshot expected, actual;
    internal int Missing { get; }
    internal int Extra { get; }
    internal int Material { get; }

    internal ChiselGuide(ChiselVoxelComparer.Snapshot expected, ChiselVoxelComparer.Snapshot actual)
    {
        this.expected = expected;
        this.actual = actual;
        for (int i = 0; i < 4096; i++)
        {
            if (expected.Voxels[i] == actual.Voxels[i]) continue;
            if (expected.Voxels[i] == ChiselVoxelComparer.EmptyVoxel) Extra++;
            else if (actual.Voxels[i] == ChiselVoxelComparer.EmptyVoxel) Missing++;
            else Material++;
        }
    }

    // A ray can alternate between the front and the side wall of a tiny recess.
    // Keep the work plane stable until the camera actually moves around the block.
    internal static BlockFacing WorkFace(Vec3d camera, BlockPos block, BlockFacing? previous)
    {
        double x = camera.X - block.X - .5, y = camera.Y - block.Y - .5, z = camera.Z - block.Z - .5;
        double ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
        double largest = Math.Max(ax, Math.Max(ay, az));
        if (previous != null)
        {
            var n = previous.Normali;
            if (x * n.X + y * n.Y + z * n.Z >= largest * .84) return previous;
        }
        if (ay == largest) return y >= 0 ? BlockFacing.UP : BlockFacing.DOWN;
        if (ax == largest) return x >= 0 ? BlockFacing.EAST : BlockFacing.WEST;
        return z >= 0 ? BlockFacing.SOUTH : BlockFacing.NORTH;
    }

    // Project one layer from the aimed side. A correct solid voxel stops the column too.
    internal IEnumerable<(VoxelPoint Point, ChiselVoxelDiffKind Kind)> Surface(BlockFacing face)
    {
        for (int u = 0; u < 16; u++)
        for (int v = 0; v < 16; v++)
        {
            var p = face.Axis switch
            {
                EnumAxis.X => new VoxelPoint(face == BlockFacing.EAST ? 15 : 0, u, v),
                EnumAxis.Y => new VoxelPoint(u, face == BlockFacing.UP ? 15 : 0, v),
                _ => new VoxelPoint(u, v, face == BlockFacing.SOUTH ? 15 : 0)
            };
            for (; p.Inside; p = p.Step(face, -1))
            {
                var wanted = expected.MaterialAt(p.X, p.Y, p.Z);
                var found = actual.MaterialAt(p.X, p.Y, p.Z);
                if (wanted == null && found == null) continue;
                if (found == null)
                {
                    // Start a fill at the support, not at the outer silhouette of the finished piece.
                    // Never jump across an intentional air gap to a different part of the model.
                    var fill = p;
                    for (var q = p.Step(face, -1); q.Inside; q = q.Step(face, -1))
                    {
                        if (actual.MaterialAt(q.X, q.Y, q.Z) != null ||
                            expected.MaterialAt(q.X, q.Y, q.Z) == null) break;
                        fill = q;
                    }
                    yield return (fill, ChiselVoxelDiffKind.Missing);
                }
                else if (wanted != found)
                    yield return (p, wanted == null ? ChiselVoxelDiffKind.Extra : ChiselVoxelDiffKind.Material);
                break;
            }
        }
    }

    // Pick a reachable, aligned stroke that corrects the most cells without changing a correct one.
    // Only run on a face or model change, never for every mouse movement.
    internal ChiselSuggestion? Recommend(BlockFacing face, bool paint)
    {
        var surface = Surface(face).ToArray();
        var seen = new HashSet<VoxelPoint>();
        ChiselSuggestion? best = null;
        for (int size = 8; size >= 1; size /= 2)
        {
            if (best is { } previous && previous.Count >= size * size * size) break;
            seen.Clear();
            foreach (var (point, kind) in surface)
            {
                if (paint != (kind == ChiselVoxelDiffKind.Material)) continue;
                var start = new VoxelPoint(point.X / size * size, point.Y / size * size, point.Z / size * size);
                if (kind == ChiselVoxelDiffKind.Missing &&
                    (!Occupied(start.Step(face, -size), size) || Occupied(start, size))) continue;
                if (!seen.Add(start) || Check(start, size, kind) is not { Mixed: false } hit) continue;
                int count = 0;
                for (int x = start.X; x < start.X + size; x++)
                for (int y = start.Y; y < start.Y + size; y++)
                for (int z = start.Z; z < start.Z + size; z++)
                    if (actual.MaterialAt(x, y, z) != expected.MaterialAt(x, y, z)) count++;
                if (count > (best?.Count ?? 0) || count == best?.Count && size < best?.Size)
                    best = new(hit, size, count);
            }
        }
        return best;
    }

    private bool Occupied(VoxelPoint start, int size)
    {
        if (!start.Inside) return false;
        for (int x = start.X; x < start.X + size; x++)
        for (int y = start.Y; y < start.Y + size; y++)
        for (int z = start.Z; z < start.Z + size; z++)
            if (actual.MaterialAt(x, y, z) != null) return true;
        return false;
    }

    internal ChiselStroke? Stroke(VoxelPoint start, BlockFacing face, ChiselBrush brush)
    {
        if (brush.Size == 0 || !start.Inside) return null;
        var current = Check(start, brush.Size, brush.Paint ? ChiselVoxelDiffKind.Material : ChiselVoxelDiffKind.Extra);
        if (brush.Paint || current is { Mixed: false }) return current;
        var adjacent = start.Step(face, brush.Size);
        var add = adjacent.Inside ? Check(adjacent, brush.Size, ChiselVoxelDiffKind.Missing) : null;
        if (add is { Mixed: false }) return add;
        return current ?? add ?? Check(start, brush.Size, ChiselVoxelDiffKind.Material);
    }

    private ChiselStroke? Check(VoxelPoint p, int size, ChiselVoxelDiffKind kind)
    {
        bool found = false, mixed = false;
        int? material = null;
        if (p.X + size > 16 || p.Y + size > 16 || p.Z + size > 16) return null;
        for (int x = p.X; x < p.X + size; x++)
        for (int y = p.Y; y < p.Y + size; y++)
        for (int z = p.Z; z < p.Z + size; z++)
        {
            var target = expected.MaterialAt(x, y, z);
            var live = actual.MaterialAt(x, y, z);
            if (kind == ChiselVoxelDiffKind.Extra)
            {
                if (live == null) continue;
                if (target == null) found = true;
                else mixed = true;
                continue;
            }
            if (target == null) { mixed = true; continue; }
            if (material != null && material != target) mixed = true;
            material = target;
            if (kind == ChiselVoxelDiffKind.Missing ? live == null : live != null && live != target) found = true;
            if ((kind == ChiselVoxelDiffKind.Material && live == null) ||
                (kind == ChiselVoxelDiffKind.Missing && live != null && live != target)) mixed = true;
        }
        return found ? new(p, kind, mixed, material) : null;
    }
}

// The face map uses screen right and screen down. For horizontal faces snap yaw to the nearest cardinal.
internal sealed record ChiselFaceMap(ChiselGuide Guide, BlockFacing Face, int Rotation,
    ChiselSuggestion? Suggestion, VoxelPoint Cursor, int Size, bool Mixed)
{
    internal (int Col, int Row) Project(VoxelPoint point, int size = 1)
    {
        int end = 16 - size;
        if (Face.Axis == EnumAxis.X)
            return (Face == BlockFacing.EAST ? end - point.Z : point.Z, end - point.Y);
        if (Face.Axis == EnumAxis.Z)
            return (Face == BlockFacing.NORTH ? end - point.X : point.X, end - point.Y);
        var (col, row) = Rotation switch
        {
            1 => (end - point.Z, point.X),
            2 => (end - point.X, end - point.Z),
            3 => (point.Z, end - point.X),
            _ => (point.X, point.Z)
        };
        return (col, Face == BlockFacing.UP ? row : end - row);
    }
}
