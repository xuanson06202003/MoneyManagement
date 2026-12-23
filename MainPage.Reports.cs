using System.Text.Json;
using MoneyManagement.Core;
using MoneyManagement.Views;
using static MoneyManagement.Views.Design;
using static MoneyManagement.Views.EditorPage;

namespace MoneyManagement;

public partial class MainPage
{
    private Task OpenPeriodReportsAsync()
    {
        var period = ReportPeriod.For(Today, yearly: false);
        var mode = Choices([L["ReportQuarter"], L["ReportYear"]], 0);
        var periodNavigation = Stack(0);
        var result = Stack(10);
        var community = Stack(10);
        var participation = Stack(8);
        EditorPage? page = null;
        var compare = Action(L["ReportCompare"], CompareAsync, Lavender, Purple);
        page = new EditorPage(L, L["TabOverview"], L["PeriodReports"],
            [Field(L["ReportPeriod"], mode), periodNavigation, result, compare, community, participation]);
        mode.SelectedIndexChanged += (_, _) =>
        {
            period = ReportPeriod.For(mode.SelectedIndex == 0
                ? (period.Start.Year == Today.Year ? Today : period.Start)
                : period.Start, yearly: mode.SelectedIndex == 1);
            Refresh();
        };
        Refresh();
        return Navigation.PushModalAsync(page);

        Task Move(int direction)
        {
            if (direction < 0 && period.Start == new DateOnly(1900, 1, 1) ||
                direction > 0 && period.End > Today)
                return Task.CompletedTask;
            period = period.Move(direction);
            Refresh();
            return Task.CompletedTask;
        }

        void Refresh()
        {
            var yearly = period.Quarter is null;
            var name = yearly ? period.Start.Year.ToString(L.Culture)
                : L.Format("ReportQuarterTitle", period.Quarter!.Value, period.Start.Year);
            var periodLabel = Copy(name, 16, Ink, true);
            periodLabel.HorizontalTextAlignment = TextAlignment.Center;
            periodLabel.VerticalOptions = LayoutOptions.Center;
            var previous = Action("‹", () => Move(-1), Lavender, Purple, 44);
            var next = Action("›", () => Move(1), Lavender, Purple, 44);
            previous.IsEnabled = period.Start.Year > 1900 || period.Quarter > 1;
            next.IsEnabled = period.End <= Today;
            SemanticProperties.SetDescription(previous, L["ReportPrevious"]);
            SemanticProperties.SetDescription(next, L["ReportNext"]);
            periodNavigation.Children.Clear();
            periodNavigation.Add(Row(previous, Row(periodLabel, next), "Auto,*"));
            var summary = PeriodSummary.Calculate(state, period, Today);
            var target = state.Settings.ReportTargets?.FirstOrDefault(item =>
                item.Start == period.Start && item.Months == period.Months);

            result.Children.Clear();
            result.Add(Card(Stack(7, Metric(L["Income"], summary.Income),
                Metric(L["Expenses"], summary.Expense), Metric(L["ReportNet"], summary.Net)), stroke: Line));
            if (summary.Spending.FirstOrDefault() is { } top)
                result.Add(Card(Stack(7, Heading(L["ReportTopExpense"], 17),
                    Metric(CategoryLabel(top.Category), top.Amount)), stroke: Line));
            var personalFocus = summary.Spending.Where(item => item.Category is "CategoryHealth" or "CategoryEducation")
                .Select(item => Metric(CategoryLabel(item.Category), item.Amount)).ToArray();
            if (personalFocus.Length > 0)
                result.Add(Card(Stack(7, [Heading(L["ReportFocusHeading"], 17), .. personalFocus]), stroke: Line));

            var targets = Stack(7, Heading(L["ReportGoals"], 17));
            if (target?.Income is decimal income)
            {
                targets.Add(Metric(L["ReportIncomeGoal"], income));
                targets.Add(Metric(L["ReportIncomeDifference"], summary.Income - income));
            }
            if (target?.Expense is decimal expense)
            {
                targets.Add(Metric(L["ReportExpenseGoal"], expense));
                targets.Add(Metric(L["ReportExpenseDifference"], summary.Expense - expense));
            }
            if (CanManageLedger)
                targets.Add(Link(L["Edit"], () => EditReportTargetsAsync(period, target, Refresh)));
            result.Add(Card(targets, stroke: Line));
            community.Children.Clear();
            participation.Children.Clear();
            compare.IsVisible = syncSession is { IsExpired: false };
            if (compare.IsVisible && CanManageLedger)
            {
                var sharing = state.Settings.ShareSpendingStatistics;
                participation.Add(Copy(L["ReportSharingHint"], 13, Muted));
                participation.Add(Link(L[sharing ? "ReportOptOut" : "ReportOptIn"], async () =>
                {
                    if (Save(state with { Settings = state.Settings with { ShareSpendingStatistics = !sharing } }))
                        Refresh();
                    else
                        await page!.DisplayAlertAsync(L["SaveErrorTitle"], L["SaveErrorHint"], L["Close"]);
                }));
            }
        }

        async Task CompareAsync()
        {
            if (syncSession is not { IsExpired: false } session)
                return;

            var requested = period;
            var currency = state.Settings.Currency;
            community.Children.Clear();
            community.Add(Copy(L["ReportLoading"], 13, Muted));
            CommunityReport? report;
            try
            {
                report = await syncApi!.GetCommunityReportAsync(session, requested, currency);
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException)
            {
                if (requested == period && Navigation.ModalStack.Contains(page!))
                {
                    community.Children.Clear();
                    community.Add(Copy(L["SyncFailed"], 13, Red));
                }
                return;
            }

            if (requested != period || session != syncSession || !Navigation.ModalStack.Contains(page!))
                return;

            community.Children.Clear();
            if (report is null)
            {
                community.Add(Copy(L["ReportNotEnoughData"], 13, Muted));
                return;
            }

            var personal = PeriodSummary.Calculate(state, requested, Today);
            var comparison = Stack(9, Heading(L["ReportCompare"], 17),
                Copy(L.Format("ReportSample", report.Participants, currency), 13, Muted),
                Heading(L["Income"], 15), Metric(L["ReportYou"], personal.Income),
                Metric(L["ReportMean"], report.MeanIncome), Metric(L["ReportMedian"], report.MedianIncome),
                Heading(L["Expenses"], 15), Metric(L["ReportYou"], personal.Expense),
                Metric(L["ReportMean"], report.MeanExpense), Metric(L["ReportMedian"], report.MedianExpense));
            if (report.IncomeCategories.FirstOrDefault() is { } topIncome)
                comparison.Add(Copy(L.Format("ReportCommonIncome", EntryCategory.Label(L, topIncome.Category)), 14));
            if (report.ExpenseCategories.FirstOrDefault() is { } topExpense)
                comparison.Add(Copy(L.Format("ReportCommonExpense", EntryCategory.Label(L, topExpense.Category)), 14));
            foreach (var category in report.ExpenseCategories.Where(item => item.Category is "CategoryHealth" or "CategoryEducation"))
            {
                var yours = personal.Spending.FirstOrDefault(item => item.Category == category.Category)?.Amount ?? 0;
                comparison.Add(Copy(L.Format("ReportFocus", EntryCategory.Label(L, category.Category),
                    Amount(yours), Amount(category.Amount / report.Participants)), 14));
            }
            community.Add(Card(comparison, stroke: Line));
        }
    }

