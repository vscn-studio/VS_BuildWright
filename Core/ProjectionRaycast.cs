using Vintagestory.API.MathTools;

namespace Buildwright.Core;

/// <summary>Traverses grid cells in front of the camera, stopping at the first projected cell.</summary>
public static class ProjectionRaycast
{
    public static bool TryFind(Vec3d origin, Vec3d direction, double maxDistance,
        Func<Int3, bool> isTarget, out Int3 target, out BlockFacing hitFace,
        Func<Int3, bool>? isBlocked = null)
    {
        target = new Int3();
        hitFace = BlockFacing.UP;
        double length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y + direction.Z * direction.Z);
        if (length < 1e-9 || maxDistance <= 0) return false;
        double dx = direction.X / length, dy = direction.Y / length, dz = direction.Z / length;
        int x = (int)Math.Floor(origin.X), y = (int)Math.Floor(origin.Y), z = (int)Math.Floor(origin.Z);
        int sx = Math.Sign(dx), sy = Math.Sign(dy), sz = Math.Sign(dz);
        double tx = FirstBoundary(origin.X, x, dx, sx), ty = FirstBoundary(origin.Y, y, dy, sy),
            tz = FirstBoundary(origin.Z, z, dz, sz);
        double dtx = sx == 0 ? double.PositiveInfinity : Math.Abs(1 / dx);
        double dty = sy == 0 ? double.PositiveInfinity : Math.Abs(1 / dy);
        double dtz = sz == 0 ? double.PositiveInfinity : Math.Abs(1 / dz);
        while (true)
        {
            var cell = new Int3(x, y, z);
            if (isBlocked?.Invoke(cell) == true) return false;
            if (isTarget(cell))
            {
                target = cell;
                return true;
            }
            double next = Math.Min(tx, Math.Min(ty, tz));
            if (next > maxDistance || double.IsPositiveInfinity(next)) return false;
            const double epsilon = 1e-10;
            if (tx <= next + epsilon) hitFace = sx > 0 ? BlockFacing.WEST : BlockFacing.EAST;
            else if (ty <= next + epsilon) hitFace = sy > 0 ? BlockFacing.DOWN : BlockFacing.UP;
            else hitFace = sz > 0 ? BlockFacing.NORTH : BlockFacing.SOUTH;
            if (tx <= next + epsilon) { x += sx; tx += dtx; }
            if (ty <= next + epsilon) { y += sy; ty += dty; }
            if (tz <= next + epsilon) { z += sz; tz += dtz; }
        }
    }

    private static double FirstBoundary(double origin, int cell, double direction, int step)
    {
        if (step == 0) return double.PositiveInfinity;
        return ((step > 0 ? cell + 1 : cell) - origin) / direction;
    }
}
