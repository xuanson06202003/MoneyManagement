namespace MoneyManagement.Core;

internal sealed record EntryCategory(string Key, string LegacyLabel)
{
    public const string BillKey = "CategoryBills";
    public const string FoodKey = "CategoryFood";
    public const string GroceriesKey = "CategoryGroceries";

    private static readonly EntryCategory Other = new("CategoryOther", "Khác");
    private static readonly EntryCategory[] Expenses =
    [
        new(FoodKey, "Ăn uống"), new(GroceriesKey, "Đi chợ"),
        new("CategoryTransport", "Đi lại"), new("CategoryFuel", "Xăng xe"), new("CategoryTravel", "Du lịch"),
        new("CategoryShopping", "Mua sắm"), new("CategoryEntertainment", "Giải trí"),
        new("CategorySubscriptions", "Gói đăng ký"), new("CategoryEducation", "Học tập"),
        new("CategoryHousing", "Nhà ở"), new("CategoryRent", "Thuê nhà"), new("CategoryMortgage", "Trả góp nhà"),
        new("CategoryUtilities", "Điện nước và internet"),
        new("CategoryHealth", "Sức khỏe"), Other
    ];
    private static readonly EntryCategory[] Income =
        [new("CategorySalary", "Lương"), new("CategorySideWork", "Làm thêm"), new("CategoryGifts", "Quà tặng"), Other];
    private static readonly EntryCategory[] BillExpenses = [new(BillKey, "Hóa đơn"), .. Expenses];
    private static readonly EntryCategory[] All = [.. BillExpenses, .. Income];

    public static EntryCategory[] Choices(EntryKind kind, bool linked) =>
        linked ? BillExpenses : kind == EntryKind.Income ? Income : Expenses;

    public bool Matches(string? storedValue) => storedValue == Key || storedValue == LegacyLabel;

    public static string KeyFor(LedgerEntry entry) =>
        Choices(entry.Kind, entry.BillId.HasValue).FirstOrDefault(category => category.Matches(entry.Category))?.Key
        ?? entry.Category;

    public static string Label(LocalizedText text, LedgerEntry entry) => Label(text, KeyFor(entry));

    public static string Label(LocalizedText text, string key) =>
        All.Any(category => category.Key == key) ? text[key] : key;
}
