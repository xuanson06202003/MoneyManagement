namespace MoneyManagement.Core;

internal enum EntryKind { Expense, Income }
internal enum Cadence { Weekly, Monthly, Yearly, EveryFewDays }

internal sealed record LedgerEntry(
    Guid Id, string? Title, decimal Amount, DateOnly Date, EntryKind Kind, string Category,
    Guid? BillId = null, DateOnly? BillDue = null);

internal sealed record Bill(
    Guid Id, string Title, decimal Amount, DateOnly FirstDue, Cadence Cadence, int IntervalDays, string? Category = null)
{
    public DateOnly Occurrence(int index) => Cadence switch
    {
        Cadence.Weekly => FirstDue.AddDays(index * 7),
        Cadence.Monthly => FirstDue.AddMonths(index),
        Cadence.Yearly => FirstDue.AddYears(index),
        Cadence.EveryFewDays => FirstDue.AddDays(index * IntervalDays),
        _ => throw new ArgumentOutOfRangeException(nameof(Cadence))
    };

    public DateOnly NextDue(IReadOnlySet<DateOnly> closed)
    {
        var index = 0;
        while (closed.Contains(Occurrence(index)))
            index++;
        return Occurrence(index);
    }

    public decimal OutstandingThrough(IReadOnlySet<DateOnly> closed, DateOnly end)
    {
        var total = 0m;
        for (var index = 0; ; index++)
        {
            var due = Occurrence(index);
            if (due > end)
                break;
            if (!closed.Contains(due))
                total += Amount;
        }
        return total;
    }
}

internal sealed record SkippedBill(Guid BillId, DateOnly Due);

internal sealed record Settings
{
    public string Currency { get; init; } = "VND";
    public AppLanguage Language { get; init; } = AppLanguage.Vietnamese;
    public decimal? MonthlyLimit { get; init; }
    public SavingsGoal? SavingsGoal { get; init; }
    public bool BudgetReminder { get; init; }
    public TimeOnly BudgetTime { get; init; } = new(19, 0);
    public IReadOnlyList<SpendingGroup>? SpendingGroups { get; init; }
    public IReadOnlyList<ReportTarget>? ReportTargets { get; init; }
    public bool ShareSpendingStatistics { get; init; }
}

internal sealed record FinanceState
{
    public Settings Settings { get; init; } = new();
    public IReadOnlyList<LedgerEntry> Entries { get; init; } = [];
    public IReadOnlyList<Bill> Bills { get; init; } = [];
    public IReadOnlyList<SkippedBill> Skips { get; init; } = [];

    public bool HasMoneyData => Entries.Count > 0 || Bills.Count > 0 ||
        Settings.MonthlyLimit.HasValue || Settings.SavingsGoal is not null || Settings.ReportTargets is { Count: > 0 };

    public IEnumerable<LedgerEntry> InMonth(DateOnly day) =>
        Entries.Where(entry => entry.Date.Year == day.Year && entry.Date.Month == day.Month)
            .OrderByDescending(entry => entry.Date);

    public IReadOnlySet<DateOnly> ClosedDates(Guid billId) =>
        Entries.Where(entry => entry.BillId == billId && entry.BillDue.HasValue)
            .Select(entry => entry.BillDue!.Value)
            .Concat(Skips.Where(skip => skip.BillId == billId).Select(skip => skip.Due))
            .ToHashSet();

    public IEnumerable<(Bill Bill, DateOnly Due)> Upcoming() =>
        Bills.Select(bill => (Bill: bill, Due: bill.NextDue(ClosedDates(bill.Id))))
            .OrderBy(item => item.Due).ThenBy(item => item.Bill.Title);

    public BudgetSnapshot Budget(DateOnly today)
    {
        var entries = InMonth(today).ToArray();
        var income = entries.Where(entry => entry.Kind == EntryKind.Income).Sum(entry => entry.Amount);
        var spent = entries.Where(entry => entry.Kind == EntryKind.Expense).Sum(entry => entry.Amount);
        var end = new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month));
        var outstanding = Bills.Sum(bill => bill.OutstandingThrough(ClosedDates(bill.Id), end));
        return new(income, spent, outstanding, Settings.MonthlyLimit, end.DayNumber - today.DayNumber + 1);
    }

    public FinanceState SaveEntry(LedgerEntry entry) =>
        this with { Entries = new[] { entry }.Concat(Entries.Where(item => item.Id != entry.Id)).ToArray() };

    public FinanceState SaveBill(Bill bill) =>
        this with { Bills = new[] { bill }.Concat(Bills.Where(item => item.Id != bill.Id)).ToArray() };

    public FinanceState CloseBill(Guid billId, DateOnly due, DateOnly today, bool paid)
    {
        var bill = Bills.FirstOrDefault(item => item.Id == billId);
        if (bill is null || bill.NextDue(ClosedDates(billId)) != due)
            return this;

        return paid
            ? SaveEntry(new LedgerEntry(Guid.NewGuid(), bill.Title, bill.Amount, today,
                EntryKind.Expense, bill.Category ?? EntryCategory.BillKey, billId, due))
            : this with { Skips = Skips.Append(new SkippedBill(billId, due)).ToArray() };
    }
}

internal sealed record BudgetSnapshot(decimal Income, decimal Spent, decimal Outstanding, decimal? Limit, int DaysLeft)
{
    public decimal Net => Income - Spent;
    public decimal Remaining => (Limit ?? 0) - Spent;
    public decimal PlannedRemaining => Remaining - Outstanding;
    public decimal Ratio => Limit is > 0 ? Spent / Limit.Value : 0;

    public decimal PerDay(string currency)
    {
        var scale = Money.GetCurrency(currency).Scale;
        return Math.Floor(Math.Max(0, PlannedRemaining) / DaysLeft * scale) / scale;
    }
}

