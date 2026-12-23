using System.Text.Json;
using MoneyManagement.Core;
using MoneyManagement.Services;
using MoneyManagement.Views;
using static MoneyManagement.Views.Design;

namespace MoneyManagement;

public partial class MainPage : ContentPage
{
    private enum Tab { Overview, Ledger, Bills, Settings }
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private readonly FinanceStore store = new(FileSystem.AppDataDirectory);
    private readonly ScrollView scroll;
    private readonly Grid toolbar;
    private VerticalStackLayout? currentPage;
    private FinanceState state = new();
    private LocalizedText L => LocalizedText.For(DisplayLanguage);
    private Tab selected;
    private DateOnly viewedMonth = Today;
    private DateOnly lastRendered;
    private LedgerFilter ledgerFilter = new();
    private readonly SemaphoreSlim reminderRefresh = new(1, 1);
    private bool loadFailed;
    private bool checkedForLegacyLedger;
    private bool restoringLedger;
    private ReminderStatus? budgetStatus;

    public MainPage()
    {
        InitializeComponent();
        NavigationPage.SetHasNavigationBar(this, false);
        Loaded += (_, _) => Connectivity.Current.ConnectivityChanged += OnConnectivityChanged;
        Unloaded += (_, _) => Connectivity.Current.ConnectivityChanged -= OnConnectivityChanged;

        try { state = store.Load(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            loadFailed = true;
        }

        scroll = new ScrollView { VerticalScrollBarVisibility = ScrollBarVisibility.Never };
        scroll.SizeChanged += (_, _) => SizePage();
        toolbar = new Grid
        {
            ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)
            ],
            ColumnSpacing = 3, Padding = new Thickness(12, 6, 12, 7),
            HorizontalOptions = LayoutOptions.Center, MaximumWidthRequest = 620
        };

