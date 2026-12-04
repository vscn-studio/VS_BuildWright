using System.Numerics;
using Buildwright.Core;
using Buildwright.Protocol;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Buildwright.Client;

/// <summary>Applies native block orientations, storage inventories and microblock data to detached editor tiles.</summary>
internal sealed class BlueprintEditorTools(ICoreClientAPI api, BlueprintBlockEditSession session)
{
    private ChiselVoxelData? copiedShape;

    internal bool PlaceStack(BlueprintCell stable, ItemStack source, int? replaceId, int turns, int quadrant)
    {
        var tile = session.Tile(stable) ?? new();
        if (tile.Blocks.Any(b => b.Id > 0 && !session.Fluid(b.Id) && b.Id != replaceId)) return false;
        if (replaceId is int fluid && session.Fluid(fluid))
            tile = tile with { Blocks = tile.Blocks.Where(b => b.Id != fluid).ToArray() };
        var tree = new TreeAttribute();
        tree.SetFloat("meshAngle", turns * MathF.PI / 2);
        if (source.Block is BlockShapeFromAttributes shape && source.Attributes.GetString("type") is { } type)
        {
            tree.SetString("type",type);
            foreach (string key in new[]{"collected","overrideTextureCode","repairState","offsetX","offsetY","offsetZ","rotateX","rotateZ"})
                if (source.Attributes[key] is { } value) tree[key] = value.Clone();
            return session.Put(stable,WithPayload(session.WithSolid(tile.WithoutAttachments(),shape.Code.ToString()),tree,shape));
        }
        var storage = api.World.GetBlock(new AssetLocation("game:groundstorage"));
        if (storage?.Code?.Path != "groundstorage" || source.Item is not { } item) return false;
        var props = item.GetBehavior<CollectibleBehaviorGroundStorable>()?.StorageProps;
        if (props == null)
        {
            // Ground storage supports an explicit layout for items without a default ground-storage behavior.
            tree.SetBool("forceStorageProps", true);
            tree.SetString("storageProps", """{"layout":"SingleCenter","collisionBox":{"x1":0.25,"y1":0,"z1":0.25,"x2":0.75,"y2":0.25,"z2":0.75}}""");
        }
        var slot = props?.Layout switch
        {
            EnumGroundStorageLayout.Quadrants => quadrant,
            EnumGroundStorageLayout.Halves or EnumGroundStorageLayout.WallHalves => quadrant / 2,
            _ => 0
        };
        var slots = new TreeAttribute();
        int itemId = session.ItemPaletteId(item.Code.ToString(), item.Id);
        var stack = source.Clone();
        stack.Id = itemId;
        stack.StackSize = 1;
        slots.SetItemstack(slot.ToString(),stack);
        var inventory = new TreeAttribute();
        inventory.SetInt("qslots", 4);
        inventory["slots"] = slots;
        tree["inventory"] = inventory;
        tree.SetInt("attachFace", BlockFacing.NORTH.GetHorizontalRotated(BlueprintOrientation.NativeDegrees(turns)).Index);
        var result = session.WithSolid(tile.WithoutAttachments(), storage.Code.ToString());
        return session.Put(stable, WithPayload(result, tree, storage) with { ItemIds = [itemId] });
    }

