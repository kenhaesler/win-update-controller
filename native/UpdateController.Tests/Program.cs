using UpdateController;

int tests = 0;
void Assert(bool condition, string message) { tests++; if (!condition) throw new Exception(message); }
void Reject(Request request) { try { Protocol.Validate(request); throw new Exception("Accepted an invalid request"); } catch (ArgumentException) { tests++; } }
Reject(new Request("shell"));
Reject(new Request("autoDefender", []));
Reject(new Request("autoDefender", [new("bad", 1)]));
Protocol.Validate(new Request("appRelease")); tests++;
Assert(Protocol.DefenderEligible(["2267602"], 1, 0, 0, false, true, false, true), "Defender intelligence without restart is eligible");
Assert(Protocol.DefenderEligible(["4052623"], 1, 0, 0, false, true, false, true), "Defender platform without restart is eligible");
foreach (var kb in new string[][] { [], ["1234567"], ["2267602", "1234567"] })
    Assert(!Protocol.DefenderEligible(kb, 1, 0, 0, false, true, false, true), "Unknown/non-Defender packages must be excluded");
foreach (var reboot in new[] { 1, 2, -1, 99 })
    Assert(!Protocol.DefenderEligible(["2267602"], 1, reboot, 0, false, true, false, true), "Only never-reboots metadata permits automation");
Assert(!Protocol.DefenderEligible(["2267602"], 2, 0, 0, false, true, false, true), "Drivers excluded");
Assert(!Protocol.DefenderEligible(["2267602"], 1, 0, 2, false, true, false, true), "Exclusive updates excluded");
Assert(!Protocol.DefenderEligible(["2267602"], 1, 0, 99, false, true, false, true), "Unknown installation impact excluded");
Assert(!Protocol.DefenderEligible(["2267602"], 1, 0, 0, true, true, false, true), "Hidden updates excluded");
Assert(!Protocol.DefenderEligible(["2267602"], 1, 0, 0, false, false, false, true), "Unaccepted terms excluded");
Assert(!Protocol.DefenderEligible(["2267602"], 1, 0, 0, false, true, true, true), "Interactive updates excluded");
Assert(!Protocol.DefenderEligible(["2267602"], 1, 0, 0, false, true, false, false), "Unsafe or unknown bundled components excluded");
Reject(new Request("download", [new("bad' or IsInstalled=0", 1)], ReviewToken:"x"));
Reject(new Request("install", []));
var identity = new UpdateRef(Guid.NewGuid().ToString(), 1);
foreach (var command in new[] { "hide", "unhide" })
{
    Reject(new Request(command, []));
    Reject(new Request(command, [new("bad' or IsInstalled=0", 1)]));
    Reject(new Request(command, [identity, identity]));
    Reject(new Request(command, [identity with { Revision = -1 }]));
    Reject(new Request(command, Enumerable.Range(0, 101).Select(_ => new UpdateRef(Guid.NewGuid().ToString(), 1)).ToArray()));
    Protocol.Validate(new Request(command, [identity])); tests++;
}
Reject(new Request("install", [identity]));
Reject(new Request("review", [identity, identity], Action:"install"));
Reject(new Request("review", [identity], Action:"reboot"));
Protocol.Validate(new Request("status")); tests++;
Protocol.Validate(new Request("review", [identity], Action:"download")); tests++;
var snap = new PolicySnapshot(false, null, "applied", "2026-01-01");
Assert(Protocol.CanRestore(snap, 1), "App-owned policy must be restorable");
Assert(!Protocol.CanRestore(snap, 0), "Externally modified policy must be preserved");
Assert(!Protocol.CanRestore(snap with { Existed = true, Value = 0 }, null), "Externally removed policy must be preserved");
Assert(Protocol.CanRestore(snap, null), "An applied policy already back at its original value can be closed");
Assert(Protocol.CanRestore(snap with { State = "restoring" }, null) && !Protocol.CanRestore(snap with { State = "prepared" }, null), "Interrupted restore can finish; an enable that never applied has nothing to restore");
Assert(!Protocol.CanRestore(snap with { State = "discarded" }, 1), "Discarded backup cannot be restored");
var saved = new PolicySnapshot(true, 0, "applied", "2026-01-01");
Assert(Protocol.PolicyDrift(saved, null) && Protocol.PolicyDrift(saved, 9) && Protocol.PolicyDrift(saved, 0) && !Protocol.PolicyDrift(saved, 1), "Applied policy drifts whenever manual mode is gone");
foreach (var state in new[] { "prepared", "restoring" })
{
    Assert(!Protocol.PolicyDrift(saved with { State = state }, 0) && !Protocol.PolicyDrift(saved with { State = state }, 1), "Interrupted transaction at its original or applied value is not drift");
    Assert(Protocol.PolicyDrift(saved with { State = state }, 9) && Protocol.PolicyDrift(saved with { State = state }, null), "Outside change during an interrupted transaction is drift");
}
Assert(!Protocol.PolicyDrift(null, 9) && !Protocol.PolicyDrift(saved with { State = "restored" }, 9) && !Protocol.PolicyDrift(saved with { State = "discarded" }, 9), "Only active snapshots drift");
foreach (var state in new[] { "prepared", "applied", "restoring" })
    Assert(Protocol.UninstallPolicyState(saved with { State = state }, () => 1) == 10 && Protocol.UninstallPolicyState(saved with { State = state }, () => 0) == 0 && Protocol.UninstallPolicyState(saved with { State = state }, () => null) == 0, "Uninstall offers restore only while manual mode is set");
