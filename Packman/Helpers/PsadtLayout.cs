using System.IO;

namespace Packman.Helpers;

/// <summary>Fixed file and folder names in a PSADT v4 package. v4 only.</summary>
public static class PsadtLayout
{
    public const string ApplicationFolderName = "Application";
    public const string FilesFolderName = "Files";
    public const string IntuneFolderName = "Intune";
    public const string IconFolderName = "Icon";

    /// <summary>The PSADT module folder inside a template or an Application folder.</summary>
    public const string ToolkitFolderName = "PSAppDeployToolkit";

    /// <summary>PSADT files and the installer; the only folder packed into the .intunewin.</summary>
    public static string ApplicationFolder(string packagePath) => Path.Combine(packagePath, ApplicationFolderName);

    /// <summary>The installer files PSADT deploys.</summary>
    public static string FilesFolder(string packagePath) => Path.Combine(ApplicationFolder(packagePath), FilesFolderName);

    /// <summary>The built .intunewin and packman.id.</summary>
    public static string IntuneFolder(string packagePath) => Path.Combine(packagePath, IntuneFolderName);

    public static string IconFolder(string packagePath) => Path.Combine(packagePath, IconFolderName);

    private static readonly string[] IconExtensions = [".png", ".jpg", ".jpeg"];

    /// <summary>
    /// Makes <paramref name="imagePath"/> (PNG or JPEG) the package's icon: any other icon in
    /// Icon\ is removed, so the one publish uploads is the one chosen. Returns the new file's path.
    /// </summary>
    public static string ReplaceIcon(string packagePath, string imagePath)
    {
        var extension = Path.GetExtension(imagePath).ToLowerInvariant();
        if (!IconExtensions.Contains(extension))
            throw new ArgumentException("An Intune app icon must be a PNG or JPEG image.", nameof(imagePath));

        var folder = IconFolder(packagePath);
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.EnumerateFiles(folder).Where(f => IconExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).ToList())
            File.Delete(old);
        var target = Path.Combine(folder, "icon" + extension);
        File.Copy(imagePath, target, overwrite: true);
        return target;
    }

    /// <summary>The package's icon in Icon\, or null. Every publish path uploads this one file.</summary>
    public static string? FindIcon(string packagePath)
    {
        try
        {
            var folder = IconFolder(packagePath);
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder).FirstOrDefault(f => IconExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string ScriptPath(string packagePath) => Path.Combine(ApplicationFolder(packagePath), ScriptName);

    /// <summary>The package's deployment script, in Application\ or else in the package root; null when it has none.</summary>
    public static string? FindScript(string packagePath)
    {
        if (string.IsNullOrEmpty(packagePath)) return null;
        string[] candidates = [ScriptPath(packagePath), Path.Combine(packagePath, ScriptName)];
        return candidates.FirstOrDefault(File.Exists);
    }

    private static bool HasToolkit(string folder) =>
        File.Exists(Path.Combine(folder, SetupFileName)) && File.Exists(Path.Combine(folder, ScriptName));

    /// <summary>True when the folder is a package: its Application folder (or, without one, the folder itself) holds PSADT.</summary>
    public static bool IsPackage(string packagePath)
    {
        if (string.IsNullOrEmpty(packagePath) || !Directory.Exists(packagePath)) return false;
        var applicationFolder = ApplicationFolder(packagePath);
        return HasToolkit(Directory.Exists(applicationFolder) ? applicationFolder : packagePath);
    }

    /// <summary>The package root, whether the user picked it or its Application folder.</summary>
    public static string PackageRoot(string selectedPath)
    {
        if (string.IsNullOrEmpty(selectedPath) || !HasToolkit(selectedPath)) return selectedPath;
        return Directory.GetParent(selectedPath)?.FullName ?? selectedPath;
    }

    /// <summary>The folders a new package gets beyond Application and Intune: Icon when on, then the extras in order.</summary>
    public static List<string> OptionalFolders(bool iconFolder, IEnumerable<string> extraFolders)
    {
        var folders = new List<string>();
        if (iconFolder) folders.Add(IconFolderName);
        folders.AddRange(extraFolders);
        return folders;
    }

    private const int MaxExtraFolderLength = 64;

    private static readonly char[] InvalidNameChars = ['<', '>', ':', '"', '|', '?', '*'];

    private static readonly string[] ReservedDeviceNames =
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(0, 10).Select(i => $"COM{i}"), .. Enumerable.Range(0, 10).Select(i => $"LPT{i}")];

    /// <summary>
    /// Why <paramref name="name"/> cannot be an extra folder, as one line for the user, or null when it can.
    /// The first failing rule wins; <paramref name="name"/> is expected trimmed.
    /// </summary>
    public static string? ExtraFolderProblem(string name, IEnumerable<string> existing)
    {
        if (name.Length == 0) return "Enter a folder name.";
        if (name.Length > MaxExtraFolderLength) return $"Use at most {MaxExtraFolderLength} characters.";
        if (name.Contains('\\') || name.Contains('/')) return "Use a single folder name, without \\ or /.";
        if (name.IndexOfAny(InvalidNameChars) >= 0 || name.Any(char.IsControl))
            return "A folder name cannot contain < > : \" | ? * or control characters.";
        if (name.EndsWith('.')) return "A folder name cannot end with a dot.";
        var stem = name.Split('.')[0].TrimEnd();
        if (ReservedDeviceNames.Contains(stem, StringComparer.OrdinalIgnoreCase))
            return $"{stem.ToUpperInvariant()} is a reserved Windows name.";
        if (new[] { ApplicationFolderName, IntuneFolderName, IconFolderName }.Contains(name, StringComparer.OrdinalIgnoreCase))
            return $"{name} is already part of every package.";
        if (existing.Contains(name, StringComparer.OrdinalIgnoreCase)) return $"{name} is already in the list.";
        return null;
    }

    /// <summary>Entry point Intune launches; sent as setupFilePath.</summary>
    public const string SetupFileName = "Invoke-AppDeployToolkit.exe";

    /// <summary>Deployment script holding the metadata and install logic.</summary>
    public const string ScriptName = "Invoke-AppDeployToolkit.ps1";

    /// <summary>PSADT's own default; appends no -DeployMode switch.</summary>
    public const string DeployModeDefault = "Auto";

    /// <summary>The -DeployMode values the frontend script accepts, plus Auto for "leave it to PSADT".</summary>
    public static readonly string[] DeployModes = ["Auto", "Interactive", "NonInteractive", "Silent"];

    /// <summary>
    /// Appends -DeployMode to a command line. Auto is the PSADT default so it is left off,
    /// and a command that already sets the switch is used as written.
    /// </summary>
    public static string WithDeployMode(string? command, string deployMode)
    {
        command = (command ?? "").Trim();
        if (deployMode == DeployModeDefault) return command;
        if (command.Contains("-DeployMode", StringComparison.OrdinalIgnoreCase)) return command;
        return $"{command} -DeployMode {deployMode}";
    }
}
