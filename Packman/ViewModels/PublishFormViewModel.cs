using Packman.Helpers;
using Packman.Models;
using Packman.Services;
using System.Collections.ObjectModel;

namespace Packman.ViewModels;

/// <summary>
/// What the wizard's Configure step and the standalone Upload page share: sign-in state, deploy mode,
/// requirements, return codes and the publish run.
/// </summary>
public abstract class PublishFormViewModel : ObservableObject
{
    private readonly SettingsService _settingsService;

    protected PublishFormViewModel(SettingsService settingsService, IntuneAuthService auth)
    {
        _settingsService = settingsService;
        Auth = auth;

        AddReturnCodeCommand = new RelayCommand(AddReturnCode);
        RestoreDefaultsCommand = new RelayCommand(ResetToSettings);
        OverrideRequirementsCommand = new RelayCommand(() => OverrideRequirements = true);
        ReturnCodes.CollectionChanged += (_, _) => RaiseAll(nameof(InheritedReturnCodesText));
        ApplyIntuneDefaults();
    }

    protected AppSettings Settings => _settingsService.Settings;
    protected IntuneAuthService Auth { get; }

    // ── Sign-in state ───────────────────────────────────
    public bool IsSignedIn => Auth.IsSignedIn;
    public bool IsNotSignedIn => !Auth.IsSignedIn;
    public string SignedInUser => Auth.SignedInUser ?? "";
    public string TenantName => Auth.TenantName;

    /// <summary>Signed in, or app-registration mode, which connects on its own when the publish starts.</summary>
    public bool CanAttemptPublish => Auth.IsSignedIn || Settings.AuthMode == AuthMode.AppRegistration;
    public bool ShowSignInCallout => !CanAttemptPublish;

    // ── Deploy mode and install commands ────────────────
    public const string DeployModeDefault = PsadtLayout.DeployModeDefault;

    public IReadOnlyList<string> DeployModes => PsadtLayout.DeployModes;

    private string _selectedDeployMode = DeployModeDefault;
    /// <summary>Deploy mode baked into the install and uninstall command lines.</summary>
    public string SelectedDeployMode
    {
        get => _selectedDeployMode;
        set => Set(ref _selectedDeployMode, value, [nameof(DeployModeHint), nameof(InstallCommandPreview), nameof(UninstallCommandPreview)]);
    }

    public string DeployModeHint => _selectedDeployMode switch
    {
        "Interactive" => "For attended testing. Intune deployments must not require user interaction.",
        "NonInteractive" => "Does not wait for user input; PSADT may show progress when a user session is available.",
        "Silent" => "No dialogs at all.",
        _ => "PSADT selects the mode from the session and toolkit configuration. Use Silent for unattended Intune deployment.",
    };

    /// <summary>The command lines the upload sends: Settings ▸ Intune defaults with the deploy mode applied.</summary>
    public string InstallCommandPreview => PsadtLayout.WithDeployMode(Settings.IntuneDefaults.InstallCommand, _selectedDeployMode);
    public string UninstallCommandPreview => PsadtLayout.WithDeployMode(Settings.IntuneDefaults.UninstallCommand, _selectedDeployMode);

    public bool CommandsReady => !string.IsNullOrWhiteSpace(Settings.IntuneDefaults.InstallCommand)
                              && !string.IsNullOrWhiteSpace(Settings.IntuneDefaults.UninstallCommand);
    public string CommandsState => CommandsReady ? "Ready" : "Set in Settings";

    /// <summary>"System" or "User" for the package in hand; blank when not known.</summary>
    protected abstract string PackageContext { get; }

    /// <summary>The package's architecture ("x64"); blank when not known.</summary>
    protected abstract string PackageArchitecture { get; }

    protected string RestartBehaviorLabel
    {
        get
        {
            var value = Settings.IntuneDefaults.RestartBehavior;
            return AppSettings.IntuneDefaultsConfig.RestartBehaviors.FirstOrDefault(o => o.Value == value)?.Label ?? value;
        }
    }

    /// <summary>"System context · App install may force a device restart · up to 60 minutes" for the locked install summary.</summary>
    public string InstallSummaryText
    {
        get
        {
            var context = string.IsNullOrWhiteSpace(PackageContext) ? "" : $"{PackageContext} context · ";
            return $"{context}{RestartBehaviorLabel} · up to {Settings.IntuneDefaults.MaxRunTimeMinutes} minutes";
        }
    }

    // ── Requirements & return codes (seeded from Settings ▸ Intune defaults) ──
    public IReadOnlyList<string> OperatingSystems { get; } = RequirementInfo.SupportedOperatingSystems;

