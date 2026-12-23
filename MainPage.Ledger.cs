using MoneyManagement.Core;
using MoneyManagement.Views;
using static MoneyManagement.Views.Design;
using static MoneyManagement.Views.EditorPage;

namespace MoneyManagement;

public partial class MainPage
{
    private Task OpenLedgerAsync(EntryKind kind)
    {
        viewedMonth = Today;
        ledgerFilter = new LedgerFilter(Kind: kind);
        return OpenTab(Tab.Ledger);
    }

    private VerticalStackLayout LedgerView()
    {
        var month = viewedMonth;
        var entries = state.InMonth(month).Where(ledgerFilter.Includes).ToArray();
        var title = Copy(L.Format("MonthHeading", month), 16, Ink, true);
        title.HorizontalTextAlignment = TextAlignment.Center;
        title.VerticalOptions = LayoutOptions.Center;

        var previous = Action("‹", () => ChangeMonth(-1), Lavender, Purple, 44);
        var next = Action("›", () => ChangeMonth(1), Lavender, Purple, 44);
        SemanticProperties.SetDescription(previous, L["PreviousMonth"]);
        SemanticProperties.SetDescription(next, L["NextMonth"]);
        previous.IsEnabled = month.Year > 1900 || month.Month > 1;
        next.IsEnabled = month.Year < Today.Year || (month.Year == Today.Year && month.Month < Today.Month);
        var monthPicker = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 7
        };
        monthPicker.Add(previous);
        monthPicker.Add(title, 1);
        monthPicker.Add(next, 2);

