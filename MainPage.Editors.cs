using MoneyManagement.Core;
using MoneyManagement.Views;
using static MoneyManagement.Views.Design;
using static MoneyManagement.Views.EditorPage;

namespace MoneyManagement;

public partial class MainPage
{
    private CurrencyInfo LedgerCurrency => Money.GetCurrency(state.Settings.Currency);

    private Task EditEntryAsync(LedgerEntry? existing = null, EntryKind defaultKind = EntryKind.Expense)
    {
        if (!CanManageLedger && (existing is not null || syncLedger?.SyncedState is null))
            return DisplayAlertAsync(L["SyncAccount"], L["SyncPending"], L["Close"]);

        var linked = existing?.BillId is not null;
        var kind = existing?.Kind ?? defaultKind;
        var title = TextInput(L["EntryExample"], existing?.Title);
        var amount = AmountInput(existing?.Amount);
        var day = DateInput(L, existing?.Date ?? Today, false);

        var categories = new Dictionary<EntryKind, EntryCategory[]>
        {
            [EntryKind.Expense] = TransactionCategories(EntryKind.Expense, linked),
            [EntryKind.Income] = TransactionCategories(EntryKind.Income, linked)
        };
        var selectedCategories = new Dictionary<EntryKind, int>();
        if (existing is not null)
        {
            var storedIndex = Array.FindIndex(categories[kind], item => item.Matches(existing.Category));
            if (storedIndex < 0)
            {
                storedIndex = categories[kind].Length;
                categories[kind] = [.. categories[kind], new EntryCategory(existing.Category, existing.Category)];
            }
            selectedCategories[kind] = storedIndex;
        }

        var category = Choices(CategoryNames(), selectedCategories.GetValueOrDefault(kind));
        var income = CreateButton(L["EntryIncome"], height: 44);
        var expense = CreateButton(L["EntryExpense"], height: 44);
        var foodIndex = Array.FindIndex(categories[EntryKind.Expense], item => item.Key == EntryCategory.FoodKey);
        var groceriesIndex = Array.FindIndex(categories[EntryKind.Expense], item => item.Key == EntryCategory.GroceriesKey);
        var food = CreateButton(CategoryLabel(EntryCategory.FoodKey), height: 44);
        var groceries = CreateButton(CategoryLabel(EntryCategory.GroceriesKey), height: 44);
        var shortcuts = Row(food, groceries, "*,*", 6);
        income.Clicked += (_, _) => ChooseKind(EntryKind.Income);
        expense.Clicked += (_, _) => ChooseKind(EntryKind.Expense);
        food.Clicked += (_, _) => category.SelectedIndex = foodIndex;
        groceries.Clicked += (_, _) => category.SelectedIndex = groceriesIndex;
        category.SelectedIndexChanged += (_, _) => RefreshCategories();
        RefreshChoices();

        var fields = new List<View>();
        if (!linked)
            fields.Add(Row(income, expense, "*,*", 6));
        fields.Add(Field(L["EntryName"], title));
        fields.Add(amount);
        fields.Add(Stack(6, Field(L["Category"], category), shortcuts));
        fields.Add(Field(L["EntryDate"], day));
        if (existing?.BillDue is DateOnly due)
            fields.Add(Copy(L.Format("LinkedBillEntry", due), 13, Muted));

        return Navigation.PushModalAsync(new EditorPage(L, L.Upper("LedgerHeading"), existing is null ? L["AddEntry"] : L["EditEntry"],
            L["SaveEntry"], async editor =>
            {
                var index = category.SelectedIndex;
                if (!amount.TryRead(out var value) || day.Date is not DateTime date ||
                    index < 0 || index >= categories[kind].Length)
                {
                    editor.ShowError(L["EntryInvalid"]);
                    return;
                }

                var categoryKey = categories[kind][index].Key;
                var name = string.IsNullOrWhiteSpace(title.Text) ? null : title.Text.Trim();
                var entry = new LedgerEntry(existing?.Id ?? Guid.NewGuid(), name, value,
                    DateOnly.FromDateTime(date), kind, categoryKey, existing?.BillId, existing?.BillDue);
                if (selected == Tab.Ledger)
                    viewedMonth = entry.Date;
                await SaveEditorAsync(editor, state.SaveEntry(entry));
            }, fields, existing is null ? null : () => DeleteEntryAsync(existing)));

        string[] CategoryNames() => categories[kind].Select(item => CategoryLabel(item.Key)).ToArray();

        void ChooseKind(EntryKind choice)
        {
            if (choice == kind)
                return;

            selectedCategories[kind] = category.SelectedIndex;
            kind = choice;
            category.ItemsSource = CategoryNames();
            category.SelectedIndex = selectedCategories.GetValueOrDefault(kind);
            RefreshChoices();
        }

        void RefreshChoices()
        {
            MarkSelected(income, kind == EntryKind.Income);
            MarkSelected(expense, kind == EntryKind.Expense);
            RefreshCategories();
        }

        void RefreshCategories()
        {
            shortcuts.IsVisible = kind == EntryKind.Expense;
            MarkSelected(food, category.SelectedIndex == foodIndex);
            MarkSelected(groceries, category.SelectedIndex == groceriesIndex);
        }

        void MarkSelected(Button button, bool active)
        {
            button.BackgroundColor = active ? Purple : Lavender;
            button.TextColor = active ? White : Purple;
            SemanticProperties.SetDescription(button, active ? L.Format("SelectedOption", button.Text) : button.Text);
        }
    }

