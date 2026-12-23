using System.Text.Json;

namespace MoneyManagement.Api;

internal sealed record LedgerSnapshot(Guid Revision, JsonElement Ledger);
internal sealed record LedgerWrite(Guid Revision, Guid? ExpectedRevision, JsonElement Ledger);

internal interface ILedgerStore
{
    ValueTask<LedgerSnapshot?> FindAsync(Guid userId, CancellationToken cancellationToken);

    // Compare and write atomically. A null expectation permits creation only.
    ValueTask<bool> TrySaveAsync(Guid userId, LedgerSnapshot snapshot, Guid? expectedRevision,
        CancellationToken cancellationToken);
}
