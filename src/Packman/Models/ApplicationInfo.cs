namespace Packman.Models;

public class ApplicationInfo
{
    public string Manufacturer { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string InstallContext { get; set; } = "System";
    /// <summary>The installer file, or a folder or zip that holds it.</summary>
    public string SourcesPath { get; set; } = "";

    /// <summary>The source is a zip whose contents go into Files, not the archive itself.</summary>
    public bool UnpackSource { get; set; }

    /// <summary>The installer's path inside Files when the source is a folder or an unpacked zip.</summary>
    public string InstallerFile { get; set; } = "";

    /// <summary>Anything else copied into Files beside the source.</summary>
    public List<ExtraSource> ExtraSources { get; set; } = [];
    public string Architecture { get; set; } = "x64";
    public string Author { get; set; } = "";
    public string MsiProductCode { get; set; } = "";
    public string MsiProductVersion { get; set; } = "";
    public string MsiUpgradeCode { get; set; } = "";

    /// <summary>Silent switches (EXE) or MSI properties (MSI) written into the install command; empty keeps the placeholder.</summary>
    public string InstallArguments { get; set; } = "";
    public string UninstallArguments { get; set; } = "";

    /// <summary>The name of the app's key under Windows' Uninstall registry key, when a Catalog recipe knows it.</summary>
    public string UninstallKey { get; set; } = "";

    /// <summary>Processes PSADT asks the user to close, written to AppProcessesToClose.</summary>
    public List<CatalogProcess> CloseProcesses { get; set; } = [];

    private string _displayName = "";

    /// <summary>Title shown in Intune. Defaults to "Vendor Name Version" until overridden.</summary>
    public string DisplayName
    {
        get => string.IsNullOrWhiteSpace(_displayName) ? $"{Helpers.GroupAssignmentNamer.VendorAndName(Manufacturer, Name)} {Version}".Trim() : _displayName.Trim();
        set => _displayName = value ?? "";
    }

    public bool IsMsiPackage => !string.IsNullOrEmpty(MsiProductCode);

    public string PackageType
    {
        get
        {
            if (IsMsiPackage) return "MSI";
            var installer = string.IsNullOrEmpty(InstallerFile) ? SourcesPath : InstallerFile;
            if (!string.IsNullOrEmpty(installer))
            {
                // By extension too: an MSI whose product code could not be read is still an MSI.
                var ext = System.IO.Path.GetExtension(installer);
                if (ext.Equals(".msi", StringComparison.OrdinalIgnoreCase)) return "MSI";
                if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)) return "EXE";
            }
            return "Unknown";
        }
    }
}
