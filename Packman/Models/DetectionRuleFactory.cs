namespace Packman.Models;

/// <summary>Builds the detection rules Packman's pickers can express, one way, in one place.</summary>
public static class DetectionRuleFactory
{
    public const string DefaultVersionOperator = "greaterThanOrEqual";

    // check32BitOn64System makes Intune resolve %ProgramFiles%, System32 and HKLM\SOFTWARE in the
    // 32-bit view. That is right for a 32-bit app and wrong for a 64-bit one, so it follows the
    // package's architecture and is off (the Intune portal's default) when that is not known.
    public static DetectionRule FileExists(string path, string fileOrFolderName, bool is32BitApp = false) => new()
    {
        Type = DetectionRuleType.File,
        Path = path.Trim(),
        FileOrFolderName = fileOrFolderName.Trim(),
        DetectionType = "exists",
        Check32BitOn64System = is32BitApp,
    };

    public static DetectionRule FileVersion(string path, string fileName, string version, string? op = null, bool is32BitApp = false) => new()
    {
        Type = DetectionRuleType.File,
        Path = path.Trim(),
        FileOrFolderName = fileName.Trim(),
        DetectionType = "version",
        CheckVersion = true,
        Operator = string.IsNullOrWhiteSpace(op) ? DefaultVersionOperator : op,
        DetectionValue = version.Trim(),
        Check32BitOn64System = is32BitApp,
    };

    /// <summary>
    /// A file's modified or created date compared with <paramref name="utc"/>. Graph takes the
    /// time as an ISO 8601 UTC string, which is what the Intune admin center sends too.
    /// </summary>
    public static DetectionRule FileDate(string path, string fileName, bool created, string op, DateTime utc, bool is32BitApp = false) => new()
    {
        Type = DetectionRuleType.File,
        Path = path.Trim(),
        FileOrFolderName = fileName.Trim(),
        DetectionType = created ? "createdDate" : "modifiedDate",
        Operator = string.IsNullOrWhiteSpace(op) ? DefaultVersionOperator : op,
        DetectionValue = ToGraphDate(utc),
        Check32BitOn64System = is32BitApp,
    };

    public static string ToGraphDate(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    public static DetectionRule RegistryKeyExists(string hive, string keyPath, string valueName, bool is32BitApp = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hive);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyPath);
        // A blank value name is the documented "the key itself exists" check.
        ArgumentNullException.ThrowIfNull(valueName);

        return new()
        {
            Type = DetectionRuleType.Registry,
            Path = RegistryHiveNames.Combine(hive, keyPath),
            FileOrFolderName = valueName.Trim(),
            DetectionType = "exists",
            Check32BitOn64System = is32BitApp,
        };
    }

    /// <summary>A registry value compared as a version, text or number (<see cref="RegistryComparison.GraphType"/>).</summary>
    public static DetectionRule RegistryValueCompare(string hive, string keyPath, string valueName,
        string graphType, string graphOperator, string value, bool is32BitApp = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hive);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(valueName);
        ArgumentException.ThrowIfNullOrWhiteSpace(graphType);

        return new()
        {
            Type = DetectionRuleType.Registry,
            Path = RegistryHiveNames.Combine(hive, keyPath),
            FileOrFolderName = valueName.Trim(),
            DetectionType = graphType,
            Operator = string.IsNullOrWhiteSpace(graphOperator) ? "equal" : graphOperator,
            DetectionValue = value.Trim(),
            Check32BitOn64System = is32BitApp,
        };
    }

    /// <summary>
    /// A PowerShell detection script. Graph takes the file's bytes base64-encoded; the script
    /// detects the app when it exits 0 and writes something to standard output.
    /// </summary>
    public static DetectionRule Script(byte[] scriptFile, bool runAs32Bit = false, bool enforceSignatureCheck = false)
    {
        ArgumentNullException.ThrowIfNull(scriptFile);
        if (scriptFile.Length == 0) throw new ArgumentException("The detection script is empty.", nameof(scriptFile));

        return new()
        {
            Type = DetectionRuleType.Script,
            ScriptContent = Convert.ToBase64String(scriptFile),
            RunAs32Bit = runAs32Bit,
            EnforceSignatureCheck = enforceSignatureCheck,
        };
    }

    public static DetectionRule Msi(string productCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productCode);

        return new()
        {
            Type = DetectionRuleType.MSI,
            // As Windows Installer registers it; anything that is not a GUID is left for validation to refuse.
            Path = DetectionInput.NormalizeProductCode(productCode) ?? productCode.Trim(),
        };
    }

    /// <summary>
    /// The rule for one of the four <see cref="DetectionMethod"/> choices, from the fields
    /// the pickers collect. Null when the method is unknown.
    /// </summary>
    public static DetectionRule? FromMethod(string method,
        string path, string name, string version, string? versionOperator,
        string hive, string keyPath, string valueName,
        string productCode, bool is32BitApp = false) => method switch
    {
        DetectionMethod.FileExists => FileExists(path, name, is32BitApp),
        DetectionMethod.FileVersion => FileVersion(path, name, version, versionOperator, is32BitApp),
        DetectionMethod.RegistryKey => RegistryKeyExists(hive, keyPath, valueName, is32BitApp),
        DetectionMethod.MsiProductCode => Msi(productCode),
        _ => null,
    };
}