    internal bool Rotate(IReadOnlyCollection<BlueprintCell> cells, int turns, out BlueprintCell[] placed)
    {
        placed = [];
        if (cells.Count == 0) return false;
        var min = cells.Aggregate(BlueprintCell.Min);
        var max = cells.Aggregate(BlueprintCell.Max);
        var schematic = BlueprintEditorPreview.MeshSchematic(session.BuildDocument(false));
        BlueprintCell Destination(BlueprintCell p) => turns == 1
            ? new(min.X + p.Z - min.Z, p.Y, min.Z + max.X - p.X)
            : new(min.X + max.Z - p.Z, p.Y, min.Z + p.X - min.X);
        return session.TransformCells(cells, Destination, (p, tile) =>
        {
            int RotatedId(int id)
            {
                if (session.BlockCode(id) is not { Length: > 0 } code) return id;
                var block = api.World.GetBlock(new AssetLocation(code));
                return block?.Id > 0 ? session.PaletteId(BlueprintOrientation.ResolveBlock(api.World, block, turns, null).Code.ToString()) : id;
            }
            var rotated = tile with
            {
                Blocks = tile.Blocks.Select(b => b with { Id = RotatedId(b.Id) }).ToArray(),
                Decors = tile.Decors.Select(d =>
                {
                    long face = d.Value >> 24;
                    long position = face / 6 * 6 + BlueprintOrientation.TransformFacing((int)(face % 6), turns, null);
                    return d with { Value = position << 24 | (uint)RotatedId((int)(d.Value & 0xffffff)) };
                }).ToArray()
            };
            var solid = tile.Blocks.FirstOrDefault(b => b.Id > 0 && !session.Fluid(b.Id));
            var payload = tile.Payload ?? tile.Entity?.TreeAscii85;
            if (solid == null) return rotated;
            var native = ReadChisel(tile);
            if (native != null && session.BlockCode(RotatedId(solid.Id)) is { } microCode)
            {
                var block = api.World.GetBlock(new AssetLocation(microCode));
                if (block?.Id > 0) return WriteChisel(rotated, block, ChiselTransforms.Transform(native, turns, MirrorAxis.None));
            }
            if (payload == null) return rotated;
            if (session.BlockCode(solid.Id) is { } code && api.World.GetBlock(new AssetLocation(code)) is BlockShapeFromAttributes shape &&
                BlockEntityCapture.Decode(payload) is { } tree)
            {
                tree.SetFloat("meshAngle",tree.GetFloat("meshAngle")+turns*MathF.PI/2);
                var offset = new Vec3f(tree.GetFloat("offsetX")+.5f,.5f,tree.GetFloat("offsetZ")+.5f);
                var next = BlueprintOrientation.TransformPoint(offset,turns,null);
                tree.SetFloat("offsetX",next.X-.5f);
                tree.SetFloat("offsetZ",next.Z-.5f);
                return WithPayload(rotated,tree,shape);
            }
            var packed = BlueprintEditor.Pack(session.Local(p).ToInt3());
            var transformed = BlockEntityCapture.TransformPayload(api, schematic, packed, payload, turns, MirrorAxis.None);
            return WithEncodedPayload(rotated, transformed, tile.Entity?.EntityClass);
        }, out placed);
    }

    internal bool Sculpt(BlueprintSurface hit, SculptAction action, int size, string material, Item? qpTool, bool extendPlane = false)
    {
        var stable = session.Stable(hit.Cell);
        if (session.Tile(stable) is not { } tile || session.Fluid(hit.BlockId) ||
            session.BlockCode(hit.BlockId) is not { Length: > 0 } code) return false;
        var sourceBlock = api.World.GetBlock(new AssetLocation(code));
        if (sourceBlock?.Id is not > 0) return false;
        var original = ReadChisel(tile);
        var chisel = original;
        if (chisel == null)
        {
            // Ordinary entity-bearing blocks carry state that a conversion would discard.
            if (tile.Payload != null || tile.Entity != null) return false;
            var boxes = sourceBlock.CollisionBoxes;
            var cuboids = boxes?.Where(b => b.X2 > b.X1 && b.Y2 > b.Y1 && b.Z2 > b.Z1).Select(b =>
            {
                int Lo(float v) => Math.Clamp((int)MathF.Round(v * 16), 0, 15);
                int Hi(float v, int low) => Math.Clamp((int)MathF.Round(v * 16), low + 1, 16);
                int x = Lo(b.X1), y = Lo(b.Y1), z = Lo(b.Z1);
                return BlockEntityMicroBlock.ToUint(x, y, z, Hi(b.X2, x), Hi(b.Y2, y), Hi(b.Z2, z), 0);
            }).ToArray();
            if (cuboids is not { Length: > 0 }) cuboids = [BlueprintSculpt.FullCube];
            chisel = new() { BlockIds = [hit.BlockId], VoxelCuboids = cuboids, OriginalVoxelCuboids = cuboids };
        }
        if (action == SculptAction.CopyShape) { copiedShape = chisel; return true; }
        var micro = original != null ? sourceBlock : api.World.GetBlock(new AssetLocation("game:chiseledblock"));
        if (micro?.Id is not > 0) return false;
        var result = chisel;
        if (action == SculptAction.Rotate || action == SculptAction.Flip)
        {
            var axis = hit.Normal.Y != 0 ? MirrorAxis.Y : hit.Normal.X != 0 ? MirrorAxis.Z : MirrorAxis.X;
            result = ChiselTransforms.Transform(chisel, action == SculptAction.Rotate ? 1 : 0, action == SculptAction.Flip ? axis : MirrorAxis.None);
        }
        else if (action is SculptAction.PasteShape or SculptAction.PasteMaterial)
        {
            if (copiedShape == null) return false;
            result = BlueprintEditor.Copy(copiedShape, chisel.Position.Copy());
            if (action == SculptAction.PasteShape)
            {
                // QPTech's pure cuboid operation can be called on a draft without invoking a held-world action.
                var strip = qpTool?.GetType().GetMethod("CuboidStripMaterials",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.FlattenHierarchy);
                result.VoxelCuboids = strip?.Invoke(null, [result.VoxelCuboids.ToList(), (byte)0]) is List<uint> stripped
                    ? stripped.ToArray() : result.VoxelCuboids.Select(v => v & 0xffffff).ToArray();
                result.OriginalVoxelCuboids = result.OriginalVoxelCuboids.Select(v => v & 0xffffff).ToArray();
                result.BlockIds = [chisel.BlockIds.First()];
            }
        }
        else
        {
            var normal = new Vector3(hit.Normal.X, hit.Normal.Y, hit.Normal.Z);
            var point = (hit.Point - new Vector3(hit.Cell.X, hit.Cell.Y, hit.Cell.Z)) * 16 - normal * .02f;
            int Voxel(float v) => Math.Clamp((int)MathF.Floor(v), 0, 15);
            int mat = hit.BlockId;
            if (action is SculptAction.Build or SculptAction.Paint or SculptAction.ReplaceMaterial)
            {
                if (string.IsNullOrWhiteSpace(material) || api.World.GetBlock(new AssetLocation(material)) is not { Id: > 0 } selected || selected.ForFluidsLayer) return false;
                mat = session.PaletteId(selected.Code.ToString());
            }
            result = BlueprintSculpt.Brush(chisel, new(Voxel(point.X), Voxel(point.Y), Voxel(point.Z)), hit.Normal, size, mat, action, extendPlane);
            if (result == null) return false;
            if (result.VoxelCuboids.Length == 0) return session.Remove(hit.Cell, hit.BlockId);
        }
        return session.Put(stable, WriteChisel(session.WithSolid(tile, micro.Code.ToString()), micro, result));
    }

