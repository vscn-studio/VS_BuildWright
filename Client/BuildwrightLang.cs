using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace Buildwright.Client;

internal static class BuildwrightLang
{
    public static string Get(string key, params object[] args) => Lang.Get("buildwright:" + key, args);

    public static string MaterialName(ItemStack? stack, string fallback)
    {
        if (stack?.Collectible?.Code is not { } code) return fallback;
        var name = stack.GetName();
        if (!name.StartsWith(code.Domain + (stack.Block != null ? ":block-" : ":item-"), StringComparison.Ordinal))
            return name;

        // Look up the inventory variant without picking a block from the live world.
        var parts = code.Path.Split('-');
        if (code.Domain == "vsroofing" && parts is ["roof", var type, var side] &&
            type is "bare" or "filled" && side is "east" or "west" or "north" or "south")
            return Get("ui.materials.roof-" + type, Get("ui.workbench.direction." + side));
        if (stack.Block is BlockLantern && parts is ["lantern", "large" or "small", _])
            return Get("ui.materials.lantern-" + parts[1]);

        var inventoryPath = parts switch
        {
            ["log", "grown", var wood, _] when code.Domain == "game" => $"log-placed-{wood}-ud",
            [_, .., _, "free" or "snow"] when stack.Block is BlockFence =>
                string.Join('-', parts[..^2]) + "-ew-free",
            ["oillampceilingfix" or "oillampwallfix", var color, ..] when code.Domain == "game" =>
                $"oillamp-{color}-up",
            ["realisticwater", var flow, var level, ..] when code.Domain == "game" =>
                $"water-{flow}-{level}",
            _ => null
        };
        if (inventoryPath != null && Lang.GetMatchingIfExists($"{code.Domain}:block-{inventoryPath}") is { Length: > 0 } translated)
            return translated;
        return Lang.GetNamePlaceHolder(code);
    }

    private static string? lastError;
    private static long lastErrorMs;

    public static void ShowBuildwrightError(this ICoreClientAPI api, string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        var now = api.ElapsedMilliseconds;
        if (message == lastError && now - lastErrorMs is >= 0 and < 2500) return;
        lastError = message;
        lastErrorMs = now;
        var brief = BriefError(message);
        if (brief != message) api.Logger.Warning("[buildwright] {0}", message);
        api.TriggerIngameError(typeof(BuildwrightLang), "buildwright-error",
            System.Security.SecurityElement.Escape(brief));
    }

    internal static string BriefError(string message)
    {
        int end = message.IndexOfAny(['\r', '\n']);
        var line = (end < 0 ? message : message[..end]).Trim();
        int width = 0;
        for (int i = 0; i < line.Length; i++)
        {
            width += line[i] < 128 ? 1 : 2;
            if (width > 64)
            {
                if (char.IsLowSurrogate(line[i])) i--;
                return line[..i] + "…";
            }
        }
        return line;
    }
}
