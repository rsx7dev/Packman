using Microsoft.Win32;
using Packman.Models;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Packman.Services;

/// <summary>
/// Runs a file or registry detection rule against this computer, the way Intune would on a
/// device, so the packager can see whether it matches before publishing. It reads only; it
/// never searches for a rule.
/// </summary>
public static class DetectionLocalCheck
{
    /// <param name="Matches">True or false when the rule could be evaluated, null when it could not.</param>
    /// <param name="Found">The value read here (a version, a date, a registry value), if any.</param>
    public sealed record Result(bool? Matches, string Message, string Found = "");

    public static Result Evaluate(DetectionRule rule)
    {
        try
        {
            return rule.Type switch
            {
                DetectionRuleType.File => File(rule),
                DetectionRuleType.Registry => Registry(rule),
                DetectionRuleType.MSI => Msi(rule),
                _ => new Result(null, "Only file, registry and MSI rules can be checked here."),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            return new Result(null, $"Could not check: {ex.Message}");
        }
    }

    private static Result File(DetectionRule rule)
    {
        // %ProgramFiles% on a 64-bit device is the 64-bit folder unless the rule asks for the 32-bit view.
        var folder = Expand(rule.Path, rule.Check32BitOn64System);
        var full = Path.Combine(folder, rule.FileOrFolderName.Trim());
        var exists = System.IO.File.Exists(full) || Directory.Exists(full);
        switch (rule.DetectionType)
        {
            case "exists":
                return new Result(exists, exists ? $"Found {full}." : $"{full} is not on this computer.");
            case "doesNotExist":
                return new Result(!exists, exists ? $"{full} is on this computer." : $"{full} is not on this computer.");
        }
        if (!System.IO.File.Exists(full))
            return new Result(false, $"{full} is not on this computer.");

        switch (rule.DetectionType)
        {
            case "version":
            {
                var info = FileVersionInfo.GetVersionInfo(full);
                var found = $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}";
                if (!Version.TryParse(Pad(rule.DetectionValue), out var wanted))
                    return new Result(null, $"Its version here is {found}.", found);
                var match = Compare(Version.Parse(found).CompareTo(wanted), rule.Operator);
                return new Result(match, $"Its version here is {found}.", found);
            }
            case "modifiedDate" or "createdDate":
            {
                var created = rule.DetectionType == "createdDate";
                var actual = created ? System.IO.File.GetCreationTimeUtc(full) : System.IO.File.GetLastWriteTimeUtc(full);
                var shown = actual.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                if (!DateTime.TryParse(rule.DetectionValue, CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var wanted))
                    return new Result(null, $"It was {(created ? "created" : "last modified")} {shown} UTC here.", shown);
                // Intune compares to the minute, as the admin center's picker sets it.
                var match = Compare(Truncate(actual).CompareTo(Truncate(wanted)), rule.Operator);
                return new Result(match, $"It was {(created ? "created" : "last modified")} {shown} UTC here.", shown);
            }
            case "sizeInMB":
            {
                var mb = new FileInfo(full).Length / (1024.0 * 1024.0);
                var shown = mb.ToString("0.##", CultureInfo.InvariantCulture);
                if (!double.TryParse(rule.DetectionValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var wanted))
                    return new Result(null, $"It is {shown} MB here.", shown);
                return new Result(Compare(mb.CompareTo(wanted), rule.Operator), $"It is {shown} MB here.", shown);
            }
        }
        return new Result(null, "This check can't be evaluated here.");
    }

