using Packman.ViewModels;

namespace Packman.Services;

/// <summary>Lets any page ask the main window to switch pages without holding a reference to it.</summary>
public static class AppNavigation
{
    public const string Settings = "settings";
    public const string SettingsPaths = "settings-paths";
    public const string SettingsDefaults = "settings-defaults";
    public const string SettingsTesting = "settings-testing";
    public const string Upload = "upload";
    public const string Applications = "applications";

    /// <summary>Raised with the page key; MainWindow switches to it.</summary>
    public static event Action<string>? Requested;

    public static void Go(string page) => Requested?.Invoke(page);

    /// <summary>Opens Settings on the Authentication section.</summary>
    public static RelayCommand OpenSettings { get; } = new(() => Go(Settings));

    /// <summary>Opens Settings on Testing, where the Remote test method is chosen.</summary>
    public static RelayCommand OpenTestingSettings { get; } = new(() => Go(SettingsTesting));
}