    private View Metric(string name, decimal value)
    {
        var amount = Copy(Amount(value), 14, Ink, true);
        amount.VerticalOptions = LayoutOptions.Center;
        return Row(Copy(name, 14, Muted), amount);
    }

    private Task EditReportTargetsAsync(ReportPeriod period, ReportTarget? current, System.Action refresh)
    {
        var income = AmountInput(current?.Income, L["ReportIncomeGoal"]);
        var expense = AmountInput(current?.Expense, L["ReportExpenseGoal"]);
        return Navigation.PushModalAsync(new EditorPage(L, L["PeriodReports"], L["ReportGoals"], L["Set"], async editor =>
        {
            if (!Read(income, out var incomeGoal) || !Read(expense, out var expenseGoal))
            {
                editor.ShowError(L["ReportGoalInvalid"]);
                return;
            }

            var targets = (state.Settings.ReportTargets ?? []).Where(existing =>
                existing.Start != period.Start || existing.Months != period.Months).ToList();
            if (incomeGoal is not null || expenseGoal is not null)
                targets.Add(new(period.Start, period.Months, incomeGoal, expenseGoal));
            if (await SaveEditorAsync(editor, state with { Settings = state.Settings with { ReportTargets = targets } }))
                refresh();
        }, [Copy(L["ReportGoalHint"], 13, Muted), income, expense]));

        static bool Read(AmountEditor field, out decimal? value)
        {
            value = null;
            if (field.IsBlank)
                return true;
            if (!field.TryRead(out var amount, allowZero: true))
                return false;
            value = amount;
            return true;
        }
    }
}
