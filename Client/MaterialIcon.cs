using Buildwright.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Buildwright.Client;

/// <summary>One cached inventory preview per material. Display variants never change material accounting.</summary>
internal sealed class MaterialIcon : IDisposable
{
    private readonly ICoreClientAPI api;
    private readonly ItemStack? original;
    private readonly Lazy<Dictionary<string, Block>> inventoryBlocks;
    private DummySlot? slot;
    private MultiTextureMeshRef? model;
    private MeshRef? textureQuad;
    private int textureId;

    internal MaterialIcon(ICoreClientAPI api, ItemStack? original, Lazy<Dictionary<string, Block>> inventoryBlocks)
    {
        this.api = api;
        this.original = original;
        this.inventoryBlocks = inventoryBlocks;
    }

    internal static void ApplyChiselPreview(ItemStack stack, ChiselVoxelData preview)
    {
        stack.Attributes["materials"] = new IntArrayAttribute(preview.BlockIds.ToArray());
        stack.Attributes["cuboids"] = new IntArrayAttribute(preview.VoxelCuboids.ToArray());
    }

    // Keep material, finish and mod domain intact. Ignore orientation only at complete variant boundaries.
    internal static string InventoryKey(AssetLocation code)
    {
        var parts = code.Path.Split('-');
        if (code.Domain == "game" && parts is ["log", "grown", _, "ud" or "ns" or "we"])
            parts[1] = "placed";
        for (int i = 1; i < parts.Length; i++)
        {
            parts[i] = parts[i] switch
            {
                "east" or "west" or "north" or "south" => "@facing",
                "ns" or "we" or "ud" => "@axis",
                "up" or "down" => "@vertical",
                "left" or "right" => "@side",
                "free" or "snow" => "@cover",
                _ => parts[i]
            };
        }
        return code.Domain + ":" + string.Join('-', parts);
    }

    internal static bool MatchesProjectedBlock(AssetLocation held, AssetLocation expected)
    {
        if (InventoryKey(held) == InventoryKey(expected)) return true;
        // Fences are placed from an east-west inventory stack, while the blueprint
        // records the connected placement state such as "empty" or "n".
        if (held.Domain == "game" && expected.Domain == "game" &&
            held.FirstCodePart() == "woodenfence" && expected.FirstCodePart() == "woodenfence")
        {
            var heldParts = held.Path.Split('-');
            var expectedParts = expected.Path.Split('-');
            // Fence connection state and snow cover are generated from the
            // world. The inventory item supplies the same base fence material.
            return heldParts.ElementAtOrDefault(1) == expectedParts.ElementAtOrDefault(1);
        }
        if (held.Domain == "game" && expected.Domain == "game" &&
            (expected.FirstCodePart() is "oillampceilingfix" or "oillampwallfix") &&
            held.FirstCodePart() == "oillamp")
            return held.Path.Split('-').ElementAtOrDefault(1) == expected.Path.Split('-').ElementAtOrDefault(1);
        return false;
    }

    internal static bool MatchesProjectedStack(ItemStack? stack, AssetLocation expected, string? expectedLanternMaterial)
    {
        if (stack?.Block?.Code is not { } code || !MatchesProjectedBlock(code, expected)) return false;
        return expectedLanternMaterial == null || stack.Attributes.GetString("material") == expectedLanternMaterial;
    }

    internal static Dictionary<string, Block> IndexInventoryBlocks(IEnumerable<Block> blocks)
    {
        var result = new Dictionary<string, Block>();
        foreach (var block in blocks)
        {
            if (block?.Code == null || block.IsMissing ||
                !(block.CreativeInventoryTabs?.Length > 0 || block.CreativeInventoryStacks?.Length > 0)) continue;
            var key = InventoryKey(block.Code);
            if (key.Contains('@')) result.TryAdd(key, block);
        }
        return result;
    }

    // Placed blocks can have different orientation codes or need the inventory's saved attributes.
    internal static IEnumerable<ItemStack> Candidates(ItemStack stack, Lazy<Dictionary<string, Block>> inventoryBlocks)
    {
        if (stack.Block is not { Code: { } code } block || stack.Attributes.Count > 0)
        {
            yield return stack;
            yield break;
        }
        string key = InventoryKey(code);
        var inventory = block;
        if (!(block.CreativeInventoryTabs?.Length > 0 || block.CreativeInventoryStacks?.Length > 0)
            && key.Contains('@') && inventoryBlocks.Value.TryGetValue(key, out var variant))
            inventory = variant;
        foreach (var group in inventory.CreativeInventoryStacks ?? [])
        foreach (var entry in group.Stacks ?? [])
            if (entry.ResolvedItemstack is { Block.Code: { } creativeCode } creative && key == InventoryKey(creativeCode))
                yield return creative.Clone();
        if (inventory != block) yield return new ItemStack(inventory);
        yield return stack;
        foreach (var drop in block.Drops ?? [])
            if (drop.ResolvedItemstack is { Collectible.Code: { } dropCode } dropped && key == InventoryKey(dropCode))
                yield return dropped.Clone();
    }

    private void Resolve(float deltaTime)
    {
        slot = null;
        model = null;
        if (original?.Collectible is { IsMissing: false })
        {
            foreach (var candidate in Candidates(original, inventoryBlocks))
            {
                var testSlot = new DummySlot(candidate);
                try
                {
                    var info = api.Render.GetItemStackRenderInfo(testSlot, EnumItemRenderTarget.Gui, deltaTime);
                    if (info.Transform == null || info.ModelRef is not { Disposed: false, Initialized: true }) continue;
                    slot = testSlot;
                    model = info.ModelRef;
                    return;
                }
                catch (Exception ex)
                {
                    api.Logger.Debug("[buildwright] Cannot prepare material icon {0}: {1}", candidate.Collectible.Code, ex.Message);
                }
            }
        }

        // A missing mod or a block with no GUI mesh should never leave an empty row.
        var atlas = original?.Item == null ? (ITextureAtlasAPI)api.BlockTextureAtlas : api.ItemTextureAtlas;
        int id = (original?.Block?.FirstTextureInventory ?? original?.Item?.FirstTexture)?.Baked?.TextureSubId ?? -1;
        var pos = (id >= 0 && id < atlas.Positions.Length ? atlas.Positions[id] : null) ?? atlas.UnknownTexturePosition;
        textureId = pos.atlasTextureId;
        var quad = QuadMeshUtil.GetQuad();
        quad.SetUv([pos.x1, pos.y1, pos.x2, pos.y1, pos.x2, pos.y2, pos.x1, pos.y2]);
        quad.Rgba = Enumerable.Repeat(byte.MaxValue, 16).ToArray();
        textureQuad = api.Render.UploadMesh(quad);
    }

    internal void Render(ElementBounds bounds, float deltaTime)
    {
        if (textureQuad == null && (slot == null || model?.Disposed == true)) Resolve(deltaTime);
        bounds.CalcWorldBounds();
        double x = bounds.renderX + bounds.OuterWidth / 2;
        double y = bounds.renderY + bounds.OuterHeight / 2;
        api.Render.PushScissor(bounds, stacking: true);
        try
        {
            if (slot != null)
                api.Render.RenderItemstackToGui(slot, x, y, 100, (float)GuiElement.scaled(23), -1, deltaTime, true, false, false);
            else
            {
                float size = (float)GuiElement.scaled(27);
                api.Render.Render2DTexture(textureQuad!, textureId, (float)x - size / 2, (float)y - size / 2, size, size, 100);
            }
        }
        finally { api.Render.PopScissor(); }
    }

    public void Dispose() => textureQuad?.Dispose();
}
