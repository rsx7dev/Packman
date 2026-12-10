using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Packman.Helpers;

public static class MetadataExtractor
{
    public static (string productName, string companyName, string version) ExtractExeMetadata(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return ("", "", "");

        try
        {
            var vi = FileVersionInfo.GetVersionInfo(exePath);
            var version = PickVersion((vi.ProductVersion ?? vi.FileVersion ?? "").Trim(), Path.GetFileName(exePath));
            return (
                StripVersion(CleanProductName(vi.ProductName ?? ""), version),
                CleanCompanyName(vi.CompanyName ?? ""),
                version
            );
        }
        catch
        {
            return ("", "", "");
        }
    }

    public static string CleanProductName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        return name
            .Replace(" Setup", "", StringComparison.OrdinalIgnoreCase)
            .Replace(" Installer", "", StringComparison.OrdinalIgnoreCase)
            .Replace(" Installation", "", StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

    private static readonly Regex Email = new(@"<?[\w.+-]+@[\w-]+(\.[\w-]+)+>?", RegexOptions.CultureInvariant);
    private static readonly Regex Url = new(@"\(?\b(https?://|www\.)\S+\)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Spaces = new(@"\s{2,}", RegexOptions.CultureInvariant);
    private static readonly Regex VersionToken = new(@"(?<=^|\s)v?(?<v>\d+(\.\d+)+)(?=$|\s)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A vendor as people write it: no e-mail address or web address, which setup files often add.</summary>
    public static string CleanCompanyName(string company)
    {
        if (string.IsNullOrWhiteSpace(company)) return "";
        var cleaned = Url.Replace(Email.Replace(company, " "), " ");
        cleaned = Spaces.Replace(cleaned, " ").Trim().TrimEnd(',', ';', '-', '/').Trim();
        return cleaned.Length > 0 ? cleaned : company.Trim();
    }

    /// <summary>
    /// <paramref name="name"/> without the version it repeats ("7-Zip 24.09 (x64 edition)" with
    /// version 24.09.00.0 gives "7-Zip (x64 edition)"). Only a version that matches
    /// <paramref name="version"/> is taken out, so a "2019" or "365" in a product name stays.
    /// </summary>
    public static string StripVersion(string name, string version)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version)) return name?.Trim() ?? "";
        var full = VersionParts(version);
        if (full.Length == 0) return name.Trim();
        var stripped = VersionToken.Replace(name, m =>
        {
            var parts = VersionParts(m.Groups["v"].Value);
            return parts.Length <= full.Length && parts.SequenceEqual(full.Take(parts.Length)) ? "" : m.Value;
        });
        stripped = Spaces.Replace(stripped, " ").Trim();
        return stripped.Length > 0 ? stripped : name.Trim();
    }

    /// <summary>
    /// The installer's version, or the file name's when it is the same number written with the
    /// dots in place: Notepad++ stamps "8.71" into npp.8.7.1.Installer.x64.exe.
    /// </summary>
    public static string PickVersion(string productVersion, string fileName)
    {
        var fromName = ExtractVersionFromFilename(fileName);
        if (fromName.Length == 0) return productVersion;
        if (productVersion.Length == 0) return fromName;
        static string Digits(string v) => new(v.Where(char.IsDigit).ToArray());
        return Digits(fromName) == Digits(productVersion) && fromName.Count(c => c == '.') > productVersion.Count(c => c == '.')
            ? fromName
            : productVersion;
    }

    private static int[] VersionParts(string version)
    {
        var parts = new List<int>();
        foreach (var piece in version.Trim().TrimStart('v', 'V').Split('.'))
        {
            if (!int.TryParse(piece, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)) return [];
            parts.Add(n);
        }
        return parts.ToArray();
    }

    public static string ExtractNameFromFilename(string filePath)
    {
        var name = Path.GetFileNameWithoutExtension(filePath);
        return name
            .Replace("_setup", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Setup", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_installer", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Installer", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_install", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Install", "", StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

    public static string ExtractVersionFromFilename(string fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return "";
        var match = Regex.Match(fileName, @"(\d+\.){1,}\d+");
        return match.Success ? match.Value : "";
    }

    /// <summary>
    /// Reads the $adtSession hashtable from a v4 script.
    /// Keys: Vendor, AppName, Version, ScriptDate, ScriptAuthor.
    /// </summary>
    public static Dictionary<string, string> ExtractMetadataFromScript(string scriptPath)
    {
        var metadata = new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(scriptPath)) return metadata;

        try
        {
            var script = PsadtScript.Load(scriptPath);
            metadata["Vendor"] = script.Vendor;
            metadata["AppName"] = script.AppName;
            metadata["Version"] = script.AppVersion;
            metadata["ScriptDate"] = script.ScriptDate;
            metadata["ScriptAuthor"] = script.ScriptAuthor;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error extracting metadata from script: {ex.Message}");
        }

        return metadata;
    }
}
