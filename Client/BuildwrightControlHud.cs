using Vintagestory.API.Client;

namespace Buildwright.Client;

/// <summary>Tool help using the same overlay and rich text controls as the tutorial HUD.</summary>
internal sealed class BuildwrightControlHud : HudElement
{
    private const string ComposerKey = "buildwright-control-hud";
    private const int Padding = 6, LineGap = 3, MaxWidth = 560;
    private readonly Func<BuildwrightControlHudSnapshot> snapshotProvider;
    private ChiselFaceMap? renderedMap;
    private string[] renderedLines = [];
    private (int Width, int Height, double Scale) viewport;

    internal int OverlayHeight { get; private set; }
    public override double DrawOrder => 0.19;
    public override bool Focusable => false;
    public override bool ShouldReceiveKeyboardEvents() => false;
    public override bool ShouldReceiveMouseEvents() => false;

    public BuildwrightControlHud(ICoreClientAPI capi, Func<BuildwrightControlHudSnapshot> snapshotProvider) : base(capi)
    {
        this.snapshotProvider = snapshotProvider;
        Refresh();
    }

    public void Refresh()
    {
        var snapshot = snapshotProvider();
        var nextViewport = (capi.Render.FrameWidth, capi.Render.FrameHeight, GuiElement.scaled(1));
        var lines = snapshot.Lines.Select(ToRichText).ToArray();
        if (viewport == nextViewport && renderedMap == snapshot.Map && renderedLines.SequenceEqual(lines)) return;
        viewport = nextViewport;
        renderedMap = snapshot.Map;
        renderedLines = lines;
        Compose(snapshot);
    }

    private void Compose(BuildwrightControlHudSnapshot snapshot)
    {
        int screenWidth = viewport.Width > 0 ? (int)(viewport.Width / viewport.Scale) : 1280;
        int widthLimit = Math.Max(1, Math.Min(MaxWidth, screenWidth));
        double requiredWidth = 0;
        foreach (var line in snapshot.Lines)
        {
            var font = Font(line);
            var text = string.Concat(line.Segments.Select(segment => segment.Text));
            requiredWidth = Math.Max(requiredWidth, font.GetTextExtents(text).XAdvance / viewport.Scale);
        }
        const int mapSize = 96;
        int indent = snapshot.Map != null && screenWidth >= 360 ? mapSize + Padding : 0;
        int width = Math.Min(widthLimit, (int)Math.Ceiling(requiredWidth) + 2 * Padding + 4 + indent);
        int textWidth = Math.Max(1, width - 2 * Padding - indent);
        var heights = snapshot.Lines.Select(line => (int)Math.Ceiling(capi.Gui.Text.GetMultilineTextHeight(
            Font(line), string.Concat(line.Segments.Select(segment => segment.Text)),
            GuiElement.scaled(textWidth)) / viewport.Scale)).ToArray();
        int textHeight = heights.Sum() + Math.Max(0, heights.Length - 1) * LineGap;
        int height = 2 * Padding + Math.Max(textHeight, indent > 0 ? mapSize : 0);
        Composers[ComposerKey]?.Dispose();
        Composers.Remove(ComposerKey);
        OverlayHeight = height;
        var root = ElementBounds.Fixed(EnumDialogArea.RightBottom, 0, 0, width, height);
        var composer = capi.Gui.CreateCompo(ComposerKey, root)
            .AddGameOverlay(ElementBounds.Fill, GuiStyle.DialogLightBgColor);
        if (indent > 0 && snapshot.Map is { } map)
            composer.AddStaticCustomDraw(ElementBounds.Fixed(Padding, (height - mapSize) / 2, mapSize, mapSize),
                (ctx, _, bounds) => DrawMap(ctx, bounds, map));
        int y = (height - textHeight) / 2;
        for (int i = 0; i < snapshot.Lines.Count; i++)
        {
            composer.AddRichtext(renderedLines[i], Font(snapshot.Lines[i]),
                ElementBounds.Fixed(Padding + indent, y, textWidth, heights[i]));
            y += heights[i] + LineGap;
        }
        Composers[ComposerKey] = composer.Compose(false);
    }

