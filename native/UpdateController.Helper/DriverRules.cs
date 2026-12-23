using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
namespace UpdateController;
public static class DriverRules
{
    const string Path = @"SOFTWARE\UpdateController\DriverRules";
    public static string Normalize(string value) => value.Trim().ToUpperInvariant();
    public static bool Matches(string? hardwareId, IEnumerable<DriverRule> rules) =>
        !string.IsNullOrWhiteSpace(hardwareId) && rules.Any(r => Normalize(r.HardwareId) == Normalize(hardwareId));
    // A damaged record may have named any device, so it blocks every driver until it is removed.
    public static bool Blocks(DriverMetadata? driver, DriverRule[] rules) => 
        rules.Length > 0 && driver != null && (string.IsNullOrWhiteSpace(driver.HardwareId) || rules.Any(r => r.Damaged) || Matches(driver.HardwareId, rules));
    public static DriverRule Parse(string name, string? json) => TryParse(name, json) ?? new DriverRule(RuleId(name), "", "Damaged exclusion record", "", true);
    static DriverRule? TryParse(string name, string? json)
    {
        try
        {
            var rule = JsonSerializer.Deserialize<DriverRule>(json ?? "", Protocol.Json);
            return rule == null || rule.Damaged || rule.Id != name || !Guid.TryParse(rule.Id, out _) || string.IsNullOrWhiteSpace(rule.HardwareId) || rule.HardwareId.Length > 1024 || rule.Label == null ? null : rule;
        }
        catch (JsonException) { return null; }
    }
    // Damaged values can have any name; removal needs a stable GUID that leads back to it.
    static string RuleId(string name) => Guid.TryParse(name, out _) ? name : new Guid(SHA256.HashData(MemoryMarshal.AsBytes(name.AsSpan())).AsSpan(0, 16)).ToString();
    public static string? ValueName(string id, IEnumerable<string> names) =>
        names.OrderByDescending(n => n.Equals(id, StringComparison.OrdinalIgnoreCase)).FirstOrDefault(n => RuleId(n).Equals(id, StringComparison.OrdinalIgnoreCase));
    public static DriverRule[] Read()
    {
        using var key = Registry.LocalMachine.OpenSubKey(Path);
        if (key == null) return [];
        return key.GetValueNames().Select(name => Parse(name, key.GetValue(name) as string)).ToArray();
    }
    public static DriverRule[] Add(DriverMetadata driver, string label)
    {
        if (string.IsNullOrWhiteSpace(driver.HardwareId) || driver.HardwareId.Length > 1024) throw new RejectedException("Windows did not supply a usable driver hardware identity. Exclude this individual package instead.");
        var rules = RejectedException.Reads(Read);
        if (Matches(driver.HardwareId, rules)) return rules;
        var rule = new DriverRule(Guid.NewGuid().ToString(), Normalize(driver.HardwareId), label, DateTimeOffset.UtcNow.ToString("O"));
        using var key = Registry.LocalMachine.CreateSubKey(Path, true);
        key.SetValue(rule.Id, Protocol.Serialize(rule)); key.Flush();
        return Read();
    }
    public static DriverRule[] Remove(string id)
    {
        if (!Guid.TryParse(id, out _)) throw new ArgumentException("Invalid exclusion identity.");
        using var key = Registry.LocalMachine.OpenSubKey(Path, true);
        if (key != null && ValueName(id, key.GetValueNames()) is { } name) { key.DeleteValue(name, false); key.Flush(); }
        return Read();
    }
}
