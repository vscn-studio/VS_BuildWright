using Vintagestory.API.Client;
using SkiaSharp;
using System.Runtime.InteropServices;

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
            if (name == "kofi_symbol" && api.Assets.TryGet(new Vintagestory.API.Common.AssetLocation(
                    "buildwright", "textures/icons/kofi_symbol.png")) is { } png)
            {
                using var decoded = SKBitmap.Decode(png.Data) ?? throw new InvalidDataException("Invalid Ko-fi icon PNG");
                using var bgra = decoded.Copy(SKColorType.Bgra8888);
                int sourceWidth = bgra.Width, sourceHeight = bgra.Height;
                byte[] pixels = bgra.GetPixelSpan().ToArray();
                var image = new Cairo.ImageSurface(Cairo.Format.Argb32, sourceWidth, sourceHeight);
                Marshal.Copy(pixels, 0, image.DataPtr, pixels.Length);
                image.MarkDirty();
                icons.CustomIcons[key] = (ctx, x, y, width, height, _) =>
                {
                    float scale = Math.Min(width / (float)sourceWidth, height / (float)sourceHeight);
                    int drawWidth = (int)Math.Round(sourceWidth * scale);
                    int drawHeight = (int)Math.Round(sourceHeight * scale);
                    ctx.Save();
                    ctx.Translate(x + (width - drawWidth) / 2, y + (height - drawHeight) / 2);
                    ctx.Scale(scale, scale);
                    ctx.SetSourceSurface(image, 0, 0);
                    ctx.Paint();
                    ctx.Restore();
                };
                return key;
            }
            var asset = api.Assets.TryGet(new Vintagestory.API.Common.AssetLocation(
                "buildwright", "textures/icons/" + name + ".svg"));
            var draw = icons.SvgIconSource(asset);
            // The native toggle button leaves a wide inset. Fill more of that inset
            // while staying inside its embossed border at every GUI scale.
            icons.CustomIcons[key] = (ctx, x, y, width, height, color) =>
            {
                float extra = Math.Min(width, height) * (name switch
                {
                    "auto-place" or "wireframe-globe" or "kofi_symbol" => .24f,
                    _ => .14f
                });
                draw(ctx, x - (int)(extra / 2), y - (int)(extra / 2), width + extra, height + extra, color);
            };
        }
        return key;
    }
}
