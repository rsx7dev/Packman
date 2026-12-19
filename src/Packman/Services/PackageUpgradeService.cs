using Packman.Helpers;
using Packman.Models;
using System.Diagnostics;
using System.IO;

namespace Packman.Services;

/// <summary>
/// Rolls a PSADT v4 package to a new version: copy forward, swap the source file, refresh the script metadata.
/// No template is involved, so the packager's script edits survive.
/// </summary>
public class PackageUpgradeService
{
    private readonly string _baseOutputPath;
    private readonly AppSettings.PackageLayoutConfig _layout;

    public PackageUpgradeService(string baseOutputPath, AppSettings.PackageLayoutConfig layout)
    {
        _baseOutputPath = baseOutputPath;
        _layout = layout;
    }

    public Task<PackageCreationResult> UpgradePackageAsync(
        string existingPackagePath,
        string newVersion,
        string newSourcesPath,
        CancellationToken cancellationToken = default)
        => Task.Run(() => UpgradePackage(existingPackagePath, newVersion, newSourcesPath, cancellationToken), cancellationToken);

    /// <summary>
    /// Where the new version goes: beside the existing version when that package is on the output share,
    /// otherwise wherever the name format in Settings puts it.
    /// </summary>
    private (string AppFolder, string Path) NewVersionFolder(string existingPackagePath, string manufacturer, string appName,
        string newVersion, string architecture)
    {
        var appFolder = Path.GetDirectoryName(Path.GetFullPath(existingPackagePath).TrimEnd('\\', '/'));
        var root = Path.GetFullPath(_baseOutputPath).TrimEnd('\\', '/') + "\\";
        if (appFolder != null && appFolder.Length > root.Length && appFolder.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            var beside = Path.Combine(appFolder, PackagePaths.VersionFolderName(_layout.VersionFolderTemplate, newVersion, architecture));
            PackagePaths.EnsureInside(_baseOutputPath, beside);
            return (appFolder[root.Length..], beside);
        }

        return (PackagePaths.AppFolder(_layout.FolderNameTemplate, manufacturer, appName, _layout.KeepSpacesInFolderName),
                PackagePaths.PackageFolder(_baseOutputPath, _layout.Naming, manufacturer, appName, newVersion, architecture));
    }

