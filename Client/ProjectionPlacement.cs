using Buildwright.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using System.Reflection;
using Vintagestory.Client.NoObf;

namespace Buildwright.Client;

internal static class ProjectionPlacement
{
    internal sealed record Target(BlockSelection Selection, uint LocalIndex, Block Expected, Block Actual,
        bool SyntheticSelection);

    // A synthetic selection has no real support block behind it.  Vanilla
    // placement code for stairs, slabs, pillars, fences and many modded blocks
    // uses the native selection or a placement behavior to choose orientation,
    // cover and attachment. Passing an air selection into that code can place a
    // different variant or fail to attach correctly. Keep synthetic placement
    // limited to plain blocks.
    internal static bool RequiresNativeSelection(Block block)
    {
        if (block is BlockSnow or BlockSnowLayer) return true;
        if (block.Code?.Path.Split('-').Any(part =>
                string.Equals(part, "snow", StringComparison.OrdinalIgnoreCase)) == true) return true;

        var method = block.GetType().GetMethod(nameof(Block.TryPlaceBlock),
            BindingFlags.Instance | BindingFlags.Public);
        if (method?.DeclaringType != typeof(Block)) return true;
        return block.BlockBehaviors?.Length > 0;
    }

    // VS 1.22 reads the cursor from ClientMain. 1.23 takes explicit screen coordinates.
    // Bind once so both the HUD and clicks use the native ray on either version.
    internal static System.Func<ClientMain, int, int, Ray> CreateCursorRay()
    {
        var picker = new PickingRayUtil();
        const string method = nameof(PickingRayUtil.GetPickingRayByMouseCoordinates);
        if (typeof(PickingRayUtil).GetMethod(method, [typeof(ClientMain), typeof(int), typeof(int)]) is { } explicitXY)
            return explicitXY.CreateDelegate<System.Func<ClientMain, int, int, Ray>>(picker);
        var legacy = typeof(PickingRayUtil).GetMethod(method, [typeof(ClientMain)])!
            .CreateDelegate<System.Func<ClientMain, Ray>>(picker);
        return (client, _, _) => legacy(client);
    }

    internal static Target? Pick(Ray ray, BlockSelection? hit, IBlockAccessor world,
        IReadOnlyDictionary<uint, Block> projected, BlockPos origin, Int3 anchor, int turns, MirrorAxis mirror,
        int visibleLayers, Cuboidf? playerBox = null, Vec3d? playerPosition = null)
    {
        var range = ray.Length;
        if (visibleLayers <= 0 || !double.IsFinite(range) || range < 1e-6) return null;
        if (hit?.Position != null && hit.HitPosition != null && hit.Face != null)
        {
            if (hit.Position.dimension != origin.dimension) return null;
            // The native hit is the exact cursor ray endpoint, including the shape of partial blocks.
            var toHit = Ray.FromPositions(ray.origin, hit.FullPosition);
            if (toHit.Length <= range + 1e-4) ray = toHit;
            else hit = null;
        }
        else hit = null;

        var offsetY = origin.InternalY - origin.Y;
        var start = new Int3(origin.X, origin.InternalY, origin.Z);
        var adjacent = hit?.Position.AddCopy(hit.Face);
        var intersection = new AABBIntersectionTest(null);
        intersection.LoadRayAndPos(ray);
        Target? candidate = null;
        bool CheckTarget(Int3 cell)
        {
            var local = BlueprintTransforms.WorldToCell(cell, anchor, start, turns, mirror);
            if ((uint)local.X > 1023 || (uint)local.Z > 1023 || (uint)local.Y > 1023 || local.Y >= visibleLayers)
                return false;
            var index = RegionCapture.Pack(local.X, local.Y, local.Z);
            if (!projected.TryGetValue(index, out var expected)) return false;
            var pos = new BlockPos(cell.X, cell.Y - offsetY, cell.Z, origin.dimension);
            var actual = world.GetBlock(pos, BlockLayersAccess.Solid);
            if (actual == null || actual.Id != 0 && !actual.IsReplacableBy(expected)) return false;
            if (playerBox != null && playerPosition != null && expected.CollisionBoxes?.Any(box =>
                    playerBox.Intersects(box, cell.X - playerPosition.X, cell.Y - playerPosition.Y,
                        cell.Z - playerPosition.Z)) == true) return false;

            BlockSelection selection;
            if (hit != null && (pos.Equals(adjacent) || pos.Equals(hit.Position)))
            {
                selection = hit.Clone();
                selection.Block = hit.Block;
                selection.Position = pos;
                selection.DidOffset = pos.Equals(adjacent);
            }
            else selection = new BlockSelection { Position = pos, Block = actual };
            candidate = new Target(selection, index, expected, actual, hit == null);
            return true;
        }

        // Without a native hit, also guard against solid geometry while the selection is updating.
        bool Obstructed(Int3 cell)
        {
            var pos = new BlockPos(cell.X, cell.Y - offsetY, cell.Z, origin.dimension);
            var block = world.GetBlock(pos, BlockLayersAccess.Solid);
            return block is { Id: > 0, Replaceable: < 6000 } &&
                block.GetSelectionBoxes(world, pos)?.Any(box =>
                    intersection.RayIntersectsWithCuboid(box, cell.X, cell.Y, cell.Z)) == true;
        }

        if (ProjectionRaycast.TryFind(ray.origin, ray.dir, ray.Length, CheckTarget, out var cell,
                out var face, hit == null ? Obstructed : null))
        {
            var selection = candidate!.Selection;
            if (selection.Face == null)
            {
                selection.Face = face;
                if (!intersection.RayIntersectsWithCuboid(new Cuboidf(0, 0, 0, 1, 1, 1), cell.X, cell.Y, cell.Z))
                    return null;
                selection.HitPosition = intersection.hitPosition.SubCopy(cell.X, cell.Y, cell.Z);
            }
            return candidate;
        }
        // At a shape edge the voxel traversal can miss the cell touching the selected face.
        if (adjacent != null && CheckTarget(new Int3(adjacent.X, adjacent.InternalY, adjacent.Z))) return candidate;
        return null;
    }

    internal static bool SelectMaterial(IPlayerInventoryManager manager, Action<object> sendPacket,
        AssetLocation expected, string? lanternMaterial)
    {
        bool Matches(ItemSlot slot) => MaterialIcon.MatchesProjectedStack(slot.Itemstack, expected, lanternMaterial);
        if (Matches(manager.ActiveHotbarSlot)) return true;
        var hotbar = manager.GetHotbarInventory();
        for (int i = 0; i < hotbar.Count; i++)
        {
            var slot = hotbar[i];
            if (slot is null or ItemSlotOffhand or ItemSlotSkill || slot == manager.OffhandHotbarSlot || !Matches(slot)) continue;
            manager.ActiveHotbarSlotNumber = i;
            return Matches(manager.ActiveHotbarSlot);
        }
        var backpack = manager.GetOwnInventory(GlobalConstants.backpackInvClassName);
        if (backpack == null) return false;
        for (int i = 0; i < backpack.Count; i++)
        {
            var slot = backpack[i];
            if (slot is null or ItemSlotBackpack || !Matches(slot)) continue;
            var packet = hotbar.TryFlipItems(manager.ActiveHotbarSlotNumber, slot);
            if (packet == null) continue;
            sendPacket(packet);
            return Matches(manager.ActiveHotbarSlot);
        }
        return false;
    }
}