    private string _selectedOperatingSystem = RequirementInfo.SupportedOperatingSystems[0];
    public string SelectedOperatingSystem { get => _selectedOperatingSystem; set => Set(ref _selectedOperatingSystem, value, [nameof(InheritedRequirementsText)]); }

    private string _minFreeDiskSpaceMB = "";
    public string MinFreeDiskSpaceMB { get => _minFreeDiskSpaceMB; set => Set(ref _minFreeDiskSpaceMB, value, [nameof(InheritedRequirementsText)]); }

    private string _minMemoryMB = "";
    public string MinMemoryMB { get => _minMemoryMB; set => Set(ref _minMemoryMB, value, [nameof(InheritedRequirementsText)]); }

    private string _minProcessors = "";
    public string MinProcessors { get => _minProcessors; set => Set(ref _minProcessors, value, [nameof(InheritedRequirementsText)]); }

    private string _minCpuSpeedMHz = "";
    public string MinCpuSpeedMHz { get => _minCpuSpeedMHz; set => Set(ref _minCpuSpeedMHz, value, [nameof(InheritedRequirementsText)]); }

    private string _newReturnCodeInput = "";
    public string NewReturnCodeInput { get => _newReturnCodeInput; set => Set(ref _newReturnCodeInput, value); }

    public ObservableCollection<ReturnCodeRow> ReturnCodes { get; } = new();

    public RelayCommand AddReturnCodeCommand { get; }
    /// <summary>"Reset to Settings": back to the saved defaults, locked again.</summary>
    public RelayCommand RestoreDefaultsCommand { get; }
    public RelayCommand OverrideRequirementsCommand { get; }

    private bool _overrideRequirements;
    /// <summary>
    /// False (the default): requirements and return codes follow Settings ▸ Intune defaults and
    /// show as a locked summary. True: this package has its own, edited in the fields.
    /// </summary>
    public bool OverrideRequirements { get => _overrideRequirements; set => Set(ref _overrideRequirements, value, [nameof(RequirementsLocked)]); }
    public bool RequirementsLocked => !_overrideRequirements;

    /// <summary>"Windows 10 1607 or later · x64 · no other minimums" for the locked summary.</summary>
    public string InheritedRequirementsText
    {
        get
        {
            var parts = new List<string> { $"{SelectedOperatingSystem} or later" };
            if (!string.IsNullOrWhiteSpace(PackageArchitecture)) parts.Add(PackageArchitecture);
            var fixedCount = parts.Count;
            void Min(string value, string what) { if (!string.IsNullOrWhiteSpace(value)) parts.Add($"{what} {value.Trim()}"); }
            Min(MinFreeDiskSpaceMB, "disk MB ≥");
            Min(MinMemoryMB, "memory MB ≥");
            Min(MinProcessors, "processors ≥");
            Min(MinCpuSpeedMHz, "CPU MHz ≥");
            if (parts.Count == fixedCount) parts.Add("no other minimums");
            return string.Join(" · ", parts);
        }
    }

    /// <summary>"7 return codes: 0, 1707, 3010, 1641, 1618, …".</summary>
    public string InheritedReturnCodesText
    {
        get
        {
            if (ReturnCodes.Count == 0) return "No return codes";
            var codes = string.Join(", ", ReturnCodes.Take(6).Select(r => r.Code)) + (ReturnCodes.Count > 6 ? ", …" : "");
            return $"{ReturnCodes.Count} return code{(ReturnCodes.Count == 1 ? "" : "s")}: {codes}";
        }
    }

    protected void ResetToSettings()
    {
        ApplyIntuneDefaults();
        OverrideRequirements = false;
    }

    /// <summary>Re-seeds requirements and return codes from the saved defaults.</summary>
    protected void ApplyIntuneDefaults()
    {
        var defaults = Settings.IntuneDefaults;
        var req = defaults.Requirements;
        SelectedOperatingSystem = req.MinimumOperatingSystem;
        MinFreeDiskSpaceMB = req.MinimumFreeDiskSpaceMB?.ToString() ?? "";
        MinMemoryMB = req.MinimumMemoryMB?.ToString() ?? "";
        MinProcessors = req.MinimumNumberOfProcessors?.ToString() ?? "";
        MinCpuSpeedMHz = req.MinimumCpuSpeedMHz?.ToString() ?? "";

        ReturnCodes.Clear();
        foreach (var c in defaults.ReturnCodes)
            ReturnCodes.Add(new ReturnCodeRow(c.Code, c.Type, c.Description, r => ReturnCodes.Remove(r)));
    }

