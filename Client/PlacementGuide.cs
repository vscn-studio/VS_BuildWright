using Buildwright.Core;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Buildwright.Client;

internal static class PlacementGuide
{
    internal static bool IsCarvingTool(ItemStack? held) =>
        held?.Collectible is ItemChisel || held?.Collectible?.Code?.Domain == "chiseltools" && held.Item != null;

    private static BuildwrightControlHudLine Step(string key, params object[] args) =>
        BuildwrightControlHudLine.Normal(new BuildwrightControlHudSegment(
            BuildwrightLang.Get("ui.placement." + key, args), BuildwrightControlHudColors.Text));

    internal static BuildwrightControlHudSnapshot Unavailable() => new([Step("unavailable")]);

    internal static BuildwrightControlHudSnapshot BlockHint(Block block, string? metal, ItemStack? held, bool automatic)
    {
        var stack = new ItemStack(block);
        if (metal != null) stack.Attributes.SetString("material", metal);
        var name = BuildwrightLang.MaterialName(stack, block.Code.ToString());
        var action = automatic ? "auto" : MaterialIcon.MatchesProjectedStack(held, block.Code, metal) ? "place" : "equip";
        return new([BuildwrightControlHudLine.Title(name), Step(action)]);
    }

    internal static BuildwrightControlHudSnapshot CarvingHint(IWorldAccessor world, ChiselVoxelData carving,
        ChiselPortfolio shape, bool empty, bool chiseled, ItemStack? held, BuildwrightControlHudSnapshot? guide,
        string? exportKey, string? browserKey, string? savedName = null, string? carveKey = null, bool busy = false)
    {
        var lines = new List<BuildwrightControlHudLine>();
        string Material(int id)
        {
            var block = world.GetBlock(id);
            return BuildwrightLang.MaterialName(new ItemStack(block), block.Code.ToString());
        }
        var ids = carving.BlockIds;
        if (!chiseled) lines.Add(BuildwrightControlHudLine.Title(BuildwrightLang.Get(
            empty ? "ui.placement.base" : "ui.placement.check", Material(ids[0]))));
        bool pantograph = carveKey != null && PantographCarving.IsPantograph(held);
        if (pantograph && !empty) lines.Add(busy ? Step("carving") : Step("carve", carveKey!));
        else
        {
            if (carveKey != null && guide == null) lines.Add(Step("equip-pantograph", carveKey));
            if (!pantograph && !chiseled) lines.Add(Step("chisel"));
            else if (!pantograph && guide == null) lines.Add(Step("refine"));
        }
        if (ids.Length > 1)
        {
            var palette = string.Join(" · ", ids.Take(4).Select(Material));
            if (ids.Length > 4) palette += " …";
            lines.Add(Step("palette", palette));
        }
        if (exportKey != null && !pantograph)
        {
            bool loaded = held?.Item?.Code?.Domain == "chiseltools" &&
                held.Attributes.GetBytes("copiedblockvoxels")?.AsSpan().SequenceEqual(shape.Voxels) == true &&
                held.Attributes.GetBytes("copiedmateriallist")?.AsSpan().SequenceEqual(shape.Materials) == true;
            if (!loaded)
            {
                if (savedName == null) lines.Add(Step("export", exportKey));
                else lines.Add(Step(savedName.Any(char.IsWhiteSpace) ? "browse" : "load", browserKey!, savedName));
            }
            else if (chiseled) lines.Add(Step(ids.Length > 1 && held!.Attributes.GetBool("materialpasteok", true)
                ? "paste-all" : "paste"));
        }
        if (guide != null) lines.AddRange(guide.Lines);
        return new(lines, guide?.Map);
    }
}