Assert(Protocol.UninstallPolicyState(null, () => 1) == 0 && Protocol.UninstallPolicyState(saved with { State = "restored" }, () => 1) == 0, "Uninstall offers no restore without an active backup");
Assert(Protocol.UninstallPolicyState(saved, () => throw new PolicyTypeException()) == 0, "Unexpected registry type is not restorable");
Protocol.Validate(new Request("discardPolicyBackup")); tests++;
Assert(Protocol.RequiresElevation("discardPolicyBackup") && Protocol.RequiresElevation("restorePolicy") && !Protocol.RequiresElevation("status"), "Policy changes require elevation");
var cancelled = new System.ComponentModel.Win32Exception(1223);
Assert(Protocol.ErrorCode(cancelled) == "0x800704C7" && Protocol.ErrorCode(new Exception("outer", new Exception("middle", cancelled))) == "0x800704C7", "Cancelled UAC prompt has a language-independent code");
Assert(Protocol.ErrorCode(new System.ComponentModel.Win32Exception(5)) == "0x80004005" && Protocol.ErrorCode(new IOException("x")) == "0x80131620", "Other errors keep their HResult");
Assert(Protocol.SupportUrls(["890830", "bad", ""], ["http://support.microsoft.com", "https://support.microsoft.com/help/890830", "http://support.microsoft.com"]).SequenceEqual(["https://support.microsoft.com/help/890830", "https://support.microsoft.com"]), "KB page comes first, then distinct Windows links");
Assert(Protocol.SupportUrls([], ["http://example.test"]).SequenceEqual(["http://example.test"]), "Packages without a KB keep Windows links");
Assert(Protocol.SupportUrls([], ["http://support.microsoft.com/select/?target=hub", "http://microsoft.com.evil.test/", "http://user@microsoft.com/", "http://support.microsoft.com:8080/", "not a url"]).SequenceEqual(["https://support.microsoft.com/select/?target=hub", "http://microsoft.com.evil.test/", "http://user@microsoft.com/", "http://support.microsoft.com:8080/", "not a url"]), "Only official Microsoft links are upgraded to HTTPS");
Assert(Protocol.CalendarDate(new DateTime(2026, 12, 8)) == "2026-12-08T00:00:00.0000000", "Package dates carry no zone, so no time zone shifts the day");
Assert(Protocol.Utc(new DateTime(2026, 12, 23, 0, 30, 0)) == "2026-12-23T00:30:00.0000000Z", "Windows Update dates are already UTC");
Assert(!Protocol.CanRestore(snap with { State = "restored" }, 1), "Old backup must not overwrite later policies");
var package = new Package(identity.Id, 1, "Package", "Description", "Security", [], [], "2026-01-01", 12, false, "Required", false, false, []);
var token = Protocol.Fingerprint([package], [], "download");
Assert(token != Protocol.Fingerprint([package], [], "install"), "Review must bind action");
Assert(token != Protocol.Fingerprint([package with { Revision = 2 }], [], "download"), "Review must bind revision");
Assert(token != Protocol.Fingerprint([package with { Bundles = ["new component"] }], [], "download"), "Review must bind bundles");
Assert(token != Protocol.Fingerprint([package], [new License("terms", "changed terms")], "download"), "Review must bind license terms");
foreach (int? original in new int?[] { null, 0, 2, -1 })
{
    var store = new FakeStore { Value = original };
    PolicyTransaction.Enable(store);
    Assert(store.Value == 1 && store.Snapshot?.Value == original, "Enable preserves original value");
    PolicyTransaction.Enable(store);
    Assert(store.Snapshot?.Value == original, "Repeated enable must not overwrite original backup");
    PolicyTransaction.Restore(store);
    Assert(store.Value == original && store.Snapshot?.State == "restored", "Restore exact prior value/absence");
}
var external = new FakeStore { Value = 1 };
PolicyTransaction.Enable(external);
Assert(external.Snapshot == null, "Externally configured policy must not be owned");
var interrupted = new FakeStore { Value = 0, FailAfterWrite = true };
try { PolicyTransaction.Enable(interrupted); } catch (IOException) { }
Assert(interrupted.Value == 1 && interrupted.Snapshot?.State == "prepared", "Backup survives crash after policy write");
interrupted.FailAfterWrite = false;
PolicyTransaction.Enable(interrupted);
Assert(interrupted.Snapshot?.Value == 0, "Enable recovery preserves original backup");
interrupted.FailAfterWrite = true;
try { PolicyTransaction.Restore(interrupted); } catch (IOException) { }
Assert(interrupted.Value == 0 && interrupted.Snapshot?.State == "restoring", "Restore crash leaves recovery journal");
interrupted.FailAfterWrite = false;
PolicyTransaction.Restore(interrupted);
Assert(interrupted.Snapshot?.State == "restored", "Restore recovery is idempotent");
var restoredEarly = new FakeStore { Value = 0, Snapshot = new PolicySnapshot(true, 0, "restoring", "2026-01-01") };
PolicyTransaction.Enable(restoredEarly);
Assert(restoredEarly.Value == 1 && restoredEarly.Snapshot is { State: "applied", Value: 0 }, "An interrupted restore that reached the original value does not block enabling");
var changed = new FakeStore { Value = 0 };
PolicyTransaction.Enable(changed); changed.Value = 9;
try { PolicyTransaction.Restore(changed); throw new InvalidOperationException("Did not preserve external change"); } catch (Exception ex) when (ex is not InvalidOperationException) { }
Assert(changed.Value == 9, "External changes preserved");
foreach (int? original in new int?[] { null, 0 })
{
    var unapplied = new FakeStore { Value = original, Snapshot = new(original.HasValue, original, "prepared", "old") };
    PolicyTransaction.Enable(unapplied);
    Assert(unapplied.Value == 1 && unapplied.Snapshot is { State: "applied", CreatedAt: not "old" } && unapplied.Snapshot.Value == original, "An enable that never applied starts again with a new backup");
    foreach (var state in new[] { "prepared", "applied", "restoring" })
    {
        var closed = new FakeStore { Value = original, Snapshot = new(original.HasValue, original, state, "old"), FailAfterWrite = true };
        PolicyTransaction.Restore(closed);
        Assert(closed.Value == original && closed.Snapshot?.State == "restored" && closed.Writes == 0, "Already original value is closed without a policy write");
    }
}
foreach (var state in new[] { "prepared", "applied", "restoring" }) foreach (int? value in new int?[] { null, 9 })
{
    var drifted = new FakeStore { Value = value, Snapshot = saved with { State = state } };
    foreach (var attempt in new Action<IPolicyStore>[] { PolicyTransaction.Enable, PolicyTransaction.Restore })
        Assert(Thrown(() => attempt(drifted)) is RejectedException && drifted.Snapshot == saved with { State = state } && drifted.Writes == 0, "Drift is refused before anything is written");
    PolicyTransaction.Discard(drifted);
    Assert(drifted.Value == value && drifted.Writes == 0 && drifted.Snapshot == saved with { State = "discarded" }, "Discard preserves the outside value");
    PolicyTransaction.Enable(drifted);
    Assert(drifted.Value == 1 && drifted.Snapshot is { State: "applied" } && drifted.Snapshot.Value == value, "Enable after discard backs up the current value");
}
foreach (var store in new[] { new FakeStore { Value = 1, Snapshot = saved }, new FakeStore { Value = 0, Snapshot = saved with { State = "prepared" } }, new FakeStore { Value = 0, Snapshot = saved with { State = "restoring" } }, new FakeStore { Value = 9, Snapshot = saved with { State = "restored" } }, new FakeStore { Value = 9 } })
{
    var before = store.Snapshot;
    Assert(Thrown(() => PolicyTransaction.Discard(store)) is RejectedException && store.Snapshot == before && store.Writes == 0, "Discard is refused without drift");
}
Assert(Thrown(() => PolicyTransaction.Restore(new FakeStore { Value = 1 })) is RejectedException, "Missing backup is a certain rejection");
Assert(Thrown(() => PolicyTransaction.Enable(new FakeStore { Value = 0, FailAfterWrite = true })) is IOException, "Failure after a write begins is not a rejection");
Assert(OperationJournal.FailureState(new RejectedException("x")) == "rejected" && OperationJournal.FailureState(new IOException("x")) == "uncertain" && OperationJournal.FailureState(new Exception("x", new RejectedException("y"))) == "uncertain", "Only certain rejections are journalled as rejected");
var wrapped = Thrown(() => RejectedException.Reads<int>(() => throw new IOException("read failed")));
Assert(wrapped is RejectedException && wrapped.Message == "read failed" && Protocol.ErrorCode(wrapped) == "0x80131620", "Failed preliminary reads are rejections with their original message and code");
var html = "<h1>KB1234 update</h1><h2>Improvements</h2><p>Fixes an application startup failure.</p><script>evil()</script><h2>Known issues</h2><p>A driver may fail.</p><h2>How to install</h2><p>Not a change.</p>";
var notes = ReleaseNotes.Parse(html, "https://support.microsoft.com/help/1234", ["1234"]);
Assert(notes.Sections.Length == 2 && !notes.Sections.Any(x => x.Text.Contains("evil") || x.Text.Contains("Not a change")), "Extract only relevant plain-text sections");
Assert(ReleaseNotes.Parse(html, "https://support.microsoft.com/help/1234", ["9999"]).Sections.Length == 0, "Reject mismatched KB source");
Assert(!ReleaseNotes.Allowed(new Uri("https://microsoft.com.evil.test")) && !ReleaseNotes.Allowed(new Uri("https://support.microsoft.com:9443")), "Reject untrusted origin and nonstandard ports");
Notes Parsed(string body) => ReleaseNotes.Parse("<h1>KB1234 update</h1>" + body, "https://support.microsoft.com/help/1234", ["1234"]);
var nested = Parsed("<h2>Known issues</h2><h3>BitLocker</h3><p>Recovery key may be required.</p><h3>Printing</h3><p>Some printers may stop working.</p><h2>How to install</h2><h3>Steps</h3><p>Not a change at all.</p>");
Assert(nested.Sections.Length == 1 && nested.Sections[0].Text == "BitLocker\n\nRecovery key may be required.\n\nPrinting\n\nSome printers may stop working.", "Nested headings keep their content in the recognised section");
var named = Parsed("<h2>Known issues</h2><h3>Summary</h3><p>Overview of open issues.</p><h3>Printing</h3><p>Some printers may stop working.</p>");
Assert(named.Sections.Length == 1 && named.Sections[0].Heading == "Known issues" && named.Sections[0].Text.Contains("Overview of open") && named.Sections[0].Text.Contains("Some printers"), "Known issues keeps every h3 below it, whatever its name");
var repeated = Parsed("<h2>Known issues</h2><h3>Status</h3><p>First issue is open.</p><h3>Status</h3><p>Second issue is open.</p><p>Second issue is open.</p>");
Assert(repeated.Sections.FirstOrDefault()?.Text == "Status\n\nFirst issue is open.\n\nStatus\n\nSecond issue is open.", "Repeated subheadings are kept while duplicate paragraphs are not");
var siblings = Parsed("<h2>Summary</h2><p>General summary text.</p><h3>Known issues</h3><p>A driver may fail.</p><h3>Prerequisites</h3><p>Not a change at all.</p>");
Assert(siblings.Sections.Length == 2 && siblings.Sections[1] is { Heading: "Known issues", Text: "A driver may fail." }, "Recognised h3 starts its own section and an unmatched h3 ends it");
string Long(char c, int length) => "<p>" + new string(c, length) + "</p>";
Assert(!nested.Truncated && !Parsed("<h2>Summary</h2>" + Long('a', 6000) + Long('b', 6000)).Truncated, "Complete notes are not marked truncated");
Assert(Parsed("<h2>Summary</h2>" + Long('a', 6001)).Truncated, "Cut paragraph is reported");
Assert(Parsed("<h2>Summary</h2>" + Long('a', 6000) + Long('b', 6000) + Long('c', 20)).Truncated, "Cut section is reported");
string Many(int count) => string.Concat(Enumerable.Range(0, count).Select(i => $"<h2>Fixes {i}</h2><p>Something was fixed.</p>"));
Assert(!Parsed(Many(8)).Truncated && Parsed(Many(9)) is { Truncated: true, Sections.Length: 8 }, "Dropped sections are reported");
Assert(Protocol.Serialize(Parsed(Many(9))).Contains("\"truncated\":true"), "Truncation is part of the UI contract");
var pipeName = "UpdateController-Test-" + Guid.NewGuid().ToString("N");
using (var server = HelperPipe.CreateServer(pipeName))
using (var client = new System.IO.Pipes.NamedPipeClientStream(".", pipeName, System.IO.Pipes.PipeDirection.InOut))
using (var account = System.Security.Principal.WindowsIdentity.GetCurrent())
{
    var connection = server.WaitForConnectionAsync();
    client.Connect(5000);
    connection.GetAwaiter().GetResult();
    HelperPipe.VerifyServerAccount(client);
    var security = System.IO.Pipes.PipesAclExtensions.GetAccessControl(server);
    Assert(account.User!.Equals(security.GetOwner(typeof(System.Security.Principal.SecurityIdentifier))), "Pipe owner must be account SID, regardless of elevation token owner");
    var rules = security.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier));
    Assert(security.AreAccessRulesProtected && rules.Count == 1 && rules[0]!.IdentityReference.Equals(account.User), "Only the same account receives pipe access");
    var write = Task.Run(() => client.WriteByte(42));
    Assert(server.ReadByte() == 42, "Authenticated pipe transfers messages");
    write.GetAwaiter().GetResult();
}
Reject(new Request("reconcile", OperationId: "bad' or IsInstalled=1"));
Protocol.Validate(new Request("reconcile", OperationId: Guid.NewGuid().ToString())); tests++;
var journalRecord = new OperationRecord(Guid.NewGuid().ToString(), "install", "uncertain", "2026-10-04T12:00:00Z", null,
    [new OperationResult(identity.Id, "Package", "Pending", Revision: 1)], true, "Interrupted");
