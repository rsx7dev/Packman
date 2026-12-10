using System.IO;
using System.Text.RegularExpressions;

namespace Packman.Helpers;

/// <summary>Reads facts from a package's bundled PSAppDeployToolkit module manifest.</summary>
public static partial class PsadtManifest
{
    [GeneratedRegex(@"(?m)^\s*ModuleVersion\s*=\s*['""]([^'""]+)['""]")]
    private static partial Regex ModuleVersionLine();

    [GeneratedRegex(@"(?ms)^\s*FunctionsToExport\s*=\s*@\((.*?)\)")]
    private static partial Regex FunctionsToExportBlock();

    [GeneratedRegex(@"(?mi)^function\s+([A-Za-z][\w-]*)")]
    private static partial Regex TopLevelFunction();

    /// <summary>
    /// The ModuleVersion of &lt;applicationFolder&gt;/PSAppDeployToolkit/PSAppDeployToolkit.psd1,
    /// or null when the file is missing, unreadable or holds no valid version. The manifest is
    /// parsed as text, not run, and a commented-out line does not count.
    /// </summary>
    public static string? ReadModuleVersion(string applicationFolder)
    {
        try
        {
            var path = Path.Combine(applicationFolder, "PSAppDeployToolkit", "PSAppDeployToolkit.psd1");
            var match = ModuleVersionLine().Match(File.ReadAllText(path));
            return match.Success && Version.TryParse(match.Groups[1].Value, out _) ? match.Groups[1].Value : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// The FunctionsToExport of the same manifest: the PSADT functions this package can really
    /// call. Null when the file is missing or unreadable, or the list cannot be found.
    /// </summary>
    public static string[]? ReadExportedFunctions(string applicationFolder)
    {
        try
        {
            var path = Path.Combine(applicationFolder, "PSAppDeployToolkit", "PSAppDeployToolkit.psd1");
            var block = FunctionsToExportBlock().Match(File.ReadAllText(path));
            if (!block.Success) return null;
            var names = Regex.Matches(block.Groups[1].Value, @"['""]([A-Za-z]+-ADT\w+)['""]").Select(m => m.Groups[1].Value).ToArray();
            return names.Length > 0 ? names : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Functions defined at the top of the package's PSAppDeployToolkit.Extensions.psm1, where a
    /// team adds its own. Its manifest exports '*', so the module file is read (not run); a
    /// function counts when its definition starts a line. Empty when the file is missing or unreadable.
    /// </summary>
    public static string[] ReadExtensionFunctions(string applicationFolder)
    {
        try
        {
            var path = Path.Combine(applicationFolder, "PSAppDeployToolkit.Extensions", "PSAppDeployToolkit.Extensions.psm1");
            return File.Exists(path)
                ? TopLevelFunction().Matches(File.ReadAllText(path)).Select(m => m.Groups[1].Value).Distinct().ToArray()
                : [];
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }
}
