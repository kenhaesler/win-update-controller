namespace UpdateController;

public interface IPolicyStore
{
    int? ReadValue();
    PolicySnapshot? ReadSnapshot();
    void SaveSnapshot(PolicySnapshot snapshot);
    void WriteValue(int? value);
}

public static class PolicyTransaction
{
    static (int? Value, PolicySnapshot? Snapshot) Read(IPolicyStore store) => RejectedException.Reads(() => (store.ReadValue(), store.ReadSnapshot()));
    public static void Enable(IPolicyStore store)
    {
        var (old, snapshot) = Read(store);
        // Interrupted before applying or after restoring: the original value is in place, so start again with a new backup.
        if (Protocol.IsActive(snapshot) && !(snapshot!.State is "prepared" or "restoring" && Protocol.IsOriginal(snapshot, old)))
        {
            if (old != 1 || snapshot.State == "restoring") throw new RejectedException("The previous policy transaction needs restoration or conflict resolution before enabling again.");
            store.SaveSnapshot(snapshot with { State = "applied" }); return;
        }
        if (old == 1) return; // External policy: never claim ownership or invent a backup.
        snapshot = new PolicySnapshot(old.HasValue, old, "prepared", DateTimeOffset.UtcNow.ToString("O"));
        store.SaveSnapshot(snapshot);
        if (store.ReadValue() != old) throw new Exception("The policy changed during preparation. It has been preserved.");
        store.WriteValue(1);
        if (store.ReadValue() != 1) throw new Exception("Windows did not retain the requested policy. Backup is preserved.");
        store.SaveSnapshot(snapshot with { State = "applied" });
    }
    // Gives up a backup that no longer matches Windows. The current policy value is never touched.
    public static void Discard(IPolicyStore store)
    {
        var (current, snapshot) = Read(store);
        if (!Protocol.PolicyDrift(snapshot, current)) throw new RejectedException("The policy backup can be discarded only after the policy changed outside this app.");
        store.SaveSnapshot(snapshot! with { State = "discarded" });
    }
    public static void Restore(IPolicyStore store)
    {
        var (current, snapshot) = Read(store);
        if (snapshot == null) throw new RejectedException("This app has no policy backup to restore.");
        if (Protocol.IsActive(snapshot) && Protocol.IsOriginal(snapshot, current))
        { store.SaveSnapshot(snapshot with { State = "restored" }); return; }
        if (!Protocol.CanRestore(snapshot, current)) throw new RejectedException("The policy changed outside this app. It has been preserved; automatic restoration is unavailable.");
        store.SaveSnapshot(snapshot with { State = "restoring" });
        if (store.ReadValue() != 1) throw new Exception("The policy changed during restoration. It has been preserved.");
        store.WriteValue(snapshot.Existed ? snapshot.Value : null);
        if (store.ReadValue() != snapshot.Value) throw new Exception("Policy restoration could not be verified. Backup is preserved.");
        store.SaveSnapshot(snapshot with { State = "restored" });
    }
}