    private EntryCategory[] TransactionCategories(EntryKind kind, bool linked)
    {
        var standard = EntryCategory.Choices(kind, linked);
        if (kind == EntryKind.Income || state.Settings.SpendingGroups is null)
            return standard;

        return [.. standard, .. state.Settings.SpendingGroups.SelectMany(group => group.Categories)
            .Where(category => category.Name is not null)
            .Select(category => new EntryCategory(category.Key, category.Name!))];
    }

    private async Task DeleteEntryAsync(LedgerEntry entry)
    {
        var editor = Navigation.ModalStack.LastOrDefault() as EditorPage;
        if (editor is null)
            return;

        var description = L.Format(entry.BillId is null ? "DeleteEntryPrompt" : "DeleteBillEntryPrompt", EntryTitle(entry));
        if (await editor.DisplayAlertAsync(L["DeleteEntry"], description, L["Delete"], L["Keep"]))
            await SaveEditorAsync(editor, state with { Entries = state.Entries.Where(item => item.Id != entry.Id).ToArray() });
    }

    private Task EditBillAsync(Bill? existing = null, DateOnly? nextDue = null)
    {
        var name = TextInput(L["BillExample"], existing?.Title);
        var amount = AmountInput(existing?.Amount);
        var due = DateInput(L, nextDue ?? Today, true);
        var cadence = Choices([L["Weekly"], L["Monthly"], L["Yearly"], L["CustomDays"]],
            (int)(existing?.Cadence ?? Cadence.Monthly));
        var days = TextInput(L["DaysExample"], (existing?.IntervalDays ?? 10).ToString(L.Culture), Keyboard.Numeric, 3);
        var interval = Field(L["DaysBetweenBills"], days, L["DaysHint"]);
        interval.IsVisible = cadence.SelectedIndex == (int)Cadence.EveryFewDays;
        cadence.SelectedIndexChanged += (_, _) => interval.IsVisible = cadence.SelectedIndex == (int)Cadence.EveryFewDays;

        var expenseCategories = TransactionCategories(EntryKind.Expense, linked: true);
        var storedCategory = existing?.Category ?? EntryCategory.BillKey;
        var storedIndex = Array.FindIndex(expenseCategories, item => item.Matches(storedCategory));
        var categoryLabels = expenseCategories.Select(item => CategoryLabel(item.Key)).ToArray();
        if (storedIndex < 0)
        {
            storedIndex = categoryLabels.Length;
            categoryLabels = [.. categoryLabels, CategoryLabel(storedCategory)];
        }
        var category = Choices(categoryLabels, storedIndex);

        View[] fields = [Field(L["BillName"], name), amount, Field(L["Category"], category),
            Field(existing is null ? L["FirstDueDate"] : L["NextDueDate"], due),
            Field(L["Repeat"], cadence), interval];

        return Navigation.PushModalAsync(new EditorPage(L, L.Upper("BillSchedule"), existing is null ? L["AddBill"] : L["EditBill"],
            L["SaveBill"], async editor =>
            {
                if (string.IsNullOrWhiteSpace(name.Text) || !amount.TryRead(out var value) || due.Date is not DateTime date)
                {
                    editor.ShowError(L["BillInvalid"]);
                    return;
                }

                var cycle = (Cadence)cadence.SelectedIndex;
                var intervalDays = 0;
                if (cycle == Cadence.EveryFewDays && (!int.TryParse(days.Text, out intervalDays) || intervalDays is < 1 or > 365))
                {
                    editor.ShowError(L["DaysInvalid"]);
                    return;
                }

                var chosen = DateOnly.FromDateTime(date);
                var first = existing is not null && chosen == nextDue && cycle == existing.Cadence &&
                    intervalDays == existing.IntervalDays ? existing.FirstDue : chosen;
                var categoryKey = category.SelectedIndex >= 0 && category.SelectedIndex < expenseCategories.Length
                    ? expenseCategories[category.SelectedIndex].Key : storedCategory;
                var bill = new Bill(existing?.Id ?? Guid.NewGuid(), name.Text.Trim(), value, first, cycle, intervalDays, categoryKey);
                await SaveEditorAsync(editor, state.SaveBill(bill));
            }, fields, existing is null ? null : () => DeleteBillAsync(existing)));
    }

