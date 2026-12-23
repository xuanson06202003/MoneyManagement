namespace MoneyManagement.Core;

internal sealed record LedgerFilter(EntryKind? Kind = null, string? Category = null,
    decimal? Minimum = null, decimal? Maximum = null)
{
    public bool HasDetails => Category is not null || Minimum.HasValue || Maximum.HasValue;

    public bool Includes(LedgerEntry entry) =>
        (Kind is null || entry.Kind == Kind) &&
        (Category is null || EntryCategory.KeyFor(entry) == Category) &&
        (Minimum is null || entry.Amount >= Minimum.Value) &&
        (Maximum is null || entry.Amount <= Maximum.Value);
}

internal sealed record CategorySpending(string Category, decimal Amount);

internal static class LedgerAnalysis
{
    public static CategorySpending[] SpendingByCategory(IEnumerable<LedgerEntry> entries) =>
        entries.Where(entry => entry.Kind == EntryKind.Expense)
            .GroupBy(EntryCategory.KeyFor)
            .Select(group => new CategorySpending(group.Key, group.Sum(entry => entry.Amount)))
            .OrderByDescending(group => group.Amount)
            .ThenBy(group => group.Category, StringComparer.Ordinal)
            .ToArray();
}
