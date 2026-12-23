namespace MoneyManagement.Core;

internal sealed record SpendingSubcategory(string Key, string? Name = null, bool Included = true);

internal sealed record SpendingGroup(string Id, string? Name, IReadOnlyList<SpendingSubcategory> Categories,
    bool Included = true);

internal sealed record GroupSpending(SpendingGroup Group, IReadOnlyList<CategorySpending> Categories)
{
    public decimal Amount => Categories.Sum(category => category.Amount);
}

internal static class SpendingGroups
{
    private const string OtherGroup = "SpendingOther";

    private static readonly IReadOnlyList<SpendingGroup> Defaults =
    [
        DefaultGroup("SpendingRent", "CategoryHousing", "CategoryRent", "CategoryMortgage"),
        DefaultGroup("SpendingLiving", "CategoryFood", "CategoryGroceries", "CategoryShopping"),
        DefaultGroup("SpendingLifestyle", "CategoryEntertainment", "CategorySubscriptions", "CategoryTravel"),
        DefaultGroup("SpendingTransport", "CategoryTransport", "CategoryFuel"),
        DefaultGroup("SpendingUtilities", "CategoryUtilities", EntryCategory.BillKey),
        DefaultGroup("SpendingHealthEducation", "CategoryHealth", "CategoryEducation"),
        DefaultGroup(OtherGroup, "CategoryOther")
    ];

    public static IReadOnlyList<SpendingGroup> For(FinanceState state)
    {
        var groups = (state.Settings.SpendingGroups ?? Defaults).ToArray();
        var assigned = groups.SelectMany(group => group.Categories).Select(category => category.Key).ToHashSet();
        var unmapped = state.Entries.Where(entry => entry.Kind == EntryKind.Expense)
            .Select(EntryCategory.KeyFor).Where(key => !assigned.Contains(key)).Distinct()
            .Select(key => new SpendingSubcategory(key)).ToArray();
        if (unmapped.Length > 0)
        {
            var other = Array.FindIndex(groups, group => group.Id == OtherGroup);
            groups[other] = groups[other] with { Categories = [.. groups[other].Categories, .. unmapped] };
        }

        return groups;
    }

    public static GroupSpending[] Analyse(IEnumerable<LedgerEntry> entries, IReadOnlyList<SpendingGroup> groups)
    {
        var totals = LedgerAnalysis.SpendingByCategory(entries).ToDictionary(item => item.Category);
        return groups.Where(group => group.Included)
            .Select(group => new GroupSpending(group, group.Categories
                .Where(category => category.Included && totals.ContainsKey(category.Key))
                .Select(category => totals[category.Key]).OrderByDescending(category => category.Amount).ToArray()))
            .Where(group => group.Amount > 0).ToArray();
    }

    private static SpendingGroup DefaultGroup(string key, params string[] categories) =>
        new(key, null, categories.Select(category => new SpendingSubcategory(category)).ToArray());
}
