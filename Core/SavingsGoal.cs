namespace MoneyManagement.Core;

internal sealed record SavingsGoal(decimal Target, decimal Saved, DateOnly? TargetDate)
{
    public decimal Remaining => Math.Max(0, Target - Saved);
    public decimal Progress => Target > 0 ? Math.Min(1, Saved / Target) : 0;

    public SavingsPlan? Plan(DateOnly today, string currency)
    {
        if (Remaining == 0 || TargetDate < today)
            return null;

        // Count contribution dates from today through the target date, including today's contribution.
        var installments = TargetDate is { } due ? 1 + (due.DayNumber - today.DayNumber) / 7 : 10;
        var units = Money.GetCurrency(currency).Scale;
        var contribution = Math.Ceiling(Remaining * units / installments) / units;
        return new SavingsPlan(installments, contribution);
    }
}

internal sealed record SavingsPlan(int Installments, decimal Contribution);
