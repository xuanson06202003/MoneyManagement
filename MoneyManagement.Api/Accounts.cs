using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using MySqlConnector;

namespace MoneyManagement.Api;

internal sealed record Account(Guid Id, string Username, string? VerifiedHash = null);
internal sealed record Credentials(string? Username, string? Password);
internal sealed record SessionResponse(Guid UserId, string Username, string Token, DateTimeOffset ExpiresAt, Guid? DeviceId = null);

internal sealed class MySqlAccounts(MySqlDataSource dataSource, IPasswordHasher<Account> hasher)
{
    private static readonly Account Dummy = new(Guid.Empty, "");
    private readonly string dummyHash = hasher.HashPassword(Dummy, Guid.NewGuid().ToString());

    public static string? NormalizeUsername(string? value)
    {
        var name = value?.Trim();
        return name is { Length: >= 3 and <= 32 } && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
            ? name.ToLowerInvariant() : null;
    }

    public async Task<Account?> CreateAsync(string name, string password, CancellationToken cancellationToken)
    {
        var account = new Account(Guid.NewGuid(), name);
        var hash = hasher.HashPassword(account, password);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO accounts (user_id, username, password_hash) VALUES (@id, @name, @hash)";
        command.Parameters.AddWithValue("@id", account.Id.ToString("D"));
        command.Parameters.AddWithValue("@name", name);
        command.Parameters.AddWithValue("@hash", hash);
        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
            return account with { VerifiedHash = hash };
        }
        catch (MySqlException error) when (error.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            return null;
        }
    }

    public async Task<Account?> VerifyAsync(Credentials credentials, CancellationToken cancellationToken)
    {
        var name = NormalizeUsername(credentials.Username);
        if (name is null || credentials.Password is not { Length: > 0 and <= 128 } password)
            return null;

        Account? account = null;
        var hash = dummyHash;
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT user_id, password_hash FROM accounts WHERE username = @name";
            command.Parameters.AddWithValue("@name", name);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                hash = reader.GetString(1);
                account = new Account(reader.GetGuid(0), name, hash);
            }
        }

        return hasher.VerifyHashedPassword(account ?? Dummy, hash, password) == PasswordVerificationResult.Failed
            ? null : account;
    }

    public async Task<string?> FindUsernameAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT username FROM accounts WHERE user_id = @id";
        command.Parameters.AddWithValue("@id", id.ToString("D"));
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    public async Task<SessionResponse?> StartSessionAsync(Account account, CancellationToken cancellationToken)
    {
        var token = RandomNumberGenerator.GetBytes(32);
        var expiry = DateTimeOffset.UtcNow.AddDays(30);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM account_sessions WHERE expires_at <= UTC_TIMESTAMP(6) LIMIT 1000";
        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = """
            INSERT INTO account_sessions (token_hash, user_id, expires_at)
            SELECT @hash, user_id, @expiry FROM accounts WHERE user_id = @id AND password_hash = @verified
            """;
        command.Parameters.AddWithValue("@hash", SHA256.HashData(token));
        command.Parameters.AddWithValue("@id", account.Id.ToString("D"));
        command.Parameters.AddWithValue("@expiry", expiry.UtcDateTime);
        command.Parameters.AddWithValue("@verified", account.VerifiedHash);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1
            ? new SessionResponse(account.Id, account.Username, Convert.ToHexString(token), expiry) : null;
    }

    public async Task<bool> ChangePasswordAsync(Account account, string nextPassword, byte[] currentToken,
        CancellationToken cancellationToken)
    {
        var nextHash = hasher.HashPassword(account, nextPassword);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("@id", account.Id.ToString("D"));
        command.Parameters.AddWithValue("@current", currentToken);
        command.Parameters.AddWithValue("@verified", account.VerifiedHash);
        command.Parameters.AddWithValue("@next", nextHash);
        command.CommandText = """
            UPDATE accounts SET password_hash = @next WHERE user_id = @id AND password_hash = @verified
            AND EXISTS (SELECT 1 FROM account_sessions WHERE user_id = @id AND token_hash = @current
                AND expires_at > UTC_TIMESTAMP(6))
            """;
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            return false;

        command.CommandText = "DELETE FROM account_sessions WHERE user_id = @id AND token_hash <> @current";
        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = "DELETE FROM household_invites WHERE user_id = @id";
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<Guid?> FindSessionAsync(byte[] hash, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT user_id FROM account_sessions WHERE token_hash = @hash AND expires_at > UTC_TIMESTAMP(6)";
        command.Parameters.AddWithValue("@hash", hash);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? reader.GetGuid(0) : null;
    }

    public async Task EndSessionAsync(byte[] hash, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM account_sessions WHERE token_hash = @hash";
        command.Parameters.AddWithValue("@hash", hash);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(Account account, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM accounts WHERE user_id = @id AND password_hash = @verified";
        command.Parameters.AddWithValue("@id", account.Id.ToString("D"));
        command.Parameters.AddWithValue("@verified", account.VerifiedHash);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }
}