var persisted = OperationJournal.Parse(Protocol.Serialize(journalRecord));
Assert(persisted?.Results[0].Revision == 1 && persisted.State == "uncertain", "Journal roundtrip preserves exact identity and uncertainty");
var observation = OperationJournal.Observe(journalRecord, r => r.Id == identity.Id && r.Revision == 1 ? "Currently installed" : "Unknown");
Assert(observation.State == "uncertain" && observation.Results[0].Result == "Pending" && observation.Results[0].ObservedState == "Currently installed", "Current installation evidence never rewrites an uncertain historical outcome");
Assert(journalRecord.Results[0].ObservedState == null, "Read-only observation does not mutate a stored record");
Assert(OperationJournal.Parse("{bad") == null && OperationJournal.Parse("{}") == null, "Incomplete journal records are ignored safely");
var legacyJson = Protocol.Serialize(new { id = journalRecord.Id, action = "install", state = "completed", startedAt = journalRecord.StartedAt, results = new[] { new { id = identity.Id, title = "Package", result = "Succeeded" } }, restartRequired = false });
Assert(OperationJournal.Parse(legacyJson)?.Results[0].Revision == null, "Legacy results retain unknown revision rather than guessing retry identity");
Reject(new Request("excludeDriver", [], HardwareId: "PCI\\VEN_TEST"));
Reject(new Request("excludeDriver", [identity], HardwareId: ""));
Reject(new Request("removeDriverRule", RuleId: "bad\\registry\\path"));
Protocol.Validate(new Request("excludeDriver", [identity], HardwareId: "PCI\\VEN_TEST")); tests++;
var driverRule = new DriverRule(Guid.NewGuid().ToString(), "PCI\\VEN_1234&DEV_5678", "Display", "2026-10-04");
Assert(DriverRules.Matches(" pci\\ven_1234&dev_5678 ", [driverRule]), "Device rules normalize exact IDs across replacement identities and capitalization");
Assert(!DriverRules.Matches("PCI\\VEN_1234&DEV_5678&SUBSYS_OTHER", [driverRule]), "No prefix/wildcard matching that expands device scope");
Assert(!DriverRules.Matches(null, [driverRule]), "Unknown hardware identity does not claim a confirmed match");
Assert(DriverRules.Parse(driverRule.Id, Protocol.Serialize(driverRule)) == driverRule, "Valid exclusion is read unchanged");
foreach (var (name, json) in new (string, string?)[] { (driverRule.Id, "{bad"), (driverRule.Id, null), (driverRule.Id, "null"), (driverRule.Id, "{}"), ("not a guid", "{bad"), ("", null), ("other", Protocol.Serialize(driverRule)), (driverRule.Id, Protocol.Serialize(driverRule with { HardwareId = " " })) })
{
    DriverRule? damaged = null;
    try { damaged = DriverRules.Parse(name, json); } catch (System.Text.Json.JsonException) { }
    Assert(damaged is { Damaged: true, HardwareId: "", Label: "Damaged exclusion record" }, "Damaged record is listed instead of failing");
    Protocol.Validate(new Request("removeDriverRule", RuleId: damaged!.Id)); tests++;
    Assert(DriverRules.ValueName(damaged.Id, [Guid.NewGuid().ToString(), "unrelated", name]) == name && damaged == DriverRules.Parse(name, json), "Stable identity maps back to exactly the damaged value");
    Assert(!Guid.TryParse(name, out _) || damaged.Id == name, "GUID value names are kept");
    Assert(DriverRules.Blocks(new("PCI\\OTHER", null, null, null, null, null), [damaged]) && !DriverRules.Blocks(null, [damaged]), "Damaged record blocks every driver and no other package");
}
Assert(DriverRules.ValueName(Guid.NewGuid().ToString(), ["not a guid", driverRule.Id]) == null, "Unknown rule removes nothing");
Assert(DriverRules.Blocks(new(driverRule.HardwareId, null, null, null, null, null), [driverRule]) && DriverRules.Blocks(new(null, null, null, null, null, null), [driverRule]) && !DriverRules.Blocks(new("PCI\\OTHER", null, null, null, null, null), [driverRule]) && !DriverRules.Blocks(new(null, null, null, null, null, null), []), "Healthy rules block only matching or unidentified drivers");
Assert(Protocol.Serialize(driverRule with { Damaged = true }).Contains("\"damaged\":true"), "Damage is part of the UI contract");
KeyValuePair<string, OperationRecord> Entry(int minute, string state, string action = "install") => new($"{state}{minute}", journalRecord with { State = state, Action = action, StartedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(minute).ToString("O") });
Assert(OperationJournal.Excess(Enumerable.Range(0, 200).Select(i => Entry(i, "completed"))).Length == 0, "Journal at its limit is kept");
Assert(OperationJournal.Excess(Enumerable.Range(0, 5).Select(i => Entry(i, "uncertain")).Concat(Enumerable.Range(5, 197).Reverse().Select(i => Entry(i, i == 5 ? "rejected" : "completed")))).SequenceEqual(["rejected5", "completed6"]), "Oldest finished records go first, even when older ones are unresolved");
Assert(OperationJournal.Excess(Enumerable.Range(0, 201).Select(i => Entry(i, i % 2 == 0 ? "running" : "uncertain")).Append(Entry(300, "completed"))).SequenceEqual(["completed300", "running0"]), "Unresolved records go only when they alone exceed the limit");
var observed = new List<string>();
var history = Enumerable.Range(0, 15).Select(i => Entry(100 - i, i % 2 == 0 ? "uncertain" : "running").Value).Prepend(Entry(200, "uncertain", "enableManual").Value).Prepend(Entry(201, "completed").Value).ToArray();
var listed = OperationJournal.ObserveRecent(history, r => { observed.Add(r.StartedAt); return r with { Message = "observed" }; });
Assert(listed.Length == 17 && observed.SequenceEqual(history.Skip(2).Take(10).Select(r => r.StartedAt)) && listed.Skip(12).All(r => r.Message != "observed"), "Only the ten most recent unresolved update operations query Windows");
Assert(Protocol.Fingerprint([package with { Driver = new DriverMetadata("id", null, null, null, null, null) }], [], "install") != Protocol.Fingerprint([package with { Excluded = true }], [], "install"), "Review fingerprints bind driver metadata and exclusion state");
var progressTask = new FakeAsyncTask();
var reports = new List<ProgressSnapshot>();
var servicingResult = AsyncServicing.Run(progressTask, "download", [package], Guid.NewGuid().ToString(), reports.Add, _ => progressTask.Job.Step++);
Assert((string)servicingResult == "done" && progressTask.Ended && progressTask.Job.Cleaned, "Async operation collects the final result and cleans up exactly once");
Assert(reports.Count == 2 && reports[0].Index == 1 && reports[0].Title == "Package" && reports[0].BytesDownloaded == 1024 && reports[0].TotalBytes == 2048, "Progress includes the current exact package and COM byte estimates");
var lostUiTask = new FakeAsyncTask();
Assert((string)AsyncServicing.Run(lostUiTask, "install", [package], Guid.NewGuid().ToString(), _ => throw new IOException("UI disconnected"), _ => lostUiTask.Job.Step++) == "done", "Lost progress delivery never interrupts servicing");
var unknownTask = new FakeAsyncTask { UnknownProgress = true };
var unknownReports = new List<ProgressSnapshot>();
AsyncServicing.Run(unknownTask, "download", [package], Guid.NewGuid().ToString(), unknownReports.Add, _ => unknownTask.Job.Step++);
Assert(unknownReports.All(r => r.Percent == null && r.Title == null), "Missing Windows progress remains indeterminate");
var dispatch = System.Runtime.InteropServices.Marshal.GetIDispatchForObject(new UpdateCallback());
Assert(dispatch != IntPtr.Zero, "Callback exposes the COM automation dispatch interface required by asynchronous WUA");
System.Runtime.InteropServices.Marshal.Release(dispatch);
Console.WriteLine($"Passed {tests} protocol, pipe security, transaction recovery, and source-extraction assertions. No Windows settings changed.");

