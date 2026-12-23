using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace UpdateController;

public record UpdateRef(string Id, int Revision);
public record Request(string Command, UpdateRef[]? Updates = null, string? Action = null, string? ReviewToken = null, bool AcceptLicenses = false, string? Url = null, string[]? KbIds = null, string? OperationId = null, string? RuleId = null, string? HardwareId = null);
public record DriverMetadata(string? HardwareId, string? Model, string? Provider, string? Manufacturer, string? Class, string? VersionDate);
public record DriverRule(string Id, string HardwareId, string Label, string CreatedAt, bool Damaged = false);
public record Package(string Id, int Revision, string Title, string Description, string Category, string[] KbIds, string[] SupportUrls, string Date, decimal Size, bool Downloaded, string Restart, bool Exclusive, bool EulaAccepted, string[] Bundles, bool Hidden = false, bool AutoInstallEligible = false, DriverMetadata? Driver = null, bool Excluded = false);
public record License(string Title, string Text);
public record Review(Package[] Updates, License[] Licenses, string ReviewToken, string Action);
public record PolicySnapshot(bool Existed, int? Value, string State, string CreatedAt);
public record OperationResult(string Id, string Title, string Result, string? Code = null, int? Revision = null, string? ObservedState = null);
public record OperationRecord(string Id, string Action, string State, string StartedAt, string? FinishedAt, OperationResult[] Results, bool RestartRequired, string? Message);

// Thrown only where nothing has been written yet, so the outcome is certain.
public sealed class RejectedException(string message, Exception? inner = null) : Exception(message, inner)
{
    public static T Reads<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception ex) when (ex is not RejectedException) { throw new RejectedException(ex.Message, ex) { HResult = ex.HResult }; }
    }
}
public sealed class PolicyTypeException() : Exception("NoAutoUpdate has an unexpected registry type. Existing data was preserved.");

public static class Protocol
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static string Serialize(object? value) => JsonSerializer.Serialize(value, Json);
    public static void Validate(Request request)
    {
        if (!new[] { "status", "scan", "history", "reconcile", "driverRules", "excludeDriver", "removeDriverRule", "review", "notes", "appRelease", "autoDefender", "download", "install", "hide", "unhide", "enableManual", "restorePolicy", "discardPolicyBackup" }.Contains(request.Command))
            throw new ArgumentException("Unknown operation.");
        if (request.Command == "reconcile" && !Guid.TryParse(request.OperationId, out _)) throw new ArgumentException("Invalid operation identity.");
        if (request.Command == "removeDriverRule" && !Guid.TryParse(request.RuleId, out _)) throw new ArgumentException("Invalid exclusion identity.");
        if (request.Command == "excludeDriver" && request.Updates?.Length != 1) throw new ArgumentException("Select exactly one driver to exclude.");
        if (request.Command == "excludeDriver" && (string.IsNullOrWhiteSpace(request.HardwareId) || request.HardwareId.Length > 1024)) throw new ArgumentException("Review the hardware identity before excluding a driver.");
        if (request.Command is "review" or "download" or "install" or "hide" or "unhide" or "autoDefender" or "excludeDriver")
        {
            if (request.Updates is not { Length: > 0 and <= 100 }) throw new ArgumentException("Select between 1 and 100 update packages.");
            if (request.Updates.Any(x => !Guid.TryParse(x.Id, out _) || x.Revision < 0)) throw new ArgumentException("Invalid update identity.");
            if (request.Updates.DistinctBy(x => x.Id).Count() != request.Updates.Length) throw new ArgumentException("Duplicate update identities.");
        }
        if (request.Command == "review" && request.Action is not ("download" or "install")) throw new ArgumentException("Invalid review action.");
        if (request.Command is "download" or "install" && string.IsNullOrEmpty(request.ReviewToken)) throw new ArgumentException("Review the selected updates first.");
    }
    public static string Fingerprint(Package[] packages, License[] licenses, string action) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Serialize(new { action, packages = packages.OrderBy(x => x.Id), licenses }))));
    public static bool IsActive(PolicySnapshot? snapshot) => snapshot?.State is "prepared" or "applied" or "restoring";
    public static bool IsOriginal(PolicySnapshot snapshot, int? current) => current == (snapshot.Existed ? snapshot.Value : null);
    public static bool CanRestore(PolicySnapshot? snapshot, int? current) => IsActive(snapshot) && (current == 1 || IsOriginal(snapshot!, current) && snapshot!.State != "prepared");
    // An interrupted enable or restore may legitimately be found at the original value.
    public static bool PolicyDrift(PolicySnapshot? snapshot, int? current) => IsActive(snapshot) && current != 1 && !(snapshot!.State is "prepared" or "restoring" && IsOriginal(snapshot, current));
    public static int UninstallPolicyState(PolicySnapshot? snapshot, Func<int?> current)
    {
        try { return IsActive(snapshot) && current() == 1 ? 10 : 0; }
        catch (PolicyTypeException) { return 0; }
    }
    public static bool RequiresElevation(string command) => command is "download" or "install" or "autoDefender" or "hide" or "unhide" or "enableManual" or "restorePolicy" or "discardPolicyBackup" or "excludeDriver" or "removeDriverRule";
    // Win32Exception.HResult is a generic failure; only NativeErrorCode identifies a cancelled UAC prompt.
    public static string ErrorCode(Exception ex)
    {
        for (Exception? e = ex; e != null; e = e.InnerException)
            if (e is Win32Exception { NativeErrorCode: 1223 }) return "0x800704C7";
        return $"0x{ex.HResult:X8}";
    }
    public static string[] SupportUrls(IEnumerable<string> kbIds, IEnumerable<string> windowsUrls) => 
        kbIds.Where(x => x.Length > 0 && x.All(char.IsAsciiDigit)).Select(x => "https://support.microsoft.com/help/" + x).Concat(windowsUrls.Select(SecureMicrosoftUrl)).Distinct().ToArray();
    // Windows still lists http:// addresses for Microsoft pages, which are all served over HTTPS.
    static string SecureMicrosoftUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var parsed) && parsed.Scheme == "http" && parsed.IsDefaultPort &&
        ReleaseNotes.Allowed(new UriBuilder(parsed) { Scheme = "https", Port = -1 }.Uri) ? "https" + url[url.IndexOf(':')..] : url;
    // Package dates are calendar days at midnight. Without a zone, every time zone shows the same day.
    public static string CalendarDate(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Unspecified).ToString("O");
    // WUA history times are UTC but arrive through COM without a kind.
    public static string Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("O");
    public static string Outcome(int code) => code switch { 2 => "Succeeded", 3 => "Succeeded with errors", 4 => "Failed", 5 => "Aborted", _ => "Unknown" };
    // An explicit allowlist avoids localized title matching and broad security classifications.
    public static bool DefenderEligible(string[] kbIds, int type, int reboot, int impact, bool hidden, bool accepted, bool interactive, bool childrenEligible) =>
        kbIds.Length > 0 && kbIds.All(x => x is "2267602" or "4052623") && type == 1 && reboot == 0 && impact is 0 or 1 && !hidden && accepted && !interactive && childrenEligible;
}
