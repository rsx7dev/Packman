using System.IO;
using System.IO.Compression;

namespace Packman.Helpers;

/// <summary>Zip archives picked as a package source: what installers they hold, and unpacking them.</summary>
public static class ZipSource
{
    public static bool IsZip(string path) =>
        Path.GetExtension(path.Trim()).Equals(".zip", StringComparison.OrdinalIgnoreCase);

    public static bool IsInstaller(string name) =>
        Path.GetExtension(name).ToLowerInvariant() is ".msi" or ".exe";

    /// <summary>The MSI and EXE files in the archive, as paths relative to its root.</summary>
    public static IReadOnlyList<string> Installers(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        return SourceInstallers.Order(zip.Entries.Where(e => IsInstaller(e.Name)).Select(e => e.FullName.Replace('/', '\\')));
    }

    /// <summary>Extracts the whole archive into <paramref name="destination"/>, overwriting.</summary>
    public static void Extract(string zipPath, string destination, CancellationToken ct = default)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var target = TargetPath(destination, entry);
            if (entry.Name.Length == 0) { Directory.CreateDirectory(target); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    /// <summary>Extracts one entry into a new temp folder and returns the file's path, so its details can be read.</summary>
    public static string ExtractToTemp(string zipPath, string entryPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var entry = zip.Entries.FirstOrDefault(e => e.FullName.Replace('/', '\\').Equals(entryPath, StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException($"{entryPath} is not in {zipPath}.");
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Packman", Guid.NewGuid().ToString("N"))).FullName;
        var target = Path.Combine(folder, entry.Name);
        entry.ExtractToFile(target);
        return target;
    }

    // An entry named "..\..\x" must not land outside the folder being filled.
    private static string TargetPath(string destination, ZipArchiveEntry entry)
    {
        var root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(Path.Combine(root, entry.FullName));
        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"The zip holds an entry that would be written outside the package: {entry.FullName}");
        return target;
    }
}
