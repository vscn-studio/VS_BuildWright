namespace Buildwright.Core;

internal enum SculptAction { Carve, Build, Paint, Plane, MatchPlane, Island, Push, ReplaceMaterial, Rotate, Flip, CopyShape, PasteShape, PasteMaterial }

internal static class BlueprintSculpt
{
    internal static readonly uint FullCube = Pack(0, 0, 0, 16, 16, 16, 0);
    private static uint Pack(int x, int y, int z, int ex, int ey, int ez, int material) =>
        (uint)(x | y << 4 | z << 8 | (ex - 1) << 12 | (ey - 1) << 16 | (ez - 1) << 20 | material << 24);
    private static int Index(int x, int y, int z) => x + z * 16 + y * 256;
    private static bool Inside(BlueprintCell p) => (uint)p.X < 16 && (uint)p.Y < 16 && (uint)p.Z < 16;

    internal static ChiselVoxelData? Brush(ChiselVoxelData source, BlueprintCell hit, BlueprintCell face,
        int size, int materialId, SculptAction action, bool extendPlane = false)
    {
        if (!Inside(hit) || size is not (1 or 2 or 4 or 8)) return null;
        // Empty is zero, leaving the full 0..255 native material index range available.
        var voxels = new int[4096];
        foreach (uint v in source.VoxelCuboids)
        {
            int mat = (int)(v >> 24);
            if (mat >= source.BlockIds.Length) throw new InvalidDataException("Invalid chisel material index.");
            for (int y = (int)(v >> 4 & 15); y <= (v >> 16 & 15); y++)
                for (int z = (int)(v >> 8 & 15); z <= (v >> 20 & 15); z++)
                    for (int x = (int)(v & 15); x <= (v >> 12 & 15); x++) voxels[Index(x, y, z)] = mat + 1;
        }
        var materials = source.BlockIds.ToList();
        int selected = Array.IndexOf(source.BlockIds, materialId) + 1;
        if (selected == 0 && action is SculptAction.Paint or SculptAction.Build or SculptAction.ReplaceMaterial)
        {
            if (materials.Count >= 256) throw new InvalidOperationException("A chiseled block supports 256 materials.");
            materials.Add(materialId);
            selected = materials.Count;
        }
        var previous = (int[])voxels.Clone();
        int sample = voxels[Index(hit.X, hit.Y, hit.Z)];
        if (action == SculptAction.Push)
        {
            Array.Clear(voxels);
            for (int y = 0; y < 16; y++)
                for (int z = 0; z < 16; z++)
                    for (int x = 0; x < 16; x++)
                    {
                        var dest = new BlueprintCell(x, y, z) - face;
                        if (Inside(dest)) voxels[Index(dest.X, dest.Y, dest.Z)] = previous[Index(x, y, z)];
                    }
        }
        else if (action == SculptAction.Island)
        {
            if (sample == 0) return null;
            var pending = new Queue<BlueprintCell>();
            pending.Enqueue(hit);
            BlueprintCell[] steps = [new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1)];
            var visited = new HashSet<BlueprintCell>();
            while (pending.TryDequeue(out var p))
            {
                if (!Inside(p) || !visited.Add(p) || previous[Index(p.X, p.Y, p.Z)] != sample) continue;
                PlaneVoxel(p, sample);
                foreach (var step in steps)
                    if (step.X * face.X + step.Y * face.Y + step.Z * face.Z == 0) pending.Enqueue(p + step);
            }
        }
        else
        {
            var start = action == SculptAction.Build ? hit + face : hit;
            if (!Inside(start)) return null;
            var corner = new BlueprintCell(start.X / size * size, start.Y / size * size, start.Z / size * size);
            for (int y = 0; y < 16; y++)
                for (int z = 0; z < 16; z++)
                    for (int x = 0; x < 16; x++)
                    {
                        int i = Index(x, y, z);
                        bool box = x >= corner.X && x < corner.X + size && y >= corner.Y && y < corner.Y + size && z >= corner.Z && z < corner.Z + size;
                        bool plane = (x - hit.X) * face.X + (y - hit.Y) * face.Y + (z - hit.Z) * face.Z == 0;
                        if (plane && previous[i] != 0 && (action == SculptAction.Plane || action == SculptAction.MatchPlane && previous[i] == sample))
                        {
                            PlaneVoxel(new(x, y, z), previous[i]);
                            continue;
                        }
                        voxels[i] = action switch
                        {
                            SculptAction.Carve when box => 0,
                            SculptAction.Build when box && voxels[i] == 0 => selected,
                            SculptAction.Paint when box && voxels[i] != 0 => selected,
                            SculptAction.ReplaceMaterial when sample > 0 && voxels[i] == sample => selected,
                            _ => voxels[i]
                        };
                    }
        }
        if (previous.AsSpan().SequenceEqual(voxels)) return null;
        var result = BlueprintEditor.Copy(source, source.Position.Copy());
        result.VoxelCuboids = Compress(voxels);
        result.BlockIds = materials.ToArray();
        return result;

        void PlaneVoxel(BlueprintCell p, int value)
        {
            if (!extendPlane) { voxels[Index(p.X, p.Y, p.Z)] = 0; return; }
            var dest = p + face;
            if (Inside(dest) && previous[Index(dest.X, dest.Y, dest.Z)] == 0) voxels[Index(dest.X, dest.Y, dest.Z)] = value;
        }
    }

    private static uint[] Compress(int[] voxels)
    {
        var result = new List<uint>();
        for (int y = 0; y < 16; y++)
            for (int z = 0; z < 16; z++)
                for (int x = 0; x < 16; x++)
                {
                    int material = voxels[Index(x, y, z)];
                    if (material == 0) continue;
                    int ex = x + 1, ez = z + 1, ey = y + 1;
                    while (ex < 16 && voxels[Index(ex, y, z)] == material) ex++;
                    bool Row(int yy, int zz)
                    {
                        for (int xx = x; xx < ex; xx++) if (voxels[Index(xx, yy, zz)] != material) return false;
                        return true;
                    }
                    bool Slice(int yy)
                    {
                        for (int zz = z; zz < ez; zz++) if (!Row(yy, zz)) return false;
                        return true;
                    }
                    while (ez < 16 && Row(y, ez)) ez++;
                    while (ey < 16 && Slice(ey)) ey++;
                    result.Add(Pack(x, y, z, ex, ey, ez, material - 1));
                    for (int yy = y; yy < ey; yy++)
                        for (int zz = z; zz < ez; zz++) Array.Clear(voxels, Index(x, yy, zz), ex - x);
                }
        return result.ToArray();
    }
}
