using Microsoft.Win32;
using System.Text.Json;
namespace UpdateController;

public static class OperationJournal
{
    const string Path = @"SOFTWARE\UpdateController\Operations";
    const int Limit = 200;
    public static void Write(OperationRecord operation)
    {
        if (!Guid.TryParse(operation.Id, out _)) throw new ArgumentException("Invalid operation identity.");
        using var log = Registry.LocalMachine.CreateSubKey(Path, true);
        log.SetValue(operation.Id, Protocol.Serialize(operation)); log.Flush();
        using var state = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\UpdateController", true);
        state.SetValue("LastOperation", Protocol.Serialize(operation)); state.Flush();
        Prune();
    }
    public static OperationRecord[] ReadAll()
    {
        var records = new List<OperationRecord>();
        using var log = Registry.LocalMachine.OpenSubKey(Path);
        if (log != null) foreach (var name in log.GetValueNames())
        {
            var record = Parse(log.GetValue(name) as string);
            if (record != null) records.Add(record);
        }
        using var state = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\UpdateController");
        var legacy = Parse(state?.GetValue("LastOperation") as string);
        if (legacy != null && records.All(r => r.Id != legacy.Id)) records.Add(legacy);
        return records.OrderByDescending(r => r.StartedAt).ToArray();
    }
    public static OperationRecord? Parse(string? json)
    {
        try {
            var record = json == null ? null : JsonSerializer.Deserialize<OperationRecord>(json, Protocol.Json);
            return record != null && Guid.TryParse(record.Id, out _) && !string.IsNullOrEmpty(record.Action) &&
                !string.IsNullOrEmpty(record.State) && DateTimeOffset.TryParse(record.StartedAt, out _) && record.Results != null &&
                record.Results.All(r => r != null && r.Id != null && r.Title != null && r.Result != null) ? record : null;
        }
        catch (JsonException) { return null; }
    }
    public static string FailureState(Exception ex) => ex is RejectedException ? "rejected" : "uncertain";
    public static string[] Excess(IEnumerable<KeyValuePair<string, OperationRecord>> records)
    {
        var all = records.ToArray();
        return all.OrderBy(r => Unresolved(r.Value)).ThenBy(r => DateTimeOffset.Parse(r.Value.StartedAt)).Take(Math.Max(0, all.Length - Limit)).Select(r => r.Key).ToArray();
    }
    static bool Unresolved(OperationRecord record) => record.State is "running" or "uncertain";
    static void Prune()
    {
        try
        {
            using var log = Registry.LocalMachine.OpenSubKey(Path, true);
            if (log == null || log.ValueCount <= Limit) return;
            var records = new List<KeyValuePair<string, OperationRecord>>();
            foreach (var name in log.GetValueNames()) if (Parse(log.GetValue(name) as string) is { } record) records.Add(new(name, record));
            foreach (var name in Excess(records)) log.DeleteValue(name, false);
        }
        catch { } // Housekeeping must never fail or change the outcome of an operation.
    }
    public static OperationRecord[] ObserveRecent(IEnumerable<OperationRecord> records, Func<OperationRecord, OperationRecord> observe) 
    {
        // Each observation queries Windows, so older unresolved records are listed as stored.
        int remaining = 10;
        return records.Select(r => Unresolved(r) && r.Action is "install" or "download" && remaining-- > 0 ? observe(r) : r).ToArray();
    }
    // Observation is separate from the recorded outcome: another updater may have installed the package.
    public static OperationRecord Observe(OperationRecord record, Func<OperationResult, string> observe) => record with {
        Results = record.Results.Select(r => r with { ObservedState = observe(r) }).ToArray()
    };
}
