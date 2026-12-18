using Packman.Services;

namespace Packman.Models;

/// <summary>
/// Everything one publish to Intune needs. The constructor takes what every app must have;
/// the properties are optional and fall back to Intune's defaults.
/// </summary>
public sealed record PublishRequest(
    ApplicationInfo App,
    string PackagePath,
    List<DetectionRule> DetectionRules,
    string InstallCommand,
    string UninstallCommand,
    string Description,
    string InstallContext)
{
    public string? IconPath { get; init; }
    public IReadOnlyList<SupersedenceLink>? Supersedence { get; init; }

    /// <summary>The per-package and default groups from Settings.</summary>
    public AppSettings.GroupAssignmentConfig? GroupAssignment { get; init; }

    /// <summary>Groups chosen for this package, each with its own intent.</summary>
    public IEnumerable<AssignedGroup>? PickedGroups { get; init; }

    public RequirementInfo? Requirements { get; init; }
    public List<ReturnCodeInfo>? ReturnCodes { get; init; }
    public string? PrivacyUrl { get; init; }
    public string? InformationUrl { get; init; }
    public string? RestartBehavior { get; init; }
    public int? MaxRunTimeMinutes { get; init; }
    public PublishMetadata Metadata { get; init; } = new();
    public AssignmentOptions AssignmentOptions { get; init; } = new();
}
