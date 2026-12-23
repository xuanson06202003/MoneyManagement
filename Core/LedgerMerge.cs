using System.Text.Json;

namespace MoneyManagement.Core;

internal static class LedgerMerge
{
    public static FinanceState? Combine(FinanceState baseline, FinanceState local, FinanceState remote)
    {
        // Never add amounts from differently denominated ledgers to the same balance.
        if (local.Settings.Currency != remote.Settings.Currency && (local.HasMoneyData || remote.HasMoneyData))
            return null;

        var before = SnapshotWithoutEntries(baseline);
        var device = SnapshotWithoutEntries(local);
        var cloud = SnapshotWithoutEntries(remote);
        FinanceState shell;
        if (JsonElement.DeepEquals(device, before))
            shell = remote;
        else if (JsonElement.DeepEquals(cloud, before) || JsonElement.DeepEquals(device, cloud))
            shell = local;
        else
            return null;

        if (!TryIndex(baseline.Entries, out var original) || !TryIndex(local.Entries, out var left) ||
            !TryIndex(remote.Entries, out var right))
            return null;

        var merged = new List<LedgerEntry>();
        foreach (var id in left.Keys.Union(right.Keys))
        {
            var old = original.GetValueOrDefault(id);
            var a = left.GetValueOrDefault(id);
            var b = right.GetValueOrDefault(id);
            LedgerEntry? entry;
            if (a == old)
                entry = b;
            else if (b == old || a == b)
                entry = a;
            else
                return null;

            if (entry is not null)
                merged.Add(entry);
        }

        var payments = merged.Where(entry => entry.BillId.HasValue && entry.BillDue.HasValue);
        if (payments.GroupBy(entry => (entry.BillId, entry.BillDue)).Any(group => group.Count() > 1) ||
            payments.Any(entry => shell.Skips.Any(skip => skip.BillId == entry.BillId && skip.Due == entry.BillDue)))
            return null;

        return shell with { Entries = merged.OrderByDescending(entry => entry.Date).ToArray() };
    }

    private static JsonElement SnapshotWithoutEntries(FinanceState value) =>
        JsonSerializer.SerializeToElement(value with { Entries = [] }, FinanceJson.Default.FinanceState);

    private static bool TryIndex(IEnumerable<LedgerEntry> entries, out Dictionary<Guid, LedgerEntry> index)
    {
        index = [];
        foreach (var entry in entries)
        {
            if (entry is null || !index.TryAdd(entry.Id, entry))
                return false;
        }
        return true;
    }
}
