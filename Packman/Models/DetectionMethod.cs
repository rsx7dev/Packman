namespace Packman.Models;

/// <summary>The detection methods Packman can build a Win32 detection rule from.</summary>
public static class DetectionMethod
{
    public const string FileExists = "File exists";
    public const string FileVersion = "File version";
    public const string FileModified = "File date modified";
    public const string FileCreated = "File date created";
    public const string RegistryKey = "Registry key exists";
    public const string MsiProductCode = "MSI product code";
    public const string RegistryValue = "Registry value comparison";
    public const string Script = "PowerShell script";

    public static List<string> All => new() { FileExists, FileVersion, RegistryKey, MsiProductCode };

    /// <summary>
    /// The wizard's choices: the four above, a file's modified or created date, a registry value
    /// compared as text, number or version, and a script.
    /// </summary>
    public static List<string> Wizard => new() { FileExists, FileVersion, FileModified, FileCreated, RegistryKey, RegistryValue, MsiProductCode, Script };

    /// <summary>The four families the wizard shows as tabs, each with its own checks.</summary>
    public const string KindFile = "File", KindRegistry = "Registry", KindMsi = "MSI", KindScript = "Script";

    public static string KindOf(string method) => method switch
    {
        FileExists or FileVersion or FileModified or FileCreated => KindFile,
        RegistryKey or RegistryValue => KindRegistry,
        MsiProductCode => KindMsi,
        _ => KindScript,
    };
}

/// <summary>How a registry value is compared: the label shown, and Graph's detectionType.</summary>
public sealed record RegistryComparison(string Label, string GraphType)
{
    public static IReadOnlyList<RegistryComparison> All { get; } =
    [
        new("Version", "version"),
        new("Text", "string"),
        new("Number", "integer"),
    ];

    public override string ToString() => Label;
}

/// <summary>A comparison operator: the label shown, and Graph's operator value.</summary>
public sealed record DetectionOperator(string Label, string GraphValue, string Symbol, string Phrase)
{
    public static IReadOnlyList<DetectionOperator> All { get; } =
    [
        new("Equal to", "equal", "=", "equal to"),
        new("Not equal to", "notEqual", "≠", "not equal to"),
        new("Greater than or equal to", "greaterThanOrEqual", "≥", "at least"),
        new("Greater than", "greaterThan", ">", "greater than"),
        new("Less than or equal to", "lessThanOrEqual", "≤", "at most"),
        new("Less than", "lessThan", "<", "less than"),
    ];

    /// <summary>The same operators read as dates: on or after, before…</summary>
    public string DatePhrase => GraphValue switch
    {
        "equal" => "exactly",
        "notEqual" => "not",
        "greaterThanOrEqual" => "on or after",
        "greaterThan" => "after",
        "lessThanOrEqual" => "on or before",
        _ => "before",
    };

    /// <summary>Intune compares text for equality only.</summary>
    public static IReadOnlyList<DetectionOperator> ForText { get; } = All.Take(2).ToList();

    public override string ToString() => Label;
}

/// <summary>Registry root keys accepted by the Intune registry detection rule.</summary>
public static class RegistryHiveNames
{
    public const string LocalMachine = "HKEY_LOCAL_MACHINE";

    public static IReadOnlyList<string> All { get; } = new[]
    {
        LocalMachine,
        "HKEY_CURRENT_USER",
        "HKEY_CLASSES_ROOT",
        "HKEY_USERS",
        "HKEY_CURRENT_CONFIG",
    };

    private static readonly (string Short, string Long)[] ShortNames =
    [
        ("HKLM", LocalMachine), ("HKCU", "HKEY_CURRENT_USER"), ("HKCR", "HKEY_CLASSES_ROOT"),
        ("HKU", "HKEY_USERS"), ("HKCC", "HKEY_CURRENT_CONFIG"),
    ];

    /// <summary>
    /// Joins a hive and a sub-key into the keyPath Graph expects. A sub-key pasted whole from
    /// regedit or PowerShell ("Computer\HKEY_LOCAL_MACHINE\SOFTWARE\X", "HKLM:\SOFTWARE\X")
    /// already names its hive: that hive is used and not repeated.
    /// </summary>
    public static string Combine(string hive, string subKey)
    {
        var key = subKey.Trim().Trim('\\');
        if (key.StartsWith("Computer\\", StringComparison.OrdinalIgnoreCase)) key = key["Computer\\".Length..];

        var cut = key.IndexOf('\\');
        var first = (cut < 0 ? key : key[..cut]).TrimEnd(':');
        var named = All.FirstOrDefault(h => h.Equals(first, StringComparison.OrdinalIgnoreCase))
                    ?? ShortNames.FirstOrDefault(n => n.Short.Equals(first, StringComparison.OrdinalIgnoreCase)).Long;
        if (named != null)
        {
            hive = named;
            key = cut < 0 ? "" : key[(cut + 1)..].Trim('\\');
        }
        return string.IsNullOrEmpty(key) ? hive : $"{hive}\\{key}";
    }
}

/// <summary>Checks on hand-typed detection values. Intune accepts a malformed one and then never detects the app.</summary>
public static partial class DetectionInput
{
    [System.Text.RegularExpressions.GeneratedRegex(@"^(?:\{(?<g>[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})\}|(?<g>[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}))$")]
    private static partial System.Text.RegularExpressions.Regex Guid();

    [System.Text.RegularExpressions.GeneratedRegex(@"^\d+(\.\d+){0,3}$")]
    private static partial System.Text.RegularExpressions.Regex Version();

    public const string ProductCodeProblem = "The MSI product code must be a GUID like {12345678-ABCD-1234-ABCD-1234567890AB}.";
    public const string VersionProblem = "The version must be one to four numbers separated by dots, like 1.2.3.4.";
    public const string IntegerProblem = "The number must be a whole number, like 1 or 42.";

    /// <summary>Whether Intune's integer comparison can read <paramref name="value"/>.</summary>
    public static bool IsInteger(string? value) =>
        long.TryParse(value?.Trim(), System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out _);

    /// <summary>The product code as Windows Installer registers it, "{UPPER-CASE-GUID}", or null when it is not a GUID.</summary>
    public static string? NormalizeProductCode(string? value)
    {
        var match = Guid().Match(value?.Trim() ?? "");
        return match.Success ? "{" + match.Groups["g"].Value.ToUpperInvariant() + "}" : null;
    }

    /// <summary>Whether Intune's version comparison can read <paramref name="value"/>: one to four numeric parts.</summary>
    public static bool IsVersion(string? value) => Version().IsMatch(value?.Trim() ?? "");
}
