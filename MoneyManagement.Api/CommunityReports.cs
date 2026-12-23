using MoneyManagement.Core;
using MySqlConnector;

namespace MoneyManagement.Api;

internal static class CommunityReports
{
    private const int MinimumParticipants = 10;

    public static void Map(WebApplication app) =>
        app.MapGet("/api/reports/community", ReadAsync).RequireAuthorization().RequireRateLimiting("reports");

    private static async Task<IResult> ReadAsync(int year, int? quarter, string currency, MySqlDataSource dataSource,
        CancellationToken cancellationToken)
    {
        if (year is < 1900 or > 9998 || quarter is < 1 or > 4 ||
            !Money.SupportedCurrencies.Any(info => info.Code == currency))
            return Results.BadRequest();

        var date = new DateOnly(year, quarter is int q ? 1 + (q - 1) * 3 : 1, 1);
        var period = ReportPeriod.For(date, yearly: quarter is null);
        var categoryKeys = EntryCategory.Choices(EntryKind.Expense, linked: true)
            .Concat(EntryCategory.Choices(EntryKind.Income, linked: false))
            .Select(category => category.Key).Distinct().ToArray();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        // Only built-in category keys can leave the service. Custom category names may contain personal details.
        command.CommandText = """
            WITH activity AS (
                SELECT l.user_id, e.kind, e.category, e.amount
                FROM ledgers AS l
                LEFT JOIN demo_accounts AS d ON d.user_id = l.user_id
                CROSS JOIN JSON_TABLE(l.ledger, '$.entries[*]' COLUMNS (
                    recorded_on DATE PATH '$.date' NULL ON EMPTY NULL ON ERROR,
                    kind INT PATH '$.kind' NULL ON EMPTY NULL ON ERROR,
                    category VARCHAR(72) PATH '$.category' NULL ON EMPTY NULL ON ERROR,
                    amount DECIMAL(22, 2) PATH '$.amount' NULL ON EMPTY NULL ON ERROR
                )) AS e
                WHERE d.user_id IS NULL
                    AND JSON_EXTRACT(l.ledger, '$.settings.share_spending_statistics') = CAST('true' AS JSON)
                    AND JSON_UNQUOTE(JSON_EXTRACT(l.ledger, '$.settings.currency')) = @currency
                    AND e.recorded_on >= @start AND e.recorded_on < @end
                    AND e.kind IN (0, 1) AND e.amount > 0
            ), totals AS (
                SELECT user_id,
                    SUM(CASE WHEN kind = 1 THEN amount ELSE 0 END) AS income,
                    SUM(CASE WHEN kind = 0 THEN amount ELSE 0 END) AS expense
                FROM activity GROUP BY user_id
            ), ordered AS (
                SELECT income, expense, COUNT(*) OVER () AS participants,
                    ROW_NUMBER() OVER (ORDER BY income) AS income_rank,
                    ROW_NUMBER() OVER (ORDER BY expense) AS expense_rank
                FROM totals
            )
            SELECT -1 AS kind, '' AS category, COUNT(*) AS participants, AVG(income) AS mean_income,
                AVG(expense) AS mean_expense,
                AVG(CASE WHEN income_rank IN ((participants + 1) DIV 2, (participants + 2) DIV 2)
                    THEN income END) AS median_income,
                AVG(CASE WHEN expense_rank IN ((participants + 1) DIV 2, (participants + 2) DIV 2)
                    THEN expense END) AS median_expense, NULL AS total
            FROM ordered
            HAVING COUNT(*) >= @minimum
            UNION ALL
            SELECT kind, category, COUNT(DISTINCT user_id), NULL, NULL, NULL, NULL, SUM(amount)
            FROM activity
            WHERE CAST(category AS BINARY) IN (KEY_PARAMETERS)
            GROUP BY kind, category
            HAVING COUNT(DISTINCT user_id) >= @minimum
            ORDER BY kind, participants DESC, total DESC, category;
            """.Replace("KEY_PARAMETERS", string.Join(", ", categoryKeys.Select((_, index) => $"@key{index}")));
        command.Parameters.AddWithValue("@currency", currency);
        command.Parameters.AddWithValue("@start", period.Start);
        command.Parameters.AddWithValue("@end", period.End);
        command.Parameters.AddWithValue("@minimum", MinimumParticipants);
        for (var index = 0; index < categoryKeys.Length; index++)
            command.Parameters.AddWithValue($"@key{index}", categoryKeys[index]);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return Results.NoContent();

        var participants = reader.GetInt32(2);
        var meanIncome = reader.GetDecimal(3);
        var meanExpense = reader.GetDecimal(4);
        var medianIncome = reader.GetDecimal(5);
        var medianExpense = reader.GetDecimal(6);
        var income = new List<ReportCategory>();
        var expense = new List<ReportCategory>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var categories = reader.GetInt32(0) == (int)EntryKind.Income ? income : expense;
            categories.Add(new(reader.GetString(1), reader.GetDecimal(7)));
        }

        return Results.Ok(new CommunityReport(participants, meanIncome, medianIncome, meanExpense,
            medianExpense, income.ToArray(), expense.ToArray()));
    }
}
