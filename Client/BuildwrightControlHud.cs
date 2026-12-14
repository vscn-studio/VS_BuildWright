using Vintagestory.API.Client;

namespace Buildwright.Client;

/// <summary>Tool help using the same overlay and rich text controls as the tutorial HUD.</summary>
internal sealed class BuildwrightControlHud : HudElement
{
    private const string ComposerKey = "buildwright-control-hud";
    private const int Padding = 6, LineGap = 3, MaxWidth = 560;
    private readonly Func<BuildwrightControlHudSnapshot> snapshotProvider;
    private string[] renderedLines = [];
    private (int Width, int Height, double Scale) viewport;

    public override double DrawOrder => 0.19;
    public override bool Focusable => false;
    public override bool ShouldReceiveKeyboardEvents() => false;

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
        if (viewport == nextViewport && renderedLines.SequenceEqual(lines)) return;
        viewport = nextViewport;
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
        int width = Math.Min(widthLimit, (int)Math.Ceiling(requiredWidth) + 2 * Padding + 4);
        int textWidth = Math.Max(1, width - 2 * Padding);
        var heights = snapshot.Lines.Select(line => (int)Math.Ceiling(capi.Gui.Text.GetMultilineTextHeight(
            Font(line), string.Concat(line.Segments.Select(segment => segment.Text)),
            GuiElement.scaled(textWidth)) / viewport.Scale)).ToArray();
        int height = 2 * Padding + heights.Sum() + Math.Max(0, heights.Length - 1) * LineGap;
        Composers[ComposerKey]?.Dispose();
        Composers.Remove(ComposerKey);
        var root = ElementBounds.Fixed(EnumDialogArea.RightBottom, 0, 0, width, height);
        var composer = capi.Gui.CreateCompo(ComposerKey, root)
            .AddGameOverlay(ElementBounds.Fill, GuiStyle.DialogLightBgColor);
        int y = Padding;
        for (int i = 0; i < snapshot.Lines.Count; i++)
        {
            composer.AddRichtext(renderedLines[i], Font(snapshot.Lines[i]),
                ElementBounds.Fixed(Padding, y, textWidth, heights[i]));
            y += heights[i] + LineGap;
        }
        Composers[ComposerKey] = composer.Compose(false);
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

internal sealed record BuildwrightControlHudSnapshot(IReadOnlyList<BuildwrightControlHudLine> Lines);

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
