using System.Globalization;

namespace Packman.Models;

/// <summary>What the app page in Intune shows besides name, publisher and version.</summary>
public sealed class PublishMetadata
{
    public string Description { get; init; } = "";
    public string Owner { get; init; } = "";
    public string Developer { get; init; } = "";
    public string Notes { get; init; } = "";
    /// <summary>Ids of tenant app categories (deviceAppManagement/mobileAppCategories).</summary>
    public IReadOnlyList<string> CategoryIds { get; init; } = [];
}

/// <summary>An Intune app category of the connected tenant.</summary>
public sealed class AppCategory : ViewModels.ObservableObject
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";

    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    /// <summary>What a list item reads out to a screen reader.</summary>
    public override string ToString() => Name;
}

/// <summary>
/// Notifications and timing for every assignment a publish makes. Times are UTC, or each device's
/// own clock when <see cref="UseDeviceLocalTime"/> is set.
/// </summary>
public sealed class AssignmentOptions
{
    public string Notifications { get; init; } = DefaultNotifications;
    public DateTime? AvailableFrom { get; init; }
    public DateTime? Deadline { get; init; }
    public bool UseDeviceLocalTime { get; init; }

    public const string DefaultNotifications = "showAll";

    public static IReadOnlyList<(string Label, string Value)> NotificationChoices { get; } =
    [
        ("Show all toast notifications", "showAll"),
        ("Show only restart notifications", "showReboot"),
        ("Hide all toast notifications", "hideAll"),
    ];

    public bool IsDefault => Notifications == DefaultNotifications && AvailableFrom == null && Deadline == null;

    /// <summary>The label of a notifications value; an unknown value reads as the default.</summary>
    public static string NotificationLabel(string? value) =>
        NotificationChoices.FirstOrDefault(c => c.Value == value).Label ?? NotificationChoices[0].Label;

    /// <summary>The Graph value of a notifications label; an unknown label gives the default.</summary>
    public static string NotificationValue(string? label) =>
        NotificationChoices.FirstOrDefault(c => c.Label == label).Value ?? DefaultNotifications;

    /// <summary>Accepted forms of a typed date and time, besides a blank "as soon as possible".</summary>
    public static readonly string[] TimeFormats = ["yyyy-MM-dd HH:mm", "yyyy-MM-dd H:mm", "yyyy-MM-dd"];

    /// <summary>A typed time, or null when blank. False when it cannot be read.</summary>
    public static bool TryParseTime(string? text, out DateTime? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!DateTime.TryParseExact(text.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return false;
        value = DateTime.SpecifyKind(parsed, DateTimeKind.Unspecified);
        return true;
    }

    /// <summary>
    /// The settings block of one assignment. Uninstall takes no install times, and Available
    /// takes no deadline. Null when nothing differs from Intune's defaults for that intent.
    /// </summary>
    public Dictionary<string, object?>? ToGraph(string intent)
    {
        var start = intent is "uninstall" ? null : AvailableFrom;
        var deadline = intent is "required" ? Deadline : null;
        if (Notifications == DefaultNotifications && start == null && deadline == null) return null;

        return new()
        {
            ["@odata.type"] = "#microsoft.graph.win32LobAppAssignmentSettings",
            ["notifications"] = Notifications,
            ["deliveryOptimizationPriority"] = "notConfigured",
            ["restartSettings"] = null,
            ["installTimeSettings"] = start == null && deadline == null ? null : new Dictionary<string, object?>
            {
                ["useLocalTime"] = UseDeviceLocalTime,
                ["startDateTime"] = Wire(start),
                ["deadlineDateTime"] = Wire(deadline),
            },
        };
    }

    // The admin center sends the typed wall time with a Z whichever clock it means.
    private static string? Wire(DateTime? time) =>
        time?.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
