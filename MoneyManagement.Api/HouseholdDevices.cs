using System.Security.Claims;
using System.Security.Cryptography;
using MySqlConnector;

namespace MoneyManagement.Api;

internal sealed record HouseholdDevice(Guid DeviceId, string Label, DateTimeOffset ExpiresAt);
internal sealed record HouseholdInvite(string Code, DateTimeOffset ExpiresAt);
internal sealed record JoinHousehold(string? Code, string? Label);

internal sealed class HouseholdDevices(MySqlDataSource dataSource)
{
    public const string Owner = "Owner";
    public const string Contributor = "Contributor";
    public const string OwnerPolicy = "household-owner";

    public static void Map(WebApplication app)
    {
        var owner = app.MapGroup("/api/household").RequireAuthorization(OwnerPolicy);
        owner.MapGet("/devices", async (ClaimsPrincipal user, HouseholdDevices devices, CancellationToken ct) =>
            Results.Ok(await devices.ListAsync(AccountId(user), ct)));
        owner.MapPost("/invite", async (ClaimsPrincipal user, HttpRequest request, HouseholdDevices devices,
            CancellationToken ct) =>
        {
            var invite = await devices.InviteAsync(AccountId(user), SessionAuthenticationHandler.ReadTokenHash(request)!, ct);
            return invite is null ? Results.Conflict() : Results.Ok(invite);
        }).RequireRateLimiting("credentials");
        owner.MapDelete("/devices/{deviceId:guid}", async (Guid deviceId, ClaimsPrincipal user, HouseholdDevices devices,
            CancellationToken ct) =>
        {
            await devices.RevokeAsync(AccountId(user), deviceId, ct);
            return Results.NoContent();
        });
        app.MapPost("/api/household/join", async (JoinHousehold input, HouseholdDevices devices, CancellationToken ct) =>
        {
            var code = input.Code?.Trim();
            var label = input.Label?.Trim();
            if (code is not { Length: 32 } || !code.All(char.IsAsciiHexDigit) || label is not { Length: > 0 and <= 64 })
                return Results.BadRequest();
            var session = await devices.JoinAsync(Convert.FromHexString(code), label, ct);
            return session is null ? Results.Unauthorized() : Results.Ok(session);
        }).RequireRateLimiting("credentials");
    }

    public static Guid AccountId(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public async Task<Guid?> FindAccountAsync(byte[] tokenHash, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT user_id FROM household_devices WHERE token_hash = @token AND expires_at > UTC_TIMESTAMP(6)
            """;
        command.Parameters.AddWithValue("@token", tokenHash);
        var id = await command.ExecuteScalarAsync(ct);
        return id is string user ? Guid.Parse(user) : id as Guid?;
    }

    private async Task<HouseholdInvite?> InviteAsync(Guid account, byte[] tokenHash, CancellationToken ct)
    {
        var code = RandomNumberGenerator.GetBytes(16);
        var expires = DateTimeOffset.UtcNow.AddMinutes(15);
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO household_invites (user_id, code_hash, expires_at)
            SELECT s.user_id, @code, @expires FROM account_sessions AS s
            JOIN ledgers AS l ON l.user_id = s.user_id
            WHERE s.user_id = @user AND s.token_hash = @token AND s.expires_at > UTC_TIMESTAMP(6)
            ON DUPLICATE KEY UPDATE code_hash = @code, expires_at = @expires
            """;
        command.Parameters.AddWithValue("@user", account.ToString("D"));
        command.Parameters.AddWithValue("@token", tokenHash);
        command.Parameters.AddWithValue("@code", SHA256.HashData(code));
        command.Parameters.AddWithValue("@expires", expires.UtcDateTime);
        return await command.ExecuteNonQueryAsync(ct) > 0 ? new(Convert.ToHexString(code), expires) : null;
    }

    private async Task<SessionResponse?> JoinAsync(byte[] code, string label, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var token = RandomNumberGenerator.GetBytes(32);
        var expires = DateTimeOffset.UtcNow.AddDays(90);
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT i.user_id, a.username
            FROM household_invites AS i JOIN accounts AS a ON a.user_id = i.user_id
            WHERE i.code_hash = @code AND i.expires_at > UTC_TIMESTAMP(6) FOR UPDATE
            """;
        command.Parameters.AddWithValue("@code", SHA256.HashData(code));
        Guid account;
        string username;
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct))
                return null;
            account = reader.GetGuid(0);
            username = reader.GetString(1);
        }

        command.CommandText = """
            DELETE FROM household_invites WHERE code_hash = @code;
            INSERT INTO household_devices (device_id, user_id, token_hash, label, expires_at)
            VALUES (@id, @user, @token, @label, @expires)
            """;
        command.Parameters.AddWithValue("@id", id.ToString("D"));
        command.Parameters.AddWithValue("@user", account.ToString("D"));
        command.Parameters.AddWithValue("@token", SHA256.HashData(token));
        command.Parameters.AddWithValue("@label", label);
        command.Parameters.AddWithValue("@expires", expires.UtcDateTime);
        await command.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        return new(account, username, Convert.ToHexString(token), expires, id);
    }

    private async Task<List<HouseholdDevice>> ListAsync(Guid account, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT device_id, label, expires_at FROM household_devices
            WHERE user_id = @user AND expires_at > UTC_TIMESTAMP(6) ORDER BY label, device_id
            """;
        command.Parameters.AddWithValue("@user", account.ToString("D"));
        await using var reader = await command.ExecuteReaderAsync(ct);
        var devices = new List<HouseholdDevice>();
        while (await reader.ReadAsync(ct))
            devices.Add(new(reader.GetGuid(0), reader.GetString(1), new DateTimeOffset(reader.GetDateTime(2), TimeSpan.Zero)));
        return devices;
    }

    private async Task RevokeAsync(Guid account, Guid device, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM household_devices WHERE user_id = @user AND device_id = @device";
        command.Parameters.AddWithValue("@user", account.ToString("D"));
        command.Parameters.AddWithValue("@device", device.ToString("D"));
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task EndSessionAsync(byte[] tokenHash, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM household_devices WHERE token_hash = @token";
        command.Parameters.AddWithValue("@token", tokenHash);
        await command.ExecuteNonQueryAsync(ct);
    }
}