        var filters = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star)],
            ColumnSpacing = 6
        };
        filters.Add(Filter(L["AllEntries"], null));
        filters.Add(Filter(L["Income"], EntryKind.Income), 1);
        filters.Add(Filter(L["Expenses"], EntryKind.Expense), 2);

        var list = Stack(9);
        if (entries.Length == 0)
        {
            var emptyMessage = ledgerFilter.HasDetails ? "NoMatchingEntries" : "NoEntriesThisMonth";
            list.Add(Card(Copy(L[emptyMessage], 14, Muted), stroke: Line));
        }

        foreach (var group in entries.GroupBy(entry => entry.Date))
        {
            list.Add(Caption(group.Key == Today ? L.Upper("Today") : L.Date(group.Key)));
            list.Add(Card(Stack(8, group.Select(EntryRow).ToArray()), stroke: Line));
        }

        var actions = Stack(8);
        var filterButton = Link(L["LedgerFilters"], EditLedgerFiltersAsync);
        if (ledgerFilter.Kind == EntryKind.Income)
            actions.Add(filterButton);
        else
            actions.Add(Row(filterButton, Link(L["SpendingAnalysis"], () => OpenSpendingAnalysisAsync(entries)), "Auto,*", 6));

        if (ledgerFilter.HasDetails)
        {
            var detail = Copy(FilterDetails(), 13, Muted);
            detail.VerticalOptions = LayoutOptions.Center;
            actions.Add(Row(detail, Link(L["ClearFilters"], ClearLedgerFiltersAsync), spacing: 6));
        }

        if (ledgerFilter.Kind is { } kind)
        {
            var totalLabel = L[kind == EntryKind.Income ? "TotalIncome" : "TotalSpending"];
            var tint = kind == EntryKind.Income ? Mint : Rose;
            var foreground = kind == EntryKind.Income ? Green : Red;
            actions.Add(Card(Row(Copy(totalLabel, 14, foreground, true),
                Copy(Amount(entries.Sum(entry => entry.Amount)), 16, foreground, true)), tint, 15, 12));
        }

        return Stack(16, Header(), Row(Heading(L["LedgerHeading"], 29),
            Action("+   " + L["NewEntry"], () => EditEntryAsync(defaultKind: ledgerFilter.Kind ?? EntryKind.Expense))),
            monthPicker, filters, actions, list);
    }

    private Button Filter(string title, EntryKind? kind) =>
        Action(title, () =>
        {
            if (ledgerFilter.Kind != kind)
            {
                ledgerFilter = ledgerFilter with { Kind = kind, Category = null };
                Render();
            }
            return Task.CompletedTask;
        }, ledgerFilter.Kind == kind ? Purple : White, ledgerFilter.Kind == kind ? White : Muted, 44);

    private Task ChangeMonth(int delta)
    {
        viewedMonth = viewedMonth.AddMonths(delta);
        Render();
        return Task.CompletedTask;
    }

    private View EntryRow(LedgerEntry entry)
    {
        var income = entry.Kind == EntryKind.Income;
        var color = income ? Green : Red;
        var title = EntryTitle(entry);
        var description = Stack(2, Copy(title, 15, Ink, true));
        description.VerticalOptions = LayoutOptions.Center;
        if (!string.IsNullOrWhiteSpace(entry.Title))
            description.Add(Copy(CategoryLabel(EntryCategory.KeyFor(entry)), 12, Muted));
        var sign = income ? "+" : "−";
        var value = Copy(sign + ShortAmount(entry.Amount), 14, color, true);
        value.VerticalOptions = LayoutOptions.Center;
        var row = Row(Row(IconTile(income ? "income" : "expense", income ? Mint : Rose, color),
            description, "Auto,*"), value);
        return CanManageLedger
            ? HitRow(row, L.Format("EditEntryAccessibility", title, sign + Amount(entry.Amount)), () => EditEntryAsync(entry))
            : row;
    }

    private string EntryTitle(LedgerEntry entry) =>
        string.IsNullOrWhiteSpace(entry.Title) ? CategoryLabel(EntryCategory.KeyFor(entry)) : entry.Title;

    private Task EditLedgerFiltersAsync()
    {
        var keys = state.InMonth(viewedMonth)
            .Where(entry => ledgerFilter.Kind is null || ledgerFilter.Kind == entry.Kind)
            .Select(EntryCategory.KeyFor)
            .ToList();
        if (ledgerFilter.Category is { } activeCategory)
            keys.Add(activeCategory);

        var categoryKeys = keys.Distinct()
            .OrderBy(key => CategoryLabel(key), StringComparer.Create(L.Culture, ignoreCase: true))
            .ToArray();
        string[] labels = [L["AllCategories"], .. categoryKeys.Select(key => CategoryLabel(key))];
        var category = Choices(labels, Array.IndexOf(categoryKeys, ledgerFilter.Category) + 1);
        var largest = state.InMonth(viewedMonth)
            .Where(entry => ledgerFilter.Kind is null || ledgerFilter.Kind == entry.Kind)
            .Select(entry => entry.Amount).DefaultIfEmpty(0).Max();
        var limit = Math.Max(1, Math.Max(largest, Math.Max(ledgerFilter.Minimum ?? 0, ledgerFilter.Maximum ?? 0)));
        var range = new AmountRangeSlider(limit, ledgerFilter.Minimum, ledgerFilter.Maximum, LedgerCurrency.FractionDigits);
        EditorPage? page = null;
        var minimum = Action("", () => EditRangeBoundAsync(page!, range, lower: true), Lavender, Purple);
        var maximum = Action("", () => EditRangeBoundAsync(page!, range, lower: false), Lavender, Purple);
        void RefreshBounds()
        {
            minimum.Text = Amount(range.Lower);
            maximum.Text = Amount(range.Upper);
            SemanticProperties.SetDescription(minimum, L.Format("AmountBoundAccessibility", L["MinimumAmount"], minimum.Text));
            SemanticProperties.SetDescription(maximum, L.Format("AmountBoundAccessibility", L["MaximumAmount"], maximum.Text));
        }
        range.RangeChanged += (_, _) => RefreshBounds();
        RefreshBounds();

        View[] fields = [Field(L["Category"], category),
            Card(Stack(6, Heading(L["AmountRange"], 19), Copy(L["FilterRangeHint"], 13, Muted),
                range, Row(Stack(3, Caption(L["MinimumAmount"]), minimum),
                    Stack(3, Caption(L["MaximumAmount"]), maximum), "*,*")), stroke: Line)];

        page = new EditorPage(L, L.Upper("LedgerHeading"), L["LedgerFilters"],
            L["ApplyFilters"], async _ =>
            {
                ledgerFilter = ledgerFilter with
                {
                    Category = category.SelectedIndex > 0 ? categoryKeys[category.SelectedIndex - 1] : null,
                    Minimum = range.Lower > 0 ? range.Lower : null,
                    Maximum = range.Upper < limit ? range.Upper : null
                };
                Render();
                await Navigation.PopModalAsync();
            }, fields);
        return Navigation.PushModalAsync(page);
    }

    private async Task EditRangeBoundAsync(Page page, AmountRangeSlider range, bool lower)
    {
        var minimum = lower ? 0 : range.Lower;
        var maximum = lower ? range.Upper : range.Limit;
        var input = await page.DisplayPromptAsync(L[lower ? "MinimumAmount" : "MaximumAmount"],
            L.Format("FilteredAmountRange", Amount(minimum), Amount(maximum)), L["ApplyFilters"], L["Cancel"],
            maxLength: 16, keyboard: Keyboard.Numeric,
            initialValue: Money.Input(lower ? range.Lower : range.Upper, state.Settings.Currency, L.Culture));
        if (input is null)
            return;
        if (!Money.TryParse(input, state.Settings.Currency, out var value, allowZero: true) || !range.TrySetBound(lower, value))
            await page.DisplayAlertAsync(L["AmountRange"], L["FilterAmountInvalid"], L["Close"]);
    }

    private Task ClearLedgerFiltersAsync()
    {
        ledgerFilter = new LedgerFilter(Kind: ledgerFilter.Kind);
        Render();
        return Task.CompletedTask;
    }

    private string FilterDetails()
    {
        var details = new List<string>();
        if (ledgerFilter.Category is { } category)
            details.Add(CategoryLabel(category));

        if (ledgerFilter.Minimum is { } minimum && ledgerFilter.Maximum is { } maximum)
            details.Add(L.Format("FilteredAmountRange", Amount(minimum), Amount(maximum)));
        else if (ledgerFilter.Minimum is { } lowerBound)
            details.Add(L.Format("FilteredMinimum", Amount(lowerBound)));
        else if (ledgerFilter.Maximum is { } upperBound)
            details.Add(L.Format("FilteredMaximum", Amount(upperBound)));

        return string.Join(" · ", details);
    }
}
