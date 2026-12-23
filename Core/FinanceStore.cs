using System.Text.Json;
using System.Text.Json.Serialization;

namespace MoneyManagement.Core;

[JsonSerializable(typeof(FinanceState))]
[JsonSerializable(typeof(LegacyAccountLedger))]
[JsonSerializable(typeof(LegacySession))]
[JsonSerializable(typeof(SyncLedger))]
internal partial class FinanceJson : JsonSerializerContext;

internal sealed record LegacyAccountLedger(FinanceState? State);
internal sealed record LegacySession([property: JsonPropertyName("user_id")] Guid UserId);
internal sealed record SyncLedger(FinanceState State, Guid? Revision = null, Guid? SyncedRevision = null,
    FinanceState? SyncedState = null)
{
    public bool HasPendingChanges => Revision != SyncedRevision;
    public SyncLedger Edit(FinanceState next) => this with { State = next, Revision = Guid.NewGuid() };
}

internal sealed class FinanceStore(string directory)
{
    private readonly string deviceLedger = Path.Combine(directory, "nhip-ledger.json");
    private readonly string restoredLedger = Path.Combine(directory, "nhip-restored-ledger.json");
    private string CurrentPath => File.Exists(restoredLedger) ? restoredLedger : deviceLedger;

    public FinanceState Load() => Normalize(Read(CurrentPath, FinanceJson.Default.FinanceState));

    public void Save(FinanceState state) => Write(CurrentPath, state, FinanceJson.Default.FinanceState);

    public SyncLedger LoadSyncLedger(string scope, Guid user, AppLanguage language)
    {
        var saved = Read(SyncPath(scope, user), FinanceJson.Default.SyncLedger);
        return saved is null ? new(new FinanceState { Settings = new Settings { Language = language } })
            : saved with { State = Normalize(saved.State) };
    }

    public void SaveSyncLedger(string scope, Guid user, SyncLedger value) =>
        Write(SyncPath(scope, user), value, FinanceJson.Default.SyncLedger);

    public void DeleteSyncLedger(string scope, Guid user)
    {
        var path = SyncPath(scope, user);
        if (File.Exists(path))
            File.Delete(path);
    }

    private string SyncPath(string scope, Guid user) => Path.Combine(directory, "sync", scope, user.ToString("N"), "ledger.json");

    public async Task<FinanceState?> RestoreAccountLedgerAsync(Func<string, Task<string?>> readSession,
        Action<string> forgetSession)
    {
        var accounts = Path.Combine(directory, "accounts");
        if (!Directory.Exists(accounts))
            return null;

        var scopes = Directory.GetDirectories(accounts).Select(Path.GetFileName)
            .OfType<string>().Where(scope => scope.Length == 24 && scope.All(char.IsAsciiHexDigit)).ToArray();
        FinanceState? restored = null;
        if (!File.Exists(restoredLedger))
        {
            string? latest = null;
            foreach (var scope in scopes)
            {
                var session = await readSession($"money-account.{scope}");
                if (session is null || JsonSerializer.Deserialize(session, FinanceJson.Default.LegacySession) is not
                    { UserId: var userId } || userId == Guid.Empty)
                    continue;

                var ledger = Path.Combine(accounts, scope, userId.ToString("N"), "ledger.json");
                if (File.Exists(ledger) && (latest is null || File.GetLastWriteTimeUtc(ledger) > File.GetLastWriteTimeUtc(latest)))
                    latest = ledger;
            }

            if (latest is not null && Read(latest, FinanceJson.Default.LegacyAccountLedger)?.State is { } saved)
            {
                restored = Normalize(saved);
                Write(restoredLedger, restored, FinanceJson.Default.FinanceState);
            }
        }

        foreach (var scope in scopes)
            forgetSession($"money-account.{scope}");

        return restored;
    }

    private static FinanceState Normalize(FinanceState? saved)
    {
        return saved is null ? new FinanceState() : saved with
        {
            Settings = saved.Settings ?? new Settings(),
            Entries = saved.Entries ?? [],
            Bills = saved.Bills ?? [],
            Skips = saved.Skips ?? []
        };
    }

    private static T? Read<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) where T : class
    {
        if (!File.Exists(path))
            return null;

        using var input = File.OpenRead(path);
        return JsonSerializer.Deserialize(input, type)
            ?? throw new JsonException("Không đọc được sổ thu chi.");
    }

    private static void Write<T>(string path, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var pending = path + ".tmp";
        try
        {
            using (var output = File.Create(pending))
            {
                JsonSerializer.Serialize(output, value, type);
                output.Flush(flushToDisk: true);
            }

            File.Move(pending, path, overwrite: true);
        }
        finally
        {
            File.Delete(pending);
        }
    }
}
