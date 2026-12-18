using Vintagestory.API.Client;

namespace Buildwright.Client;

internal sealed class ChiselNameDialog : GuiDialogGeneric
{
    private readonly Func<string, string?> save;

    internal ChiselNameDialog(ICoreClientAPI api, Func<string, string?> save)
        : base(BuildwrightLang.Get("ui.portfolio.title"), api)
    {
        this.save = save;
        SingleComposer = api.Gui.CreateCompo("buildwright-portfolio-name",
                ElementBounds.Fixed(EnumDialogArea.CenterMiddle, 0, 0, 400, 193))
            .AddShadedDialogBG(ElementBounds.Fill)
            .AddDialogTitleBar(DialogTitle, () => TryClose())
            .AddStaticText(BuildwrightLang.Get("ui.portfolio.name"), BuildwrightUiStyle.BodyFont(),
                ElementBounds.Fixed(18, 39, 364, 24))
            .AddTextInput(ElementBounds.Fixed(18, 66, 364, 32), _ => ClearError(), key: "name")
            .AddDynamicText("", BuildwrightUiStyle.DetailFont().WithColor(GuiStyle.ErrorTextColor),
                ElementBounds.Fixed(18, 104, 364, 40), "error")
            .AddSmallButton(BuildwrightLang.Get("ui.workbench.cancel"), () => TryClose(),
                ElementBounds.Fixed(18, 145, 115, 32))
            .AddSmallButton(BuildwrightLang.Get("ui.editor.save"), Confirm,
                ElementBounds.Fixed(267, 145, 115, 32))
            .Compose(false);
    }

    public override double DrawOrder => 2;
    public override bool CaptureAllInputs() => true;
    public override bool CaptureRawMouse() => true;

    public override void OnGuiOpened()
    {
        base.OnGuiOpened();
        FocusElement(SingleComposer.GetTextInput("name").TabIndex);
    }

    public override void OnKeyDown(KeyEvent args)
    {
        if (args.KeyCode == (int)GlKeys.Enter && SingleComposer.CurrentTabIndexElement is GuiElementTextInput)
        {
            args.Handled = true;
            Confirm();
            return;
        }
        base.OnKeyDown(args);
    }

    private void ClearError() => SingleComposer?.GetDynamicText("error")?.SetNewText("");

    private bool Confirm()
    {
        var input = SingleComposer.GetTextInput("name");
        string name = input.GetText().Trim();
        string? error = name.Length == 0 ? "ui.portfolio.empty" :
            !ChiselPortfolio.ValidName(name) ? "ui.portfolio.invalid" : save(name);
        if (error == null) return TryClose();
        SingleComposer.GetDynamicText("error").SetNewText(BuildwrightLang.Get(error));
        FocusElement(input.TabIndex);
        return true;
    }
}
