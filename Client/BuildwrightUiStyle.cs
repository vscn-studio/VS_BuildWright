using Vintagestory.API.Client;

namespace Buildwright.Client;

internal static class BuildwrightUiStyle
{
    public static CairoFont HudFont() => CairoFont.WhiteSmallText();
    public static CairoFont SectionFont() => CairoFont.WhiteSmallishText();
    public static CairoFont BodyFont() => CairoFont.WhiteSmallText();
    public static CairoFont DetailFont() => CairoFont.WhiteDetailText();

    public static string Icon(ICoreClientAPI api, string name)
    {
        var icons = api.Gui.Icons;
        string key = "buildwright-" + name;
        if (!icons.CustomIcons.ContainsKey(key))
        {
            var draw = icons.SvgIconSource(new Vintagestory.API.Common.AssetLocation(
                "buildwright", "textures/icons/" + name + ".svg"));
            // The native toggle button leaves a wide inset. Fill more of that inset
            // while staying inside its embossed border at every GUI scale.
            icons.CustomIcons[key] = (ctx, x, y, width, height, color) =>
            {
                float extra = Math.Min(width, height) * (name switch
                {
                    "auto-place" or "wireframe-globe" or "afdian" => .24f,
                    _ => .14f
                });
                draw(ctx, x - (int)(extra / 2), y - (int)(extra / 2), width + extra, height + extra, color);
            };
        }
        return key;
    }
}
