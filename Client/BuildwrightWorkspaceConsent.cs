using Vintagestory.API.Client;

namespace Buildwright.Client;

internal sealed partial class BuildwrightWorkspaceDialog
{
    private sealed record CommunityNotice(Action Proceed);
    private CommunityNotice? communityNotice;
    private bool communityAllowed;

    private void ResetCommunityAccess()
    {
        communityNotice = null;
        communityAllowed = false;
        // The workbench normally restores its last page, which would start a catalog request.
        if (Page == BuildwrightWorkspacePage.Community) Page = BuildwrightWorkspacePage.Library;
    }

    private void RequestCommunityAccess(Action proceed)
    {
        if (Confirming) return;
        if (communityAllowed) proceed();
        else
        {
            communityNotice = new(proceed);
            dirty = true;
        }
    }

    private void FinishCommunityNotice(bool accept)
    {
        if (communityNotice is not { } notice) return;
        communityNotice = null;
        dirty = true;
        if (!accept) return;
        communityAllowed = true;
        notice.Proceed();
    }

    private void ComposeCommunityNotice()
    {
        string Text(string key) => L("ui.community.consent-" + key);
        int screenWidth = (int)(viewport.Width / viewport.Scale);
        int w = Math.Clamp(screenWidth - 32, 280, 560);
        int textWidth = w - 44;
        var titleFont = CairoFont.WhiteMediumText().WithFontSize(21);
        var addressFont = CairoFont.WhiteSmallText().WithFontSize(15);
        var sectionFont = CairoFont.WhiteSmallishText().WithFontSize(15).WithColor(GuiStyle.WarningTextColor);
        var bodyFont = CairoFont.WhiteSmallText().WithFontSize(14)
            .WithLineHeightMultiplier(1.15);
        var content = new List<(string Text, CairoFont Font, int Y, int Height, int X, int Width)>();
        int y = 22;
        int Measure(string text, CairoFont font, int width) =>
            (int)Math.Ceiling(capi.Gui.Text.GetMultilineTextHeight(font, text, GuiElement.scaled(width)) / viewport.Scale) + 5;
        void TextBlock(string text, CairoFont font, int x, int width, int gap)
        {
            int height = Measure(text, font, width);
            content.Add((text, font, y, height, x, width));
            y += height + gap;
        }
        TextBlock(Text("title"), titleFont, 22, textWidth, 5);
        TextBlock(CommunityCatalog.Site, addressFont, 22, textWidth, 18);

        void Section(string heading, string body)
        {
            int top = y;
            y += 10;
            TextBlock(heading, sectionFont, 36, textWidth - 14, 5);
            TextBlock(body, bodyFont, 36, textWidth - 14, 12);
            int bottom = y - 7;
            content.Add(("", bodyFont, top, bottom - top, 22, textWidth));
        }
        Section(Text("network-title"), Text("network"));
        Section(Text("rights-title"), Text("rights"));

        bool narrow = w < 408;
        int panelHeight = y + (narrow ? 96 : 58);
        var c = Panel("community-consent", EnumDialogArea.CenterMiddle, 0, 0, w, panelHeight);
        foreach (var line in content.Where(line => line.Text.Length == 0))
            c.AddInset(ElementBounds.Fixed(line.X, line.Y, line.Width, line.Height), 3, .5f);
        foreach (var line in content.Where(line => line.Text.Length > 0))
        {
            c.AddStaticText(line.Text, line.Font, ElementBounds.Fixed(line.X, line.Y, line.Width, line.Height));
        }
        int buttonY = panelHeight - (narrow ? 86 : 50);
        Button(c, buttonY, 22, narrow ? w - 44 : 116, W("cancel"), () => FinishCommunityNotice(false));
        Button(c, buttonY + (narrow ? 40 : 0), narrow ? 22 : w - 218, narrow ? w - 44 : 196,
            Text("allow"), () => FinishCommunityNotice(true));
        SingleComposer = c.Compose(false);
    }
}
