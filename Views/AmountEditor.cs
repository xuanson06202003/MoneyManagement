using MoneyManagement.Core;
using static MoneyManagement.Views.Design;

namespace MoneyManagement.Views;

internal sealed class AmountEditor : ContentView
{
    private readonly LocalizedText localization;
    private readonly CurrencyInfo currency;
    private readonly Entry input;
    private AmountUnit unit;

    public AmountEditor(LocalizedText localization, CurrencyInfo currency, string label, decimal? amount, string? help = null)
    {
        this.localization = localization;
        this.currency = currency;
        var (initialValue, initialUnit) = Money.ShortAmount(amount ?? 0m, currency);
        unit = initialUnit;
        input = EditorPage.TextInput(localization[currency.FractionDigits == 0 ? "WholeAmountExample" : "DecimalAmountExample"],
            amount.HasValue ? initialValue.ToString("0.##", localization.Culture) : null, Keyboard.Numeric, 16);
        var title = $"{label} ({currency.Code})";
        SemanticProperties.SetDescription(input, title);

        var content = Stack(5, Copy(title, 14, Ink, true));
        if (currency.SupportsAmountShortcuts)
            AddShortcuts(content);
        else
            content.Add(Card(input, White, 13, new Thickness(9, 2), Line));
        if (help is not null)
            content.Add(Copy(help, 12, Muted));
        Content = content;
    }

    private void AddShortcuts(VerticalStackLayout content)
    {
        var controls = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        var hint = Copy(localization["AmountShortcutsHint"], 12, Muted);
        var buttons = new List<(AmountUnit Unit, Button View, string Label)>();
        AddButton(AmountUnit.Units, "×1", localization["AmountUnitUnits"]);
        AddButton(AmountUnit.Thousands, "K", localization["AmountUnitThousands"]);
        AddButton(AmountUnit.Millions, "M", localization["AmountUnitMillions"]);
        RefreshButtons();
        RefreshHint();
        input.TextChanged += (_, _) => RefreshHint();

        content.Add(Card(Row(input, controls, spacing: 5), White, 13, new Thickness(9, 2), Line));
        content.Add(hint);

        void AddButton(AmountUnit choice, string text, string accessibilityLabel)
        {
            var button = Action(text, () =>
            {
                unit = choice;
                RefreshButtons();
                RefreshHint();
                return Task.CompletedTask;
            }, height: 44);
            button.Padding = new Thickness(8, 0);
            button.MinimumWidthRequest = 44;
            buttons.Add((choice, button, accessibilityLabel));
            controls.Add(button);
        }

        void RefreshButtons()
        {
            foreach (var (choice, button, accessibilityLabel) in buttons)
            {
                var selected = choice == unit;
                button.BackgroundColor = selected ? Purple : Lavender;
                button.TextColor = selected ? White : Purple;
                SemanticProperties.SetDescription(button,
                    selected ? localization.Format("SelectedOption", accessibilityLabel) : accessibilityLabel);
            }
        }

        void RefreshHint() => hint.Text = unit != AmountUnit.Units && TryRead(out var value, allowZero: true)
            ? localization.Format("AmountShortcutValue", Money.Format(value, currency.Code, localization.Culture))
            : localization["AmountShortcutsHint"];
    }

    public bool IsBlank => string.IsNullOrWhiteSpace(input.Text);

    public bool TryRead(out decimal amount, bool allowZero = false) =>
        Money.TryParse(input.Text + Money.UnitSuffix(unit, localization.Culture), currency.Code, out amount, allowZero);
}
