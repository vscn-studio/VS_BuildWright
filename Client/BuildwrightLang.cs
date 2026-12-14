using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace Buildwright.Client;

internal static class BuildwrightLang
{
    public static string Get(string key, params object[] args) => Lang.Get("buildwright:" + key, args);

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