    private static ChiselVoxelData? ReadChisel(EditorTile tile)
    {
        if (tile.Chisel != null) return tile.Chisel;
        return (tile.Payload ?? tile.Entity?.TreeAscii85) is { } payload ? BlueprintItemModelExport.ReadChisel(payload, new()) : null;
    }

    internal static EditorTile WriteChisel(EditorTile tile, Block block, ChiselVoxelData data)
    {
        var tree = (tile.Payload is { } payload ? BlockEntityCapture.Decode(payload) : null) ?? new TreeAttribute();
        tree["materials"] = new IntArrayAttribute(data.BlockIds);
        tree["cuboids"] = new IntArrayAttribute(data.VoxelCuboids);
        tree["originalCuboids"] = new IntArrayAttribute(data.OriginalVoxelCuboids);
        if (tree["availMaterialQuantities"] is IntArrayAttribute previous && previous.value.Length != data.BlockIds.Length)
        {
            var quantities = Enumerable.Repeat(4096, data.BlockIds.Length).ToArray();
            Array.Copy(previous.value, quantities, Math.Min(previous.value.Length, quantities.Length));
            tree["availMaterialQuantities"] = new IntArrayAttribute(quantities);
        }
        if (data.DecorIds != null) tree["decorIds"] = new IntArrayAttribute(data.DecorIds);
        tree.SetInt("rotation", (360 + data.Rotation) << 10);
        tree.SetInt("decorRot", data.DecorRotations);
        foreach (string key in new[] { "sideSolid", "sideAlmostSolid", "emitSideAo" }) tree.RemoveAttribute(key);
        return WithPayload(tile, tree, block) with { Chisel = data };
    }

    internal static EditorTile WithPayload(EditorTile tile, ITreeAttribute tree, Block block)
    {
        tree.SetString("blockCode", block.Code.ToShortString());
        return WithEncodedPayload(tile, BlockEntityCapture.EncodeTree(tree), block.EntityClass);
    }

    private static EditorTile WithEncodedPayload(EditorTile tile, string payload, string? entityClass)
    {
        var record = tile.Entity == null ? new BlockEntityRecord { EntityClass = entityClass } : BlueprintEditor.Copy(tile.Entity, new());
        record.TreeAscii85 = payload;
        return tile with { Payload = payload, Entity = record };
    }
}