static Exception? Thrown(Action action) { try { action(); return null; } catch (Exception ex) { return ex; } }

class FakeStore : IPolicyStore
{
    public int? Value;
    public PolicySnapshot? Snapshot;
    public bool FailAfterWrite;
    public int Writes;
    public int? ReadValue() => Value;
    public PolicySnapshot? ReadSnapshot() => Snapshot;
    public void SaveSnapshot(PolicySnapshot snapshot) => Snapshot = snapshot;
    public void WriteValue(int? value) { Writes++; Value = value; if (FailAfterWrite) throw new IOException("Simulated process failure"); }
}
public class FakeAsyncTask
{
    public FakeAsyncJob Job = new();
    public bool Ended;
    public bool UnknownProgress { set => Job.UnknownProgress = value; }
    public FakeAsyncJob BeginDownload(object progress, object completed, object? state) => Job;
    public FakeAsyncJob BeginInstall(object progress, object completed, object? state) => Job;
    public string EndDownload(object job) { Ended = true; return "done"; }
    public string EndInstall(object job) { Ended = true; return "done"; }
}
public class FakeAsyncJob
{
    public int Step;
    public bool Cleaned, UnknownProgress;
    public bool IsCompleted => Step >= 2;
    public object GetProgress() => UnknownProgress ? throw new Exception("No COM progress") : new { CurrentUpdateIndex = 0, PercentComplete = 25, CurrentUpdatePercentComplete = 50, TotalBytesDownloaded = "1024", TotalBytesToDownload = "2048" };
    public void CleanUp() => Cleaned = true;
}
