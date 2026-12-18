using System.IO;
using System.IO.Compression;

namespace Packman.Helpers;

/// <summary>A PSADT v4 template handed over as a zip: checked, then unpacked where Packman keeps its own files.</summary>
public static class TemplateZip
{
    /// <summary>Unpacked templates live here, one folder per zip name.</summary>
    public static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packman", "Templates");

    /// <summary>Why the zip cannot be used as a template; null when it holds a PSADT v4 template.</summary>
    public static string? Problem(string zipPath)
    {
        try
        {
            if (!File.Exists(zipPath)) return "This zip does not exist or cannot be reached.";
            using var zip = ZipFile.OpenRead(zipPath);
            if (ScriptEntry(zip) != null) return null;
            return zip.Entries.Any(e => e.Name.StartsWith("Deploy-Application.", StringComparison.OrdinalIgnoreCase))
                ? $"This zip holds a PSADT v3 template (Deploy-Application). Packman builds PSADT v4 packages: choose a v4 template with {PsadtLayout.ScriptName}."
                : $"No {PsadtLayout.ScriptName} in this zip. Choose the PSADT v4 template zip from the PSADT release.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return $"This zip could not be read: {ex.Message}";
        }
    }

    /// <summary>
    /// Unpacks the zip into its own folder under <see cref="Folder"/>, replacing an earlier unpack of the
    /// same name, and returns the folder that holds Invoke-AppDeployToolkit.ps1.
    /// </summary>
    public static string Unpack(string zipPath)
    {
        string inside;
        using (var zip = ZipFile.OpenRead(zipPath))
        {
            var script = ScriptEntry(zip) ?? throw new InvalidDataException(Problem(zipPath));
            inside = Path.GetDirectoryName(script.FullName.Replace('/', Path.DirectorySeparatorChar)) ?? "";
        }

        var destination = Path.Combine(Folder, Path.GetFileNameWithoutExtension(zipPath));
        if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
        ZipSource.Extract(zipPath, destination);
        return Path.Combine(destination, inside);
    }

    // The script nearest the root: a release zip has it at the top, a zipped folder one level down.
    private static ZipArchiveEntry? ScriptEntry(ZipArchive zip) => zip.Entries
        .Where(e => e.Name.Equals(PsadtLayout.ScriptName, StringComparison.OrdinalIgnoreCase))
        .OrderBy(e => e.FullName.Count(c => c is '/' or '\\'))
        .FirstOrDefault();
}
