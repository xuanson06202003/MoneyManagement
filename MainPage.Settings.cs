using MoneyManagement.Core;
using MoneyManagement.Services;
using static MoneyManagement.Views.Design;

namespace MoneyManagement;

public partial class MainPage
{
    private static readonly (AppLanguage Language, string Label)[] LanguageOptions =
    [
        (AppLanguage.Vietnamese, "Tiếng Việt"),
        (AppLanguage.English, "English"),
        (AppLanguage.Korean, "한국어"),
        (AppLanguage.Japanese, "日本語"),
        (AppLanguage.ChineseSimplified, "简体中文")
    ];

    private VerticalStackLayout SettingsView()
    {
        var config = state.Settings;
        var languageTitle = L["Language"];
        var currentLanguage = LanguageOptions.FirstOrDefault(option => option.Language == DisplayLanguage).Label
            ?? LanguageOptions[0].Label;
        var current = Copy(currentLanguage, 14, Muted);
        current.VerticalOptions = LayoutOptions.Center;
        var chevron = Copy("›", 20, Purple);
        chevron.VerticalOptions = LayoutOptions.Center;
        var languageRow = Row(Heading(languageTitle, 19), Row(current, chevron, "Auto,Auto", 6));
        var language = HitRow(Card(languageRow, stroke: Line), $"{languageTitle}, {currentLanguage}", ChooseLanguageAsync);
        var currency = Stack(4, Heading(L["Currency"], 19), Copy(LedgerCurrency.Label, 15, Ink, true));
        if (state.HasMoneyData)
            currency.Add(Copy(L["CurrencyLocked"], 13, Muted));

        var currencyCard = Card(state.HasMoneyData || !CanManageLedger ? currency : Row(currency, Link(L["Choose"], ChooseCurrencyAsync)),
            stroke: Line);
        var budgetSummary = config.MonthlyLimit is decimal limit ? L.Format("AmountPerMonth", Amount(limit)) : L["NoLimit"];
        var budget = Card(Stack(8, Row(Stack(4, Heading(L["Budget"], 19), Copy(budgetSummary, 14, Muted)),
            Link(config.MonthlyLimit.HasValue ? L["Edit"] : L["Set"], EditBudgetAsync)),
            Copy(BudgetReminderText(), 13, Muted)), stroke: Line);

        var settings = Stack(15, Header(), Heading(L["Settings"], 30), language, currencyCard);
        if (CanManageLedger)
        {
            settings.Add(budget);
            settings.Add(SavingsGoalCard());
        }
        if (syncApi is not null)
            settings.Insert(3, SyncAccountCard());
        return settings;
    }

    private async Task ChooseLanguageAsync()
    {
        var options = LanguageOptions.Select(option => option.Language == DisplayLanguage
            ? L.Format("SelectedOption", option.Label) : option.Label).ToArray();
        var choice = await DisplayActionSheetAsync(L["Language"], L["Close"], null, options);
        var index = Array.IndexOf(options, choice);
        if (index < 0 || DisplayLanguage == LanguageOptions[index].Language)
            return;

        if (!CanManageLedger)
        {
            Preferences.Default.Set("money.household.language", (int)LanguageOptions[index].Language);
            Render();
            return;
        }

        if (!Save(state with { Settings = state.Settings with { Language = LanguageOptions[index].Language } }))
        {
            await ShowSaveErrorAsync();
            return;
        }

        await UpdateBudgetReminderAsync(requestPermission: false);
    }

    private string BudgetReminderText()
    {
        var config = state.Settings;
        if (!config.BudgetReminder)
            return L["DailyReminderOff"];

        return budgetStatus switch
        {
            ReminderStatus.PermissionRequired => L["NotificationsDisabled"],
            ReminderStatus.Unavailable => L["RemindersUnavailable"],
            ReminderStatus.Scheduled => L.Format("ReminderScheduled", config.BudgetTime),
            _ => L["ReminderChecking"]
        };
    }

    private async Task UpdateBudgetReminderAsync(bool requestPermission)
    {
        ReminderStatus status;
        await reminderRefresh.WaitAsync();
        try
        {
            status = await DeviceServices.SyncBudgetReminderAsync(
                CanManageLedger ? state.Settings : new Settings { Language = DisplayLanguage }, requestPermission);
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine(error);
            status = ReminderStatus.Unavailable;
        }
        finally
        {
            reminderRefresh.Release();
        }

        budgetStatus = status;

        if (selected == Tab.Settings)
            Render();

        if (requestPermission && status == ReminderStatus.PermissionRequired &&
            await DisplayAlertAsync(L["EnableNotifications"], L["EnableNotificationsHint"], L["OpenSettings"], L["Close"]))
            AppInfo.ShowSettingsUI();
        if (requestPermission && status == ReminderStatus.Unavailable)
            await DisplayAlertAsync(L["ScheduleFailed"], L["ScheduleFailedHint"], L["Close"]);
    }
}
