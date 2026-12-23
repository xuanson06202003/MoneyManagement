using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using MoneyManagement.Core;
using MySqlConnector;

namespace MoneyManagement.Api;

internal sealed record HouseholdEntries(string? Currency, LedgerEntry[]? Entries);

internal static class HouseholdLedger
{
    private static readonly JsonSerializerOptions LedgerJson = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public static void Map(RouteGroupBuilder ledger) =>
        ledger.MapPost("/entries", AppendAsync)
            .RequireAuthorization(policy => policy.RequireRole(HouseholdDevices.Contributor));

    private static async Task<IResult> AppendAsync(HouseholdEntries input, ClaimsPrincipal principal, HttpRequest request,
        MySqlDataSource dataSource, CancellationToken ct)
    {
        var currency = Money.SupportedCurrencies.FirstOrDefault(info => info.Code == input.Currency);
        if (currency is null || input.Entries is not { Length: > 0 and <= 100 } entries ||
            entries.Any(entry => !Valid(entry, currency)) || entries.Select(entry => entry.Id).Distinct().Count() != entries.Length)
            return Results.BadRequest();

        var account = HouseholdDevices.AccountId(principal);
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("@id", account.ToString("D"));
        command.Parameters.AddWithValue("@token", SessionAuthenticationHandler.ReadTokenHash(request)!);
        command.CommandText = """
            SELECT device_id FROM household_devices
            WHERE user_id = @id AND token_hash = @token AND expires_at > UTC_TIMESTAMP(6) FOR UPDATE
            """;
        if (await command.ExecuteScalarAsync(ct) is null)
            return Results.Unauthorized();

        command.CommandText = "SELECT revision, ledger FROM ledgers WHERE user_id = @id FOR UPDATE";
        Guid revision;
        JsonNode ledger;
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct))
                return Results.Conflict();
            revision = reader.GetGuid(0);
            ledger = JsonNode.Parse(reader.GetString(1))!;
        }
        if (ledger["settings"]?["currency"]?.ToString() != currency.Code || ledger["entries"] is not JsonArray existing)
            return Results.Conflict();

        var ids = new Dictionary<Guid, JsonObject>();
        foreach (var node in existing.OfType<JsonObject>())
        {
            if (Guid.TryParse(node["id"]?.ToString(), out var existingId))
                ids.TryAdd(existingId, node);
        }

        var added = 0;
        foreach (var entry in entries)
        {
            if (ids.TryGetValue(entry.Id, out var saved))
            {
                if (saved.Deserialize<LedgerEntry>(LedgerJson) != entry)
                    return Results.Conflict();
                continue;
            }

            existing.Insert(0, JsonSerializer.SerializeToNode(entry, LedgerJson));
            added++;
        }

        var json = JsonSerializer.SerializeToElement(ledger, LedgerJson);
        if (added > 0)
        {
            revision = Guid.NewGuid();
            command.Parameters.AddWithValue("@revision", revision.ToString("D"));
            command.Parameters.AddWithValue("@ledger", json.GetRawText());
            command.CommandText = "UPDATE ledgers SET revision = @revision, ledger = @ledger WHERE user_id = @id";
            await command.ExecuteNonQueryAsync(ct);
        }

        await transaction.CommitAsync(ct);
        return Results.Ok(new LedgerSnapshot(revision, json));
    }

    private static bool Valid(LedgerEntry? entry, CurrencyInfo currency) =>
        entry is { Id: var id, Amount: > 0 and <= 999_999_999_999m, Title: null or { Length: <= 70 },
            Category.Length: > 0 and <= 72, BillId: null, BillDue: null, Kind: EntryKind.Expense or EntryKind.Income } &&
        id != Guid.Empty && entry.Date.Year >= 1900 && entry.Date <= DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1) &&
        decimal.Round(entry.Amount, currency.FractionDigits) == entry.Amount;
}
