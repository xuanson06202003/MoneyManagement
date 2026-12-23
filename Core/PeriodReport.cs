namespace MoneyManagement.Core;

internal readonly record struct ReportPeriod(DateOnly Start, int Months)
{
    public DateOnly End => Start.AddMonths(Months);
    public int? Quarter => Months == 3 ? (Start.Month - 1) / 3 + 1 : null;

    public static ReportPeriod For(DateOnly date, bool yearly) => yearly
        ? new(new DateOnly(date.Year, 1, 1), 12)
        : new(new DateOnly(date.Year, 1 + (date.Month - 1) / 3 * 3, 1), 3);

    public ReportPeriod Move(int offset) => new(Start.AddMonths(Months * offset), Months);
}

internal sealed record ReportTarget(DateOnly Start, int Months, decimal? Income, decimal? Expense);
internal sealed record ReportCategory(string Category, decimal Amount);
internal sealed record CommunityReport(int Participants, decimal MeanIncome, decimal MedianIncome,
    decimal MeanExpense, decimal MedianExpense, ReportCategory[] IncomeCategories, ReportCategory[] ExpenseCategories);

internal sealed record PeriodSummary(decimal Income, decimal Expense, CategorySpending[] Spending)
{
    public decimal Net => Income - Expense;

    public static PeriodSummary Calculate(FinanceState ledger, ReportPeriod period, DateOnly today)
    {
        var rows = ledger.Entries.Where(entry => entry.Date >= period.Start && entry.Date < period.End &&
            entry.Date <= today).ToArray();
        var spending = LedgerAnalysis.SpendingByCategory(rows);
        return new(rows.Where(entry => entry.Kind == EntryKind.Income).Sum(entry => entry.Amount),
            spending.Sum(item => item.Amount), spending);
    }
}