    private static void DrawMap(Cairo.Context ctx, ElementBounds bounds, ChiselFaceMap map)
    {
        ctx.Save();
        ctx.Translate(bounds.drawX, bounds.drawY);
        double unit = bounds.OuterWidth / 16;
        ctx.Scale(unit, unit);
        ctx.SetSourceRGBA(.04, .05, .06, .94);
        ctx.Rectangle(0, 0, 16, 16);
        ctx.Fill();
        foreach (var (point, kind) in map.Guide.Surface(map.Face))
        {
            var (x, y) = map.Project(point);
            var rgb = BuildwrightChiselDiffRenderer.Color(kind);
            ctx.SetSourceRGB(rgb.R / 255d, rgb.G / 255d, rgb.B / 255d);
            ctx.Rectangle(x, y, 1, 1);
            ctx.Fill();
        }
        for (int i = 1; i < 16; i++)
        {
            ctx.LineWidth = 1 / unit;
            ctx.SetSourceRGBA(1, 1, 1, i % 4 == 0 ? .45 : .17);
            ctx.MoveTo(i, 0); ctx.LineTo(i, 16);
            ctx.MoveTo(0, i); ctx.LineTo(16, i);
            ctx.Stroke();
        }
        if (map.Suggestion is { } step)
        {
            var (x, y) = map.Project(step.Stroke.Start, step.Size);
            ctx.Rectangle(x, y, step.Size, step.Size);
            ctx.SetSourceRGB(.05, .05, .05);
            ctx.LineWidth = 4 / unit;
            ctx.StrokePreserve();
            ctx.SetSourceRGB(1, 1, 1);
            ctx.LineWidth = 2 / unit;
            ctx.Stroke();
        }
        if (map.Size > 0)
        {
            var (x, y) = map.Project(map.Cursor, map.Size);
            var rgb = DiffMark.Color(map.Mixed ? MarkKind.Mixed : MarkKind.Selected);
            double inset = Math.Min(.3, 1.6 / unit);
            ctx.Rectangle(x + inset, y + inset, map.Size - 2 * inset, map.Size - 2 * inset);
            ctx.SetSourceRGBA(rgb.R / 255d, rgb.G / 255d, rgb.B / 255d, .2);
            ctx.FillPreserve();
            ctx.SetSourceRGB(.04, .07, .05);
            ctx.LineWidth = 3 / unit;
            ctx.StrokePreserve();
            ctx.SetSourceRGB(rgb.R / 255d, rgb.G / 255d, rgb.B / 255d);
            ctx.LineWidth = 1.6 / unit;
            ctx.Stroke();
        }
        ctx.Restore();
    }

    private static CairoFont Font(BuildwrightControlHudLine line) =>
        line.IsTitle ? BuildwrightUiStyle.BodyFont() : BuildwrightUiStyle.DetailFont();

    internal static string ToRichText(BuildwrightControlHudLine line) => string.Concat(line.Segments.Select(segment =>
    {
        string text = System.Security.SecurityElement.Escape(segment.Text) ?? "";
        var color = segment.Color;
        string hex = string.Concat(color.Take(3).Select(channel =>
            ((int)Math.Round(Math.Clamp(channel, 0, 1) * 255)).ToString("X2")));
        return $"<font color=\"#{hex}\">{text}</font>";
    }));
}

internal sealed record BuildwrightControlHudSnapshot(IReadOnlyList<BuildwrightControlHudLine> Lines, ChiselFaceMap? Map = null);

internal sealed record BuildwrightControlHudLine(bool IsTitle, IReadOnlyList<BuildwrightControlHudSegment> Segments)
{
    public static BuildwrightControlHudLine Title(string text) => new(true,
        new[] { new BuildwrightControlHudSegment(text, BuildwrightControlHudColors.Text) });

    public static BuildwrightControlHudLine Normal(params BuildwrightControlHudSegment[] segments) => new(false, segments);
}

internal readonly record struct BuildwrightControlHudSegment(string Text, double[] Color);

internal static class BuildwrightControlHudColors
{
    public static double[] Text => GuiStyle.DialogDefaultTextColor;
    public static double[] Blue => GuiStyle.DialogDefaultTextColor;
    public static double[] Green => GuiStyle.SuccessTextColor;
    public static double[] Red => GuiStyle.ErrorTextColor;
}