    private void AddReturnCode()
    {
        if (!int.TryParse(NewReturnCodeInput.Trim(), out var code)) return;
        if (ReturnCodes.Any(r => r.Code == code.ToString())) return;
        ReturnCodes.Add(new ReturnCodeRow(code, ReturnCodeType.Success, "", r => ReturnCodes.Remove(r)));
        NewReturnCodeInput = "";
    }

    /// <summary>The first return code that is not a number, as a message; null when they all are.</summary>
    protected string? ReturnCodeProblem =>
        ReturnCodes.FirstOrDefault(r => r.ToInfo() == null) is { } invalid ? $"Return code '{invalid.Code}' is not a number." : null;

    // ── Publishing ──────────────────────────────────────
    /// <summary>The "Publishing…" overlay: steps, progress, cancel and done.</summary>
    public PublishRunViewModel Publish { get; } = new();

    /// <summary>
    /// Connects (app-registration mode does so on its own) and asks for the scopes a publish needs.
    /// Returns what stopped it, or null.
    /// </summary>
    protected async Task<string?> ConnectForPublishAsync(bool createsGroups)
    {
        if (!Auth.IsSignedIn && Settings.AuthMode == AuthMode.AppRegistration)
        {
            try
            {
                await Auth.SignInAsync(AuthMode.AppRegistration, Settings.Authentication, nint.Zero);
            }
            catch (Exception ex)
            {
                return $"Certificate connection failed: {ex.Message}";
            }
        }

        if (!Auth.IsSignedIn) return "Sign in to Intune on the Settings page first.";

        // Group.ReadWrite.All is asked for only while a create-a-group option is on, so the
        // Advanced screen's directory access never carries it.
        if (createsGroups && !await Auth.EnsureScopesAsync(IntuneAuthService.GroupCreateScopes, IntuneAuthService.MainWindowHandle()))
            return IntuneAuthService.ConsentDeclinedMessage(IntuneAuthService.GroupCreateScopes);
        if (!await Auth.EnsureScopesAsync(IntuneAuthService.PublishScopes, IntuneAuthService.MainWindowHandle()))
            return IntuneAuthService.ConsentDeclinedMessage(IntuneAuthService.PublishScopes);
        return null;
    }

    /// <summary>
    /// Publishes behind the overlay, which then says how it ended. Requirements, return codes and the
    /// Settings-wide values are filled in here. Returns the app id, or null.
    /// </summary>
    protected Task<string?> RunPublishAsync(string title, PublishRequest request)
    {
        var settings = Settings;
        request = request with
        {
            Requirements = RequirementInfo.Parse(SelectedOperatingSystem, MinFreeDiskSpaceMB, MinMemoryMB, MinProcessors, MinCpuSpeedMHz),
            ReturnCodes = ReturnCodes.Select(r => r.ToInfo()).OfType<ReturnCodeInfo>().ToList(),
            PrivacyUrl = settings.IntuneDefaults.PrivacyUrl,
            InformationUrl = settings.IntuneDefaults.InformationUrl,
            RestartBehavior = settings.IntuneDefaults.RestartBehavior,
            MaxRunTimeMinutes = settings.IntuneDefaults.MaxRunTimeMinutes,
        };
        var groupCount = request.PickedGroups?.Count() ?? 0;

        var signer = settings.CodeSigning.Enabled
            ? new NativeCodeSigner(settings.CodeSigning.CertificateThumbprint, settings.CodeSigning.TimestampServer)
            : null;
        var uploadService = new IntuneUploadService(Auth.CreateSessionTokenProvider(), Auth.TenantId ?? "", signer, settings.NetworkPaths.IntuneWinAppUtilInUse)
            { PublishWait = settings.IntuneDefaults.PublishWait, SigningScope = SigningScope.From(settings.CodeSigning) };

        return Publish.RunAsync(
            title,
            TenantName,
            (progress, ct) => uploadService.UploadWin32ApplicationAsync(request, progress, ct),
            appId => (groupCount > 0
                ? $"Published and assigned to {groupCount} group(s). App ID {appId}"
                : $"Published successfully. App ID {appId}")
                + (uploadService.ShareWarning is { } shareWarning ? $"{Environment.NewLine}{shareWarning}" : ""),
            () => uploadService.RollbackSucceeded switch
            {
                true => "Upload cancelled. The partially created app was removed from Intune.",
                false => "Upload cancelled. The partially created app could not be removed; delete it in the Intune admin center.",
                null => "Upload cancelled. Check Intune for any app created before cancellation; no app ID was confirmed.",
            },
            () => uploadService.RollbackSucceeded switch
            {
                true => "The partially created app was removed from Intune.",
                false => "The partially created app could not be removed. Delete it in the Intune admin center before publishing again.",
                null => "",
            });
    }
}
