using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using MoneyManagement.Core;
using MySqlConnector;

namespace MoneyManagement.Api;

internal static class DemoDataset
{
    private static readonly DateOnly FirstMonth = new(2026, 7, 1);
    private static readonly DateOnly Through = new(2026, 12, 17);
    private const int AccountsPerGroup = 6;
    private static readonly JsonSerializerOptions LedgerJson = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record Group(string Province, string AgeBand, string Currency,
        decimal Salary, decimal Rent, decimal Internet, decimal Groceries, decimal Meal);

    // Amounts are fictional and in each account's ledger currency.
    private static readonly Group[] Groups =
    [
        new("Hà Nội", "18_24", "VND", 9_500_000m, 2_800_000m, 180_000m, 285_000m, 65_000m),
        new("Hà Nội", "25_34", "VND", 18_000_000m, 5_100_000m, 225_000m, 410_000m, 95_000m),
        new("Hồ Chí Minh", "25_34", "VND", 20_500_000m, 6_200_000m, 240_000m, 490_000m, 115_000m),
        new("Đà Nẵng", "25_34", "USD", 1_430.75m, 290.50m, 12.99m, 32.60m, 5.85m),
        new("Hải Phòng", "35_44", "JPY", 115_000m, 26_500m, 1_280m, 3_140m, 625m),
        new("Cần Thơ", "45_54", "KRW", 940_000m, 215_000m, 12_100m, 18_500m, 4_800m),
        new("Huế", "35_44", "TWD", 26_500.25m, 7_200m, 315.50m, 615.15m, 93.75m),
        new("Khánh Hòa", "18_24", "CNY", 4_100.50m, 1_240m, 55.80m, 92.40m, 19.75m)
    ];

    public static async Task SeedAsync(WebApplication app, string connectionString)
    {
        var target = new MySqlConnectionStringBuilder(connectionString);
        if (!app.Environment.IsDevelopment() || target.Server is not ("localhost" or "127.0.0.1" or "::1") ||
            target.Database != "moneymanagement_db")
            throw new InvalidOperationException("Seed demo data in Development on the local moneymanagement_db only.");

        if (app.Configuration["DemoDataset:Password"] is not { Length: >= 15 and <= 128 } password)
            throw new InvalidOperationException("Set DemoDataset:Password to a local demo password (15–128 characters).");

        var hasher = app.Services.GetRequiredService<IPasswordHasher<Account>>();
        var dataSource = app.Services.GetRequiredService<MySqlDataSource>();
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var find = connection.CreateCommand();
        find.Transaction = transaction;
        find.CommandText = """
            SELECT demo.user_id FROM accounts AS existing_account
            LEFT JOIN demo_accounts AS demo ON demo.user_id = existing_account.user_id
            WHERE existing_account.username = @username
            """;
        var username = find.Parameters.Add("@username", MySqlDbType.VarChar);

        var added = 0;
        var number = 0;
        foreach (var group in Groups)
        {
            var profile = new SpendingProfile(group.AgeBand, group.Province);
            if (!profile.IsValid())
                throw new InvalidOperationException($"Invalid demo spending profile for {group.Province}.");

            for (var member = 0; member < AccountsPerGroup; member++)
            {
                var account = new Account(Guid.NewGuid(), $"mm_demo_{++number:D3}");
                username.Value = account.Username;
                var existing = await find.ExecuteScalarAsync();
                if (existing is DBNull)
                    throw new InvalidOperationException($"Account {account.Username} already exists outside the demo dataset.");
                if (existing is not null)
                    continue;

                var ledger = CreateLedger(group, member);
                await using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT INTO accounts (user_id, username, password_hash) VALUES (@id, @username, @hash);
                    INSERT INTO demo_accounts (user_id) VALUES (@id);
                    INSERT INTO spending_profiles (user_id, age_band, province) VALUES (@id, @age_band, @province);
                    INSERT INTO ledgers (user_id, revision, ledger) VALUES (@id, @revision, @ledger);
                    """;
                insert.Parameters.AddWithValue("@id", account.Id.ToString("D"));
                insert.Parameters.AddWithValue("@username", account.Username);
                insert.Parameters.AddWithValue("@hash", hasher.HashPassword(account, password));
                insert.Parameters.AddWithValue("@age_band", profile.AgeBand);
                insert.Parameters.AddWithValue("@province", profile.Province);
                insert.Parameters.AddWithValue("@revision", Guid.NewGuid().ToString("D"));
                insert.Parameters.AddWithValue("@ledger", JsonSerializer.Serialize(ledger, LedgerJson));
                await insert.ExecuteNonQueryAsync();
                added++;
            }
        }

        await transaction.CommitAsync();
        Console.WriteLine($"Created {added} demo accounts. {number - added} existing demo accounts kept.");
    }

    private static FinanceState CreateLedger(Group group, int member)
    {
        var decimals = Money.GetCurrency(group.Currency).FractionDigits;
        var household = 0.88m + member * 0.05m;
        decimal Round(decimal amount) => Math.Round(amount, decimals, MidpointRounding.AwayFromZero);

        const string utilities = "CategoryUtilities";
        var bill = new Bill(Guid.NewGuid(), "Internet tại nhà", Round(group.Internet * household),
            FirstMonth.AddDays(6), Cadence.Monthly, 1, utilities);
        var entries = new List<LedgerEntry>();
        for (var month = FirstMonth; month <= Through; month = month.AddMonths(1))
        {
            var prices = household * (1m + (month.Month - FirstMonth.Month) * 0.025m);
            var due = month.AddDays(6);
            Add(1, "Lương tháng", group.Salary * household, "CategorySalary", EntryKind.Income);
            Add(3, "Tiền thuê nhà", group.Rent * household, "CategoryRent");
            Add(5, "Đi chợ đầu tháng", group.Groceries * prices, "CategoryGroceries");
            entries.Add(new(Guid.NewGuid(), bill.Title, bill.Amount, due, EntryKind.Expense, utilities, bill.Id, due));
            Add(12, "Ăn trưa", group.Meal * prices, "CategoryFood");
            Add(15, "Vé xe", group.Meal * prices * 1.65m, "CategoryTransport");
            Add(16, "Mua đồ gia dụng", group.Groceries * prices * 0.6m, "CategoryShopping");
            Add(22, "Đi chợ cuối tháng", group.Groceries * prices * 0.9m, "CategoryGroceries");
            Add(27, "Cà phê cuối tuần", group.Meal * prices * 0.75m, "CategoryEntertainment");

            void Add(int day, string title, decimal amount, string category, EntryKind kind = EntryKind.Expense)
            {
                var date = month.AddDays(day - 1);
                if (date <= Through)
                    entries.Add(new(Guid.NewGuid(), title, Round(amount), date, kind, category));
            }
        }

        return new FinanceState
        {
            Settings = new Settings
            {
                Currency = group.Currency,
                MonthlyLimit = Round(group.Salary * household * 0.65m),
                SavingsGoal = new SavingsGoal(Round(group.Salary * household * 2m),
                    Round(group.Salary * household * 0.3m), new DateOnly(2027, 6, 30))
            },
            Entries = entries.OrderByDescending(entry => entry.Date).ToArray(),
            Bills = [bill]
        };
    }
}
