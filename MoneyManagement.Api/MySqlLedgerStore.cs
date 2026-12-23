using System.Text.Json;
using MySqlConnector;

namespace MoneyManagement.Api;

internal sealed class MySqlLedgerStore(MySqlDataSource dataSource) : ILedgerStore
{
    public async ValueTask<LedgerSnapshot?> FindAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT revision, ledger FROM ledgers WHERE user_id = @userId";
        command.Parameters.AddWithValue("@userId", userId.ToString("D"));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        using var document = JsonDocument.Parse(reader.GetString(1));
        return new LedgerSnapshot(reader.GetGuid(0), document.RootElement.Clone());
    }

    public async ValueTask<bool> TrySaveAsync(Guid userId, LedgerSnapshot snapshot, Guid? expectedRevision,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        if (expectedRevision is Guid expected)
        {
            command.CommandText = """
                UPDATE ledgers SET revision = @revision, ledger = @ledger
                WHERE user_id = @userId AND revision = @expected
                """;
            command.Parameters.AddWithValue("@expected", expected.ToString("D"));
        }
        else
        {
            command.CommandText = "INSERT INTO ledgers (user_id, revision, ledger) VALUES (@userId, @revision, @ledger)";
        }

        command.Parameters.AddWithValue("@userId", userId.ToString("D"));
        command.Parameters.AddWithValue("@revision", snapshot.Revision.ToString("D"));
        command.Parameters.AddWithValue("@ledger", snapshot.Ledger.GetRawText());
        try
        {
            if (await command.ExecuteNonQueryAsync(cancellationToken) == 1)
                return true;
        }
        catch (MySqlException error) when (expectedRevision is null && error.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            // The first upload may have committed before the client lost its response.
        }

        catch (MySqlException error) when (error.ErrorCode == MySqlErrorCode.NoReferencedRow2)
        {
            // An account may be deleted after authentication and before the write.
            return false;
        }

        command.CommandText = """
            SELECT EXISTS(SELECT 1 FROM ledgers WHERE user_id = @userId AND revision = @revision
                AND CAST(ledger AS BINARY) = CAST(@ledger AS BINARY))
            """;
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) == 1;
    }
}