    private PackageCreationResult UpgradePackage(string existingPackagePath, string newVersion, string newSourcesPath,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var existingScriptPath = PsadtScript.Find(existingPackagePath)
            ?? throw new FileNotFoundException(
                $"{PsadtLayout.ScriptName} not found in the existing package. Packman upgrades PSADT v4 packages only.");

        var existingApplication = PsadtLayout.ApplicationFolder(existingPackagePath);
        if (!Directory.Exists(existingApplication))
            throw new DirectoryNotFoundException($"Source Application folder not found: {existingApplication}");

        // Validate everything before creating the new folder, so a failure leaves nothing behind.
        if (!File.Exists(newSourcesPath))
            throw new FileNotFoundException($"Source file not found: {newSourcesPath}");

        var existingScript = PsadtScript.Load(existingScriptPath);
        var manufacturer = existingScript.Vendor;
        var appName = existingScript.AppName;
        if (string.IsNullOrWhiteSpace(appName))
            throw new InvalidOperationException("The existing script has no AppName, so the package folder cannot be derived.");

        var (appFolderName, newPackagePath) = NewVersionFolder(existingPackagePath, manufacturer, appName, newVersion, existingScript.AppArch);

        if (Directory.Exists(newPackagePath))
            throw new InvalidOperationException(
                $"Version {newVersion} already exists for {appFolderName}. Delete it first or choose a different version.");

        var newIsMsi = Path.GetExtension(newSourcesPath).Equals(".msi", StringComparison.OrdinalIgnoreCase);
        var oldProductCode = existingScript.MsiProductCode ?? ReadProductCodeFromFiles(existingApplication);
        var newProductCode = newIsMsi ? ReadProductCode(newSourcesPath) : null;
        var newSourceFileName = Path.GetFileName(newSourcesPath);
        var oldSourceFileName = existingScript.InstallerFileName;
        var warnings = new List<string>();

        if (newIsMsi && newProductCode == null)
            warnings.Add("The new MSI's product code could not be read as a GUID, so the script keeps the previous one; set it by hand in Edit script.");

        var referenced = existingScript.SourceFileNames;
        if (oldSourceFileName != null && referenced.Count > 1)
            warnings.Add($"The script uses several files under Files ({string.Join(", ", referenced)}). " +
                $"{oldSourceFileName} was taken as the installer and replaced; the others were left as they are.");

        var oldIsMsi = oldSourceFileName?.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
        if (oldIsMsi is { } wasMsi && wasMsi != newIsMsi)
            warnings.Add($"The installer changed from {(wasMsi ? "MSI" : "EXE")} to {(newIsMsi ? "MSI" : "EXE")}, " +
                "but the install and uninstall commands are still written for the previous kind. Rewrite them in Edit script.");

        try
        {
            // packman.id in Intune\ belongs to the old version's app, so Intune\ starts empty.
            Directory.CreateDirectory(PsadtLayout.IntuneFolder(newPackagePath));
            var optionalFolders = PsadtLayout.OptionalFolders(_layout.IconFolder, _layout.ExtraFolders);
            foreach (var folder in optionalFolders)
                Directory.CreateDirectory(Path.Combine(newPackagePath, folder));

            // Files\ comes across whole: transforms, config and licence files the script
            // references sit there next to the installer. Only the installer is swapped.
            DirectoryCopy.Copy(existingApplication, PsadtLayout.ApplicationFolder(newPackagePath), cancellationToken);

            var files = PsadtLayout.FilesFolder(newPackagePath);
            Directory.CreateDirectory(files);

            if (oldSourceFileName == null)
                warnings.Add("The script names no installer under Files, so the previous one was left next to the new installer; remove it if it is no longer needed.");
            else if (!oldSourceFileName.Equals(newSourceFileName, StringComparison.OrdinalIgnoreCase))
            {
                // The name comes out of the script, which anyone with access to the share can
                // edit: only a plain file name, resolved inside the new Files folder, is deleted.
                var oldInstaller = Path.Combine(files, oldSourceFileName);
                if (Path.GetFileName(oldSourceFileName) != oldSourceFileName ||
                    oldSourceFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    warnings.Add($"'{oldSourceFileName}' is not a plain file name, so the previous installer was not removed from Files.");
                else
                {
                    PackagePaths.EnsureInside(files, oldInstaller);
                    if (File.Exists(oldInstaller)) File.Delete(oldInstaller);
                }
            }

            File.Copy(newSourcesPath, Path.Combine(files, newSourceFileName), true);

            // Icon and the extra folders carry their contents forward when the old version has them.
            foreach (var folder in optionalFolders)
            {
                var previous = Path.Combine(existingPackagePath, folder);
                if (Directory.Exists(previous))
                    DirectoryCopy.Copy(previous, Path.Combine(newPackagePath, folder), cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();

            UpdateScript(newPackagePath, manufacturer, appName, newVersion, oldSourceFileName, newSourceFileName, newIsMsi, oldProductCode, newProductCode);
            return new PackageCreationResult(newPackagePath, warnings);
        }
        catch
        {
            try { PackagePaths.DeleteInside(_baseOutputPath, newPackagePath); }
            catch (Exception cleanup) { Debug.WriteLine($"Could not remove the half-built package: {cleanup.Message}"); }
            throw;
        }
    }

    private void UpdateScript(
        string packagePath, string manufacturer, string appName, string version,
        string? oldSourceFileName, string newSourceFileName, bool newIsMsi, string? oldProductCode, string? newProductCode)
    {
        var scriptPath = PsadtLayout.ScriptPath(packagePath);
        if (!File.Exists(scriptPath))
            throw new FileNotFoundException($"{PsadtLayout.ScriptName} not found: {scriptPath}");

        var script = PsadtScript.Load(scriptPath);
        script.StripSignatureBlock();

        script.Vendor = manufacturer;
        script.AppName = appName;
        script.AppVersion = version;
        script.ScriptDate = PsadtScript.TodayStamp;
        // The package keeps the author it was created with; only a script without one gets today's.
        if (string.IsNullOrWhiteSpace(script.ScriptAuthor)) script.ScriptAuthor = _layout.AuthorFor(null);

        if (oldSourceFileName != null)
            script.ReplaceSourceFileName(oldSourceFileName, newSourceFileName);

        if (!string.IsNullOrEmpty(newProductCode))
        {
            // Only the package's own product code moves; other GUIDs in the script stay.
            script.ReplaceProductCode(oldProductCode, newProductCode);
            script.ReplaceProductCode(PsadtScript.ProductCodePlaceholder, newProductCode);
        }
        else if (!newIsMsi)
        {
            // MSI to EXE: the old code no longer applies, flag it for the packager.
            script.ReplaceProductCode(oldProductCode, PsadtScript.ProductCodePlaceholder);
        }

        script.Save();
    }

    private static string? ReadProductCode(string msiPath)
    {
        try
        {
            var info = MsiInfoService.ExtractMsiInfo(msiPath);
            // Written into the script, so only a real product code is accepted.
            return info.IsValid && PsadtScript.IsProductCode(info.ProductCode) ? info.ProductCode : null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not extract MSI product code from {msiPath}: {ex.Message}");
            return null;
        }
    }

    // Fallback when the script does not name its product code: the old installer itself.
    private static string? ReadProductCodeFromFiles(string applicationFolder)
    {
        var files = Path.Combine(applicationFolder, PsadtLayout.FilesFolderName);
        if (!Directory.Exists(files)) return null;

        return Directory.EnumerateFiles(files, "*.msi")
            .Select(ReadProductCode)
            .FirstOrDefault(code => code != null);
    }
}
