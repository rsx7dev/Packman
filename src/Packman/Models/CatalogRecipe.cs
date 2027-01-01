using System.Text.Json.Serialization;

namespace Packman.Models;

/// <summary>The Catalog's search list: one line per application.</summary>
public sealed record CatalogIndex(int Schema, string Generated, List<CatalogEntry> Apps);

/// <summary>One row of the Catalog list.</summary>
public sealed record CatalogEntry(string Id, string Name, string Publisher, string Version, string Tier, List<string> Architectures)
{
    [JsonIgnore] public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    [JsonIgnore] public string TierLabel => CatalogTier.Label(Tier);
    [JsonIgnore] public bool IsImproved => Tier != CatalogTier.Ready;

    /// <summary>The architectures Packman can package, in the order it offers them.</summary>
    [JsonIgnore] public IReadOnlyList<string> Packageable => Architectures.Where(CatalogRecipe.CanPackage).ToList();
    [JsonIgnore] public string ArchitectureText => string.Join(" · ", Packageable);

    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{Name}, {Publisher}, {Version}, {TierLabel}";
}

/// <summary>How far a recipe has been checked.</summary>
public static class CatalogTier
{
    public const string Ready = "ready", Curated = "curated", Verified = "verified";

    public static string Label(string tier) => tier switch
    {
        Verified => "Verified",
        Curated => "Curated",
        _ => "Ready",
    };

    public static string Explain(string tier) => tier switch
    {
        Verified => "Someone installed, detected and removed this version.",
        Curated => "Generated from WinGet and improved by hand. Not tested.",
        _ => "Generated from WinGet. Documented values, not tested.",
    };
}

/// <summary>
/// What Packman needs to package one application: its installers, switches, uninstall and
/// detection. A recipe is data only and never carries script.
/// </summary>
public sealed record CatalogRecipe(int Schema, string Id, string Name, string Publisher, string Version, string Tier,
    List<CatalogInstaller> Installers)
{
    public string Notes { get; init; } = "";
    public List<CatalogProcess> CloseProcesses { get; init; } = [];

    public static bool CanPackage(string architecture) => architecture is "x64" or "x86";
}

public sealed record CatalogProcess(string Name)
{
    public string Description { get; init; } = "";
}

public sealed record CatalogInstaller(string Architecture, string Type, string Url, string Sha256,
    CatalogInstall Install, CatalogUninstall Uninstall, CatalogDetection Detection)
{
    public string Scope { get; init; } = "";

    /// <summary>The installer's path inside the downloaded zip, when it comes in one.</summary>
    public string FileInArchive { get; init; } = "";

    [JsonIgnore] public bool IsMsi => Type is "msi" or "wix";
    [JsonIgnore] public bool IsUserScope => Scope == "user";
}

public sealed record CatalogInstall(string Arguments, string Source);

/// <summary>Method is "msi", "uninstallString" or "file"; the other fields depend on it.</summary>
public sealed record CatalogUninstall(string Method, string Source)
{
    public string ProductCode { get; init; } = "";
    public string Key { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Path { get; init; } = "";
    public string Arguments { get; init; } = "";
}

/// <summary>Type is "msi", "uninstallKey" or "file"; the other fields depend on it.</summary>
public sealed record CatalogDetection(string Type, string Source)
{
    public string ProductCode { get; init; } = "";
    public string Key { get; init; } = "";
    public string Path { get; init; } = "";
    public string File { get; init; } = "";
    public string Version { get; init; } = "";
    public string Operator { get; init; } = ">=";
}