    private async Task BillActionsAsync(Bill bill, DateOnly due)
    {
        var choice = await DisplayActionSheetAsync($"{bill.Title} · {L.Date(due)}", L["Close"], null,
            L["MarkPaid"], L["SkipOccurrence"], L["EditBill"]);
        if (choice == L["EditBill"])
        {
            await EditBillAsync(bill, due);
            return;
        }

        var paid = choice == L["MarkPaid"];
        if (!paid && choice != L["SkipOccurrence"])
            return;

        var confirm = paid
            ? L.Format("ConfirmPaid", Amount(bill.Amount))
            : L.Format("ConfirmSkip", due);
        if (!await DisplayAlertAsync(bill.Title, confirm, paid ? L["RecordPayment"] : L["ConfirmSkipButton"], L["Cancel"]))
            return;

        var next = state.CloseBill(bill.Id, due, Today, paid);
        if (!ReferenceEquals(next, state) && !Save(next))
            await ShowSaveErrorAsync();
    }

    private async Task DeleteBillAsync(Bill bill)
    {
        var editor = Navigation.ModalStack.LastOrDefault() as EditorPage;
        if (editor is null)
            return;

        if (await editor.DisplayAlertAsync(L["DeleteBill"], L.Format("DeleteBillPrompt", bill.Title), L["Delete"], L["Keep"]))
        {
            await SaveEditorAsync(editor, state with
            {
                Bills = state.Bills.Where(item => item.Id != bill.Id).ToArray(),
                Skips = state.Skips.Where(item => item.BillId != bill.Id).ToArray()
            });
        }
    }

    private Task EditBudgetAsync()
    {
        var current = state.Settings;
        var input = AmountInput(current.MonthlyLimit, L["MonthlySpendingLimit"]);
        var reminder = new Switch { IsToggled = current.MonthlyLimit is null || current.BudgetReminder, OnColor = Purple };
        var time = CreateTimePicker(current.BudgetTime);
        var timeField = Field(L["ReminderTime"], time);
        timeField.IsVisible = reminder.IsToggled;
        reminder.Toggled += (_, args) => timeField.IsVisible = args.Value;
        View[] fields = [input,
            SwitchField(L["DailyBudgetReminder"], reminder), timeField];

        return Navigation.PushModalAsync(new EditorPage(L, L.Upper("Budget"), L["SetMonthlyLimit"], L["SaveLimit"], async editor =>
        {
            if (!input.TryRead(out var limit))
            {
                editor.ShowError(L["LimitInvalid"]);
                return;
            }

            var updated = state.Settings with
            {
                MonthlyLimit = limit, BudgetReminder = reminder.IsToggled,
                BudgetTime = TimeOnly.FromTimeSpan(time.Time ?? current.BudgetTime.ToTimeSpan())
            };
            if (await SaveEditorAsync(editor, state with { Settings = updated }))
                await UpdateBudgetReminderAsync(requestPermission: true);
        }, fields, current.MonthlyLimit is null ? null : RemoveBudgetAsync));
    }

    private async Task RemoveBudgetAsync()
    {
        var editor = Navigation.ModalStack.LastOrDefault() as EditorPage;
        if (editor is null || !await editor.DisplayAlertAsync(L["DeleteLimit"], L["DeleteLimitPrompt"],
                L["Delete"], L["Keep"]))
            return;

        var updated = state.Settings with { MonthlyLimit = null, BudgetReminder = false };
        if (await SaveEditorAsync(editor, state with { Settings = updated }))
            await UpdateBudgetReminderAsync(requestPermission: false);
    }

    private async Task ChooseCurrencyAsync()
    {
        var options = Money.SupportedCurrencies.Select(currency => $"{currency.Label} · {L[$"CurrencyName{currency.Code}"]}").ToArray();
        var choice = await DisplayActionSheetAsync(L["Currency"], L["Close"], null, options);
        var index = Array.IndexOf(options, choice);
        if (index >= 0 && !state.HasMoneyData &&
            !Save(state with { Settings = state.Settings with { Currency = Money.SupportedCurrencies[index].Code } }))
            await ShowSaveErrorAsync();
    }

    private async Task<bool> SaveEditorAsync(EditorPage editor, FinanceState updated)
    {
        if (!Save(updated))
        {
            editor.ShowError($"{L["SaveErrorTitle"]}. {L["SaveErrorHint"]}");
            return false;
        }

        await Navigation.PopModalAsync();
        return true;
    }

    private AmountEditor AmountInput(decimal? amount, string? label = null, string? help = null) =>
        new(L, LedgerCurrency, label ?? L["Amount"], amount, help);

    private TimePicker CreateTimePicker(TimeOnly time) => new()
    {
        Time = time.ToTimeSpan(), TextColor = Ink, Format = L.Culture.DateTimeFormat.ShortTimePattern, HeightRequest = 46
    };

    private static View SwitchField(string text, Switch toggle)
    {
        var label = Copy(text, 14, Ink, true);
        label.VerticalOptions = LayoutOptions.Center;
        SemanticProperties.SetDescription(toggle, text);
        return Card(Row(label, toggle), White, 13, new Thickness(12, 3), Line);
    }

    private Task ShowSaveErrorAsync() =>
        DisplayAlertAsync(L["SaveErrorTitle"], L["SaveErrorHint"], L["Close"]);
}