    private static Result Registry(DetectionRule rule)
    {
        var (hive, subKey) = Split(rule.Path);
        if (hive == null) return new Result(null, $"Unknown registry hive in {rule.Path}.");
        var view = rule.Check32BitOn64System ? RegistryView.Registry32 : RegistryView.Registry64;
        using var root = RegistryKey.OpenBaseKey(hive.Value, view);
        using var key = subKey.Length == 0 ? root : root.OpenSubKey(subKey);
        var valueName = rule.FileOrFolderName.Trim();
        if (key == null)
            return new Result(rule.DetectionType == "doesNotExist", $"{rule.Path} is not on this computer.");

        object? value = valueName.Length == 0 ? null : key.GetValue(valueName);
        var present = valueName.Length == 0 || value != null;
        switch (rule.DetectionType)
        {
            case "exists":
                return new Result(present, present ? "Found it on this computer." : $"{valueName} is not set under that key here.");
            case "doesNotExist":
                return new Result(!present, present ? "It is on this computer." : "It is not on this computer.");
        }
        if (value == null) return new Result(false, $"{valueName} is not set under that key here.");

        var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        var message = $"{valueName} is {text} here.";
        switch (rule.DetectionType)
        {
            case "string":
                var equal = string.Equals(text, rule.DetectionValue.Trim(), StringComparison.OrdinalIgnoreCase);
                return new Result(rule.Operator == "notEqual" ? !equal : equal, message, text);
            case "integer":
                if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var found)
                    || !long.TryParse(rule.DetectionValue.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var wantedNumber))
                    return new Result(null, message, text);
                return new Result(Compare(found.CompareTo(wantedNumber), rule.Operator), message, text);
            case "version":
                if (!Version.TryParse(Pad(text), out var foundVersion) || !Version.TryParse(Pad(rule.DetectionValue), out var wantedVersion))
                    return new Result(null, message + " That is not a version Intune can compare.", text);
                return new Result(Compare(foundVersion.CompareTo(wantedVersion), rule.Operator), message, text);
        }
        return new Result(null, message, text);
    }

    private static Result Msi(DetectionRule rule)
    {
        var code = rule.Path.Trim();
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = root.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{code}");
            if (key != null)
                return new Result(true, $"{key.GetValue("DisplayName") ?? code} {key.GetValue("DisplayVersion")} is installed here.".Trim(),
                    Convert.ToString(key.GetValue("DisplayVersion"), CultureInfo.InvariantCulture) ?? "");
        }
        return new Result(false, "That product code is not installed on this computer.");
    }

    internal static bool Compare(int order, string op) => op switch
    {
        "notEqual" => order != 0,
        "greaterThan" => order > 0,
        "greaterThanOrEqual" => order >= 0,
        "lessThan" => order < 0,
        "lessThanOrEqual" => order <= 0,
        _ => order == 0,
    };

    private static DateTime Truncate(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0, DateTimeKind.Utc);

    /// <summary>"8.7" → "8.7.0.0", so 8.7 and 8.7.0.0 compare equal, as Intune treats them.</summary>
    internal static string Pad(string version)
    {
        var parts = version.Trim().Split('.', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Count == 0 || parts.Count > 4) return version;
        while (parts.Count < 4) parts.Add("0");
        return string.Join('.', parts);
    }

    private static string Expand(string path, bool use32Bit)
    {
        var p = path.Trim();
        if (use32Bit && Environment.Is64BitOperatingSystem)
        {
            p = p.Replace("%ProgramFiles%", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), StringComparison.OrdinalIgnoreCase);
            p = p.Replace("%CommonProgramFiles%", Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86), StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            // A 32-bit process would expand %ProgramFiles% to the x86 folder; the device's 64-bit agent does not.
            var programFiles = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            p = p.Replace("%ProgramFiles%", programFiles, StringComparison.OrdinalIgnoreCase);
        }
        return Environment.ExpandEnvironmentVariables(p);
    }

    private static (RegistryHive? Hive, string SubKey) Split(string keyPath)
    {
        var path = keyPath.Trim().Trim('\\');
        var cut = path.IndexOf('\\');
        var first = cut < 0 ? path : path[..cut];
        var rest = cut < 0 ? "" : path[(cut + 1)..];
        RegistryHive? hive = first.ToUpperInvariant() switch
        {
            "HKEY_LOCAL_MACHINE" or "HKLM" => RegistryHive.LocalMachine,
            "HKEY_CURRENT_USER" or "HKCU" => RegistryHive.CurrentUser,
            "HKEY_CLASSES_ROOT" or "HKCR" => RegistryHive.ClassesRoot,
            "HKEY_USERS" or "HKU" => RegistryHive.Users,
            "HKEY_CURRENT_CONFIG" or "HKCC" => RegistryHive.CurrentConfig,
            _ => null,
        };
        return (hive, rest);
    }
}