        var footer = new Border
        {
            Stroke = Line, StrokeThickness = 1, BackgroundColor = White, Content = toolbar,
            HorizontalOptions = LayoutOptions.Fill
        };
        var root = new Grid
        {
            RowDefinitions = [new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto)]
        };
        root.SizeChanged += (_, _) =>
        {
            if (root.Width > 0)
                toolbar.WidthRequest = Math.Min(620, root.Width - 2);
        };
        root.Add(scroll);
        root.Add(footer, 0, 1);
        Content = root;
        Render();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (checkedForLegacyLedger)
            return;

        checkedForLegacyLedger = true;
        restoringLedger = true;
        var changedLedger = false;
        try
        {
            var restored = await store.RestoreAccountLedgerAsync(
                key => Preferences.Default.ContainsKey(key) ? SecureStorage.Default.GetAsync(key) : Task.FromResult<string?>(null),
                ForgetLegacySession);
            if (restored is not null)
            {
                SelectLedger(restored);
                changedLedger = true;
            }

            changedLedger |= await RestoreSyncAccountAsync();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
            System.Security.Cryptography.CryptographicException or InvalidOperationException or NotSupportedException)
        {
            System.Diagnostics.Debug.WriteLine(error.GetType().Name);
        }
        finally
        {
            restoringLedger = false;
            QueueCloudBackup(pull: true);
        }

        if (!changedLedger)
            return;

        Render();
        await UpdateBudgetReminderAsync(requestPermission: false);
    }

    private static void ForgetLegacySession(string key)
    {
        try
        {
            SecureStorage.Default.Remove(key);
            Preferences.Default.Remove(key);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            System.Security.Cryptography.CryptographicException or InvalidOperationException or NotSupportedException)
        {
            System.Diagnostics.Debug.WriteLine(error.GetType().Name);
        }
    }

    internal async void OnAppActivated()
    {
        StartHouseholdRefresh();
        if (lastRendered != Today)
            Render();

        await UpdateBudgetReminderAsync(requestPermission: false);
    }

    private Task OpenTab(Tab tab)
    {
        if (tab == Tab.Ledger && selected != Tab.Ledger)
            viewedMonth = Today;
        selected = tab;
        Render();
        return scroll.ScrollToAsync(0, 0, false);
    }

    private void Render()
    {
        Title = L["AppName"];
        lastRendered = Today;
        toolbar.Children.Clear();
        AddTab(Tab.Overview, L["TabOverview"], "home", 0);
        AddTab(Tab.Ledger, L["TabLedger"], "ledger", 1);
        AddTab(Tab.Bills, L["TabBills"], "bill", 2);
        AddTab(Tab.Settings, L["Settings"], "settings", 3);

        var page = selected switch
        {
            Tab.Ledger => LedgerView(),
            Tab.Bills => BillsView(),
            Tab.Settings => SettingsView(),
            _ => OverviewView()
        };

        if (loadFailed)
            page.Insert(0, Card(Copy(L["LedgerLoadError"], 14, Red), Rose));

        page.Padding = new Thickness(20, 17, 20, 26);
        page.HorizontalOptions = LayoutOptions.Center;
        currentPage = page;
        SizePage();
        scroll.Content = new Grid { Children = { page } };
    }

    private void SizePage()
    {
        if (currentPage is not null && scroll.Width > 0)
            currentPage.WidthRequest = Math.Min(620, scroll.Width);
    }

    private void AddTab(Tab tab, string title, string icon, int index)
    {
        var active = tab == selected;
        var color = active ? Purple : Muted;
        var glyph = Icon(icon, color);
        glyph.HorizontalOptions = LayoutOptions.Center;
        var text = Copy(title, 11, color, true);
        text.HorizontalOptions = LayoutOptions.Center;
        var tile = Card(Stack(3, glyph, text), active ? Lavender : White, 15, new Thickness(3, 5), White);
        var hit = Action("", () => OpenTab(tab), Colors.Transparent, Colors.Transparent, 49);
        SemanticProperties.SetDescription(hit, active ? L.Format("SelectedOption", title) : title);
        var layer = new Grid { Children = { tile, hit } };
        toolbar.Add(layer, index);
    }

    private View Header()
    {
        var wordmark = Copy(Title, 20, Ink, true);
        wordmark.CharacterSpacing = -.45;
        var left = Row(IconTile("trend", Lime, Ink, 40), wordmark, "Auto,*", 8);
        wordmark.VerticalOptions = LayoutOptions.Center;

        var month = Badge(L.Format("MonthBadge", Today).ToUpper(L.Culture), White, Ink);
        month.VerticalOptions = LayoutOptions.Center;
        return Row(left, month, "*,Auto");
    }

    private VerticalStackLayout OverviewView()
    {
        var budget = state.Budget(Today);
        var intro = Stack(4, Heading(L["OverviewHeading"], 27),
            Copy(L["OverviewSubtitle"], 14, Muted));
        var hero = CashHero(budget);

        var income = Stat(L["Income"], Amount(budget.Income), "income", Mint, Green);
        var expenses = Stat(L["Expenses"], Amount(budget.Spent), "expense", Rose, Red);
        var statistics = Row(
            HitRow(income, L.Format("OpenEntryListAccessibility", L["Income"], Amount(budget.Income)),
                () => OpenLedgerAsync(EntryKind.Income)),
            HitRow(expenses, L.Format("OpenEntryListAccessibility", L["Expenses"], Amount(budget.Spent)),
                () => OpenLedgerAsync(EntryKind.Expense)), "*,*", 11);

        var bills = state.Upcoming().Take(2).ToArray();
        var billHeading = Row(Heading(L["UpcomingBills"], 20), Link(L["ViewSchedule"], () => OpenTab(Tab.Bills)));
        var billBlock = bills.Length == 0
            ? Card(Stack(7, Copy(L["NoBills"], 15, Ink, true),
                Copy(L["AddBillExamples"], 13, Muted),
                Link(L["AddBill"], () => EditBillAsync())))
            : Card(Stack(12, bills.Select(item => BillRow(item.Bill, item.Due)).ToArray()));

        return Stack(15, Header(), intro, hero, statistics, Link(L["PeriodReports"], OpenPeriodReportsAsync),
            BudgetCard(budget), SavingsGoalCard(),
            Stack(8, billHeading, billBlock));
    }

    private View CashHero(BudgetSnapshot budget)
    {
        var amount = Copy(Amount(budget.Net), 38, White, true);
        amount.CharacterSpacing = -1.45;
        amount.LineBreakMode = LineBreakMode.CharacterWrap;
        var art = new GraphicsView { Drawable = new OrbitArt(), InputTransparent = true };
        var button = Action("+   " + L["AddEntry"], () => EditEntryAsync(), Lime, Ink);
        button.HorizontalOptions = LayoutOptions.Start;
        var details = Stack(9, Caption(L.Upper("MonthlyNet"), Lime), amount,
            Copy(L["NetExplainer"], 12, Color.FromArgb("#CCCCDE")), button);
        details.Padding = new Thickness(20, 17);
        return Card(new Grid { IsClippedToBounds = true, Children = { art, details } }, Ink, 24, 0);
    }

    private View Stat(string title, string value, string icon, Color tint, Color foreground)
    {
        var caption = Caption(title.ToUpper(L.Culture));
        caption.VerticalOptions = LayoutOptions.Center;
        var chevron = Copy("›", 20, foreground);
        chevron.VerticalOptions = LayoutOptions.Center;
        var heading = Row(IconTile(icon, tint, foreground, 31), Row(caption, chevron, spacing: 4), "Auto,*", 5);
        return Card(Stack(8, heading, Copy(value, 18, foreground, true)), White, 19, new Thickness(13, 11), Line);
    }

    private View BudgetCard(BudgetSnapshot budget)
    {
        var title = Heading(L["MonthlyLimit"], 19);
        title.VerticalOptions = LayoutOptions.Center;
        var summary = Row(IconTile("target", Lavender, Purple, 38), title, "Auto,*");
        var heading = CanManageLedger
            ? Row(summary, Link(budget.Limit.HasValue ? L["Edit"] : L["SetLimitShort"], EditBudgetAsync)) : summary;
        if (budget.Limit is null)
        {
            return Card(Stack(9, heading, Meter(0, Purple),
                Copy(L[CanManageLedger ? "SetLimitHint" : "NoLimit"], 13, Muted)),
                White, 22, stroke: Line);
        }

        var budgetColor = budget.Ratio >= .8m ? Red : Purple;
        var status = budget.Ratio switch
        {
            > 1 => L.Format("OverBudget", Amount(-budget.Remaining)),
            1 => L["BudgetUsed"],
            >= .8m => L["BudgetWarning"],
            _ => L.Format("BudgetRemaining", Amount(budget.Remaining))
        };
        var detail = budget.Outstanding switch
        {
            0 when budget.DaysLeft == 1 => L["BudgetLastDayDetail"],
            0 => L.Format("BudgetDailyDetail", budget.DaysLeft),
            _ when budget.PlannedRemaining < 0 => L.Format("BillShortfall", Amount(-budget.PlannedRemaining)),
            _ => L.Format("BillReserve", Amount(budget.Outstanding))
        };
        var spent = Copy($"{Amount(budget.Spent)} / {Amount(budget.Limit.Value)}", 15, Ink, true);
        return Card(Stack(10, heading, spent, Meter((double)budget.Ratio, budgetColor),
            Copy(status, 13, budgetColor, true),
            Card(Stack(4, Caption(L.Upper("DailyAllowance"), Green),
                Copy(Amount(budget.PerDay(state.Settings.Currency)), 20, Green, true),
                Copy(detail, 12, Green)), Mint, 14, new Thickness(12))), White, 22, stroke: Line);
    }

    private VerticalStackLayout BillsView()
    {
        var occurrences = state.Upcoming().ToArray();
        var list = Stack(12);
        if (occurrences.Length == 0)
        {
            list.Add(Card(Stack(9, IconTile("bill", Lavender, Purple), Heading(L["EmptyBillSchedule"], 20),
                Copy(L["EmptyBillScheduleHint"], 14, Muted)),
                stroke: Line));
        }

        foreach (var group in occurrences.GroupBy(item => item.Due < Today ? "Overdue" :
            item.Due == Today ? "DueToday" : "Upcoming"))
        {
            list.Add(Caption(L.Upper(group.Key), group.Key == "Overdue" ? Red : Muted));
            list.Add(Card(Stack(12, group.Select(item => BillRow(item.Bill, item.Due)).ToArray()), stroke: Line));
        }

        var title = Heading(L["BillSchedule"], 28);
        return Stack(16, Header(), CanManageLedger ? Row(title,
            Action("+   " + L["Add"], () => EditBillAsync())) : title, list);
    }

    private View BillRow(Bill bill, DateOnly due)
    {
        var dateText = due == Today ? L["Today"] : L.Date(due);
        var desc = Stack(2, Copy(bill.Title, 15, Ink, true), Copy($"{dateText} · {CadenceText(bill)}", 12, due < Today ? Red : Muted));
        var value = Copy(ShortAmount(bill.Amount), 14, Ink, true);
        value.VerticalOptions = LayoutOptions.Center;
        var row = Row(Row(IconTile("bill", due < Today ? Rose : Lavender, due < Today ? Red : Purple),
            desc, "Auto,*"), value);
        return CanManageLedger
            ? HitRow(row, L.Format("OpenBillAccessibility", bill.Title, value.Text, dateText), () => BillActionsAsync(bill, due))
            : row;
    }

    private static View HitRow(View detail, string description, Func<Task> action)
    {
        var hit = Action("", action, Colors.Transparent, Colors.Transparent, 46);
        hit.HeightRequest = -1;
        hit.VerticalOptions = LayoutOptions.Fill;
        SemanticProperties.SetDescription(hit, description);
        return new Grid { MinimumHeightRequest = 46, Children = { detail, hit } };
    }

    private string Amount(decimal value) => Money.Format(value, state.Settings.Currency, L.Culture);

    private string ShortAmount(decimal value) => Money.FormatShort(value, state.Settings.Currency, L.Culture);

    private string CadenceText(Bill bill) => bill.Cadence switch
    {
        Cadence.Weekly => L["Weekly"],
        Cadence.Monthly => L["Monthly"],
        Cadence.Yearly => L["Yearly"],
        Cadence.EveryFewDays when bill.IntervalDays == 1 => L["EveryDay"],
        _ => L.Format("EveryDays", bill.IntervalDays)
    };

    private bool Save(FinanceState next)
    {
        if (loadFailed || restoringLedger || syncBusy)
            return false;

        if (!CanManageLedger && (!ReferenceEquals(next.Settings, state.Settings) ||
            !ReferenceEquals(next.Bills, state.Bills) || !ReferenceEquals(next.Skips, state.Skips) ||
            next.Entries.Count != state.Entries.Count + 1 ||
            next.Entries[0].BillId.HasValue || !next.Entries.Skip(1).SequenceEqual(state.Entries)))
            return false;

        try
        {
            if (syncLedger is { } current)
            {
                SaveSyncLedger(current.Edit(next));
                if (syncStatus == "SyncComplete")
                    syncStatus = null;
            }
            else
            {
                store.Save(next);
                state = next;
            }
            Render();
            QueueCloudBackup();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
