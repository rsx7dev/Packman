using System.IO;

namespace Packman.Helpers;

/// <summary>Finds the MSI and EXE files inside a source folder, so one can be named as the installer.</summary>
public static class SourceInstallers
{
    /// <summary>Paths relative to <paramref name="folder"/>, nearest the root first.</summary>
    public static IReadOnlyList<string> InFolder(string folder)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, MaxRecursionDepth = 3,
            IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint,
        };
        return Order(Directory.EnumerateFiles(folder, "*", options)
            .Where(ZipSource.IsInstaller)
            .Select(f => Path.GetRelativePath(folder, f)));
    }

    /// <summary>Shallowest first, an MSI before an EXE at the same depth: the likeliest main installer leads.</summary>
    public static IReadOnlyList<string> Order(IEnumerable<string> relativePaths) => relativePaths
        .OrderBy(p => p.Count(c => c == '\\'))
        .ThenBy(p => p.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
        .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
        .ToList();
}
