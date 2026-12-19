using Microsoft.Identity.Client;
using Packman.Helpers;
using Packman.Models;
using Packman.Services;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography.X509Certificates;

namespace Packman.ViewModels;

public class CertificateInfo
{
    public string FriendlyName { get; init; } = "";
    public string Subject { get; init; } = "";
    public string Thumbprint { get; init; } = "";
    public string SubjectName { get; init; } = "";
    public string IssuerName { get; init; } = "";
    public DateTime NotAfter { get; init; }
    public bool HasPrivateKey { get; init; }
    /// <summary>False for an expired, key-less or non-code-signing certificate: devices reject what it signs.</summary>
    public bool CanSignCode { get; init; }
    public string DisplayName => !string.IsNullOrWhiteSpace(FriendlyName) ? FriendlyName
        : !string.IsNullOrWhiteSpace(SubjectName) ? SubjectName
        : !string.IsNullOrWhiteSpace(Subject) ? Subject : "Unnamed certificate";
    public string Detail => $"{IssuerName} · expires {NotAfter:d MMM yyyy}"
        + (!HasPrivateKey ? " · no private key" : "")
        + (NotAfter < DateTime.Now ? " · expired" : "");
    public override string ToString() => DisplayName;
}

/// <summary>A single row in the connection-test results list (one required Graph scope).</summary>
public sealed class ConnectionCheckRow
{
    public string Name { get; init; } = "";
    public bool Ok { get; init; }
    public string Detail { get; init; } = "";
}

public sealed class GroupAssignmentRow : ObservableObject
{
    public string GroupName { get; }

    private AssignmentIntent _intent;
    public AssignmentIntent Intent
    {
        get => _intent;
        set
        {
            if (Set(ref _intent, value))
            {
                OnPropertyChanged(nameof(IsAvailable));
                OnPropertyChanged(nameof(IsRequired));
                OnPropertyChanged(nameof(IsUninstall));
            }
        }
    }

    public bool IsAvailable { get => _intent == AssignmentIntent.Available; set { if (value) Intent = AssignmentIntent.Available; } }
    public bool IsRequired { get => _intent == AssignmentIntent.Required; set { if (value) Intent = AssignmentIntent.Required; } }
    public bool IsUninstall { get => _intent == AssignmentIntent.Uninstall; set { if (value) Intent = AssignmentIntent.Uninstall; } }

    public RelayCommand RemoveCommand { get; }

    public GroupAssignmentRow(string name, AssignmentIntent intent, Action<GroupAssignmentRow> remove)
    {
        GroupName = name;
        _intent = intent;
        RemoveCommand = new RelayCommand(() => remove(this));
    }
}

public sealed class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _svc;
    private readonly IntuneAuthService _auth;

    // ── Interactive sign-in state ──────────────────────────────────────
    private bool _isSignedIn;
    public bool IsSignedIn
    {
        get => _isSignedIn;
        private set { if (Set(ref _isSignedIn, value)) OnPropertyChanged(nameof(IsNotSignedIn)); }
    }
    public bool IsNotSignedIn => !IsSignedIn;

    private string _signedInUser = "";
    public string SignedInUser { get => _signedInUser; private set => Set(ref _signedInUser, value); }

    // ── Connection test ────────────────────────────────────────────────
    public ObservableCollection<ConnectionCheckRow> ConnectionChecks { get; } = new();

    private string _connectionStatus = "";
    public string ConnectionStatus
    {
        get => _connectionStatus;
        private set { if (Set(ref _connectionStatus, value)) OnPropertyChanged(nameof(HasConnectionStatus)); }
    }
    public bool HasConnectionStatus => !string.IsNullOrEmpty(_connectionStatus);

    private bool _connectionOk;
    public bool ConnectionOk { get => _connectionOk; private set => Set(ref _connectionOk, value); }

    /// <summary>Rail line from the last connection test: "Read and write verified", "Read only: publishing will fail"…</summary>
    private string _permissionSummary = "Not tested";
    public string PermissionSummary { get => _permissionSummary; private set => Set(ref _permissionSummary, value); }

    private bool _isTesting;
    public bool IsTesting
    {
        get => _isTesting;
        private set { if (Set(ref _isTesting, value)) TestConnectionCommand.RaiseCanExecuteChanged(); }
    }

    // ── Auth mode ──────────────────────────────────────────────────────
    private bool _isInteractive = true;
    public bool IsInteractive
    {
        get => _isInteractive;
        set { if (Set(ref _isInteractive, value)) RaiseAll(nameof(IsAppRegistration), nameof(UsesSharedClient)); }
    }
    public bool IsAppRegistration { get => !_isInteractive; set => IsInteractive = !value; }

    // ── Appearance ─────────────────────────────────────────────────────
    // Applied and saved on change: one you had to press Save for would revert on relaunch.
    private AppTheme _theme = AppTheme.Dark;
    public AppTheme Theme
    {
        get => _theme;
        set
        {
            if (!Set(ref _theme, value)) return;
            OnPropertyChanged(nameof(IsThemeSystem));
            OnPropertyChanged(nameof(IsThemeDark));
            OnPropertyChanged(nameof(IsThemeLight));
            _svc.Settings.Theme = value;
            ThemeService.Apply(value);
            TryPersist();
        }
    }
    /// <summary>Picks up a theme chosen outside this page (the title bar button).</summary>
    private void SyncTheme()
    {
        if (_theme == _svc.Settings.Theme) return;
        _theme = _svc.Settings.Theme;
        RaiseAll(nameof(Theme), nameof(IsThemeSystem), nameof(IsThemeDark), nameof(IsThemeLight));
    }

    public bool IsThemeSystem { get => _theme == AppTheme.System; set { if (value) Theme = AppTheme.System; } }
    public bool IsThemeDark   { get => _theme == AppTheme.Dark;   set { if (value) Theme = AppTheme.Dark; } }
    public bool IsThemeLight  { get => _theme == AppTheme.Light;  set { if (value) Theme = AppTheme.Light; } }

    /// <summary>About tab: the app version and the runtime it is running on.</summary>
    public string AppVersion => "v" + (typeof(SettingsViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");
    public string RuntimeStamp => System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;

    // ── App Registration fields ────────────────────────────────────────
    private string _tenantId = "";
    public string TenantId { get => _tenantId; set => Set(ref _tenantId, value, [nameof(TenantDisplay), nameof(ShowInteractiveTenant)]); }

    /// <summary>Tenant for the rail: the signed-in user's domain label, else the Tenant ID on screen.</summary>
    public string TenantDisplay => IsSignedIn && SignedInUser.Contains('@') ? _auth.TenantName
        : string.IsNullOrWhiteSpace(TenantId) ? "Not set" : TenantId.Trim();

    private string _clientId = "";
    public string ClientId { get => _clientId; set => Set(ref _clientId, value, [nameof(UsesSharedClient)]); }

    /// <summary>
    /// Interactive sign-in finds the tenant from the account, so the Tenant ID box stays hidden until asked for.
    /// A saved value pins the sign-in, so a box that holds one is never hidden.
    /// </summary>
    private bool _interactiveTenantRequested;
    public bool ShowInteractiveTenant => _interactiveTenantRequested || !string.IsNullOrWhiteSpace(_tenantId);

    private void SetInteractiveTenantRequested(bool value)
    {
        _interactiveTenantRequested = value;
        OnPropertyChanged(nameof(ShowInteractiveTenant));
    }

    public RelayCommand ShowInteractiveTenantCommand { get; }
    public RelayCommand UseHomeTenantCommand { get; }

    /// <summary>Interactive sign-in with no Client ID borrows Microsoft's shared Graph Command Line Tools client.</summary>
    public bool UsesSharedClient => _isInteractive && string.IsNullOrWhiteSpace(_clientId);

    // Auth cert source
    private bool _authUseStoreCert = true;
    public bool AuthUseStoreCert
    {
        get => _authUseStoreCert;
        set { if (Set(ref _authUseStoreCert, value)) OnPropertyChanged(nameof(AuthUseManualThumbprint)); }
    }
    public bool AuthUseManualThumbprint { get => !_authUseStoreCert; set => AuthUseStoreCert = !value; }

    private string _authThumbprint = "";
    public string AuthThumbprint { get => _authThumbprint; set => Set(ref _authThumbprint, value); }

    private CertificateInfo? _selectedAuthCert;
    public CertificateInfo? SelectedAuthCert
    {
        get => _selectedAuthCert;
        set { if (Set(ref _selectedAuthCert, value) && value != null) AuthThumbprint = value.Thumbprint; }
    }

    // ── Code signing ───────────────────────────────────────────────────
    private bool _codeSigningEnabled;
    public bool CodeSigningEnabled
    {
        get => _codeSigningEnabled;
        set => Set(ref _codeSigningEnabled, value, [nameof(CodeSigningDisabled), nameof(CodeSignCertDisplay)]);
    }
    public bool CodeSigningDisabled { get => !_codeSigningEnabled; set => CodeSigningEnabled = !value; }

    private bool _codeSignUseStoreCert = true;
    public bool CodeSignUseStoreCert
    {
        get => _codeSignUseStoreCert;
        set { if (Set(ref _codeSignUseStoreCert, value)) OnPropertyChanged(nameof(CodeSignUseManualThumbprint)); }
    }
    public bool CodeSignUseManualThumbprint { get => !_codeSignUseStoreCert; set => CodeSignUseStoreCert = !value; }

    private string _codeSignThumbprint = "";
    public string CodeSignThumbprint { get => _codeSignThumbprint; set => Set(ref _codeSignThumbprint, value); }

    private string _codeSignCertName = "";
    public string CodeSignCertName { get => _codeSignCertName; set => Set(ref _codeSignCertName, value, [nameof(CodeSignCertDisplay)]); }

    /// <summary>Certificate named in the rail while signing is on.</summary>
    public string CodeSignCertDisplay => CodeSigningEnabled ? _selectedCodeSignCert?.DisplayName ?? CodeSignCertName : "";

    private string _codeSignCertSubject = "";
    public string CodeSignCertSubject { get => _codeSignCertSubject; set => Set(ref _codeSignCertSubject, value); }

    private string _codeSignTimestampServer = "http://timestamp.digicert.com";
    public string CodeSignTimestampServer { get => _codeSignTimestampServer; set => Set(ref _codeSignTimestampServer, value); }

    private CertificateInfo? _selectedCodeSignCert;
    public CertificateInfo? SelectedCodeSignCert
    {
        get => _selectedCodeSignCert;
        set { if (Set(ref _selectedCodeSignCert, value, [nameof(CodeSignCertDisplay)]) && value != null) CodeSignThumbprint = value.Thumbprint; }
    }

    private SigningScopeMode _signingScope;
    /// <summary>Which of a package's PowerShell files a publish signs.</summary>
    public SigningScopeMode SigningScope
    {
        get => _signingScope;
        set => Set(ref _signingScope, value, [nameof(SignAllScripts), nameof(SignDeployScriptOnly), nameof(SignSelected), nameof(SigningScopeHelp)]);
    }
    public bool SignAllScripts { get => _signingScope == SigningScopeMode.AllScripts; set { if (value) SigningScope = SigningScopeMode.AllScripts; } }
    public bool SignDeployScriptOnly { get => _signingScope == SigningScopeMode.DeployScriptOnly; set { if (value) SigningScope = SigningScopeMode.DeployScriptOnly; } }
    public bool SignSelected { get => _signingScope == SigningScopeMode.Selected; set { if (value) SigningScope = SigningScopeMode.Selected; } }

    public string SigningScopeHelp => _signingScope switch
    {
        SigningScopeMode.DeployScriptOnly => "Signs Invoke-AppDeployToolkit.ps1 and nothing else. Other unsigned PowerShell files ship unsigned.",
        SigningScopeMode.Selected => "Signs Invoke-AppDeployToolkit.ps1 plus the unsigned PowerShell files that match the list below.",
        _ => "Signs Invoke-AppDeployToolkit.ps1 and every other unsigned PowerShell file in the package, except the installer payload in Files.",
    };

    private string _signingSelectedPaths = "";
    public string SigningSelectedPaths { get => _signingSelectedPaths; set => Set(ref _signingSelectedPaths, value); }

    // ── Paths ──────────────────────────────────────────────────────────
    private static readonly string[] PathDependents = [nameof(IsConfigured)];

    private string _intuneApplicationsPath = "";
    public string IntuneApplicationsPath { get => _intuneApplicationsPath; set => Set(ref _intuneApplicationsPath, value, PathDependents); }

    private string _psadtTemplatePath = "";
    public string PSADTTemplatePath
    {
        get => _psadtTemplatePath;
        set => Set(ref _psadtTemplatePath, value, [nameof(IsConfigured), nameof(PsadtLogFolder), nameof(PsadtTemplateStatus), nameof(IsPsadtTemplateWrong)]);
    }

    /// <summary>
    /// What the chosen template is, said as soon as it is typed: its PSADT version, or why it
    /// cannot be used (a v3 template, or no Invoke-AppDeployToolkit.ps1). Empty for the bundled one.
    /// </summary>
    public string PsadtTemplateStatus
    {
        get
        {
            var path = _psadtTemplatePath.Trim().Trim('"');
            if (path == "") return "";
            if (ZipSource.IsZip(path))
                return TemplateZip.Problem(path) ?? $"PSADT v4 template zip. Save unpacks it into {TemplateZip.Folder}.";
            var folder = TemplateFolder(path);
            if (File.Exists(Path.Combine(folder, PsadtLayout.ScriptName)))
                return PsadtManifest.ReadModuleVersion(folder) is { } version ? $"PSADT {version} template." : "PSADT v4 template.";
            if (File.Exists(Path.Combine(folder, "Deploy-Application.exe")) || File.Exists(Path.Combine(folder, "Deploy-Application.ps1")))
                return $"This is a PSADT v3 template (Deploy-Application). Packman builds PSADT v4 packages: choose a v4 template folder with {PsadtLayout.ScriptName}.";
            return $"No {PsadtLayout.ScriptName} here. Choose the PSADT v4 template folder that contains it.";
        }
    }

    private static string TemplateFolder(string path) =>
        path.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(path) ?? path : path;

    public bool IsPsadtTemplateWrong => PsadtTemplateStatus.Length > 0 && !PsadtTemplateStatus.StartsWith("PSADT ", StringComparison.Ordinal);

    /// <summary>Toolkit.LogPath of the template in use; read-only, PSADT decides it.</summary>
    public string PsadtLogFolder =>
        PsadtConfig.LogFolder(string.IsNullOrWhiteSpace(_psadtTemplatePath) ? BundledTools.PsadtTemplate : _psadtTemplatePath);

    private string _remoteStagingFolder = "";
    public string RemoteStagingFolder
    {
        get => _remoteStagingFolder;
        set => Set(ref _remoteStagingFolder, value, [nameof(RemoteStagingProblem), nameof(HasRemoteStagingProblem), nameof(RemoteStagingPreview)]);
    }

    public string RemoteStagingProblem => RemoteStaging.Problem(_remoteStagingFolder) ?? "";
    public bool HasRemoteStagingProblem => RemoteStagingProblem.Length > 0;

    /// <summary>The folder a test actually stages in, so the Packman subfolder is never a surprise.</summary>
    public string RemoteStagingPreview => HasRemoteStagingProblem ? "" : $"Packages are staged in {RemoteStaging.BasePath(_remoteStagingFolder)} on the target.";

    private RemoteTestMethod _remoteTestMethod;
    /// <summary>How every Remote test reaches the computer it runs on, until it is changed here.</summary>
    public RemoteTestMethod RemoteTestMethod
    {
        get => _remoteTestMethod;
        set => Set(ref _remoteTestMethod, value, [nameof(TestWithWinRm), nameof(TestWithPsExec), nameof(TestWithSandbox), nameof(RemoteTestMethodHelp)]);
    }

    // A radio button only ever sets its own property to true; unchecking the others is the group's job.
    public bool TestWithWinRm { get => _remoteTestMethod == RemoteTestMethod.WinRM; set { if (value) RemoteTestMethod = RemoteTestMethod.WinRM; } }
    public bool TestWithPsExec { get => _remoteTestMethod == RemoteTestMethod.PsExec; set { if (value) RemoteTestMethod = RemoteTestMethod.PsExec; } }
    public bool TestWithSandbox { get => _remoteTestMethod == RemoteTestMethod.Sandbox; set { if (value) RemoteTestMethod = RemoteTestMethod.Sandbox; } }

    public string RemoteTestMethodHelp => RemoteTestViewModel.MethodHelp(_remoteTestMethod);

    private string _psExecPath = "";
    /// <summary>PsExec for Remote test; empty looks on PATH. A problem is shown but does not block saving.</summary>
    public string PsExecPath
    {
        get => _psExecPath;
        set => Set(ref _psExecPath, value, [nameof(PsExecProblem), nameof(HasPsExecProblem)]);
    }

    public string PsExecProblem => PsExecTestRunner.PathProblem(_psExecPath);
    public bool HasPsExecProblem => PsExecProblem.Length > 0;

    private string _uploadLogsFolder = "";
    public string UploadLogsFolder { get => _uploadLogsFolder; set => Set(ref _uploadLogsFolder, value); }

    /// <summary>Opens the folder upload logs go to (as typed, not yet saved), creating it if needed.</summary>
    public RelayCommand OpenLogsFolderCommand { get; }

    private void OpenLogsFolder()
    {
        var folder = UploadLogger.FolderFor(_uploadLogsFolder);
        try
        {
            Directory.CreateDirectory(folder);
            Explorer.Open(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            SaveStatusKind = "warn";
            SaveStatus = $"Could not open {folder}: {ex.Message}";
        }
    }

    private string _intuneWinAppUtilPath = "";
    public string IntuneWinAppUtilPath { get => _intuneWinAppUtilPath; set => Set(ref _intuneWinAppUtilPath, value, PathDependents); }

    /// <summary>Where the settings file lives; shown under the page title.</summary>
    public string SettingsPath => _svc.SettingsPath;

    /// <summary>The packages folder is set; the template and tool default to the bundled ones.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_intuneApplicationsPath);

    // ── Package layout ─────────────────────────────────────────────────
    /// <summary>Icon and extra folders for new packages; the same editor setup uses.</summary>
    public PackageLayoutViewModel Layout { get; } = new();

    // ── Group Assignment ───────────────────────────────────────────────
    private bool _createGroupPerPackage;
    public bool CreateGroupPerPackage
    {
        get => _createGroupPerPackage;
        set { if (Set(ref _createGroupPerPackage, value)) OnPropertyChanged(nameof(CreateGroupPerPackageDisabled)); }
    }
    public bool CreateGroupPerPackageDisabled { get => !_createGroupPerPackage; set => CreateGroupPerPackage = !value; }

    private string _groupNameTemplate = "%vendor%_%appName%_%appVersion%";
    public string GroupNameTemplate
    {
        get => _groupNameTemplate;
        set { if (Set(ref _groupNameTemplate, value)) OnPropertyChanged(nameof(GroupNamePreview)); }
    }

    // Sample values, so the token expansion is visible.
    public string GroupNamePreview => GroupAssignmentNamer.Build(GroupNameTemplate, "Contoso", "Acme Reader", "1.2.3");

    private AssignmentIntent _newGroupIntent = AssignmentIntent.Required;
    public AssignmentIntent NewGroupIntent
    {
        get => _newGroupIntent;
        set
        {
            if (Set(ref _newGroupIntent, value))
            {
                OnPropertyChanged(nameof(NewGroupAvailable));
                OnPropertyChanged(nameof(NewGroupRequired));
            }
        }
    }
    public bool NewGroupAvailable { get => _newGroupIntent == AssignmentIntent.Available; set { if (value) NewGroupIntent = AssignmentIntent.Available; } }
    public bool NewGroupRequired { get => _newGroupIntent == AssignmentIntent.Required; set { if (value) NewGroupIntent = AssignmentIntent.Required; } }

    private bool _createUninstallGroupPerPackage;
    public bool CreateUninstallGroupPerPackage
    {
        get => _createUninstallGroupPerPackage;
        set { if (Set(ref _createUninstallGroupPerPackage, value)) OnPropertyChanged(nameof(CreateUninstallGroupPerPackageDisabled)); }
    }
    public bool CreateUninstallGroupPerPackageDisabled { get => !_createUninstallGroupPerPackage; set => CreateUninstallGroupPerPackage = !value; }

    private string _uninstallGroupNameTemplate = "%vendor%_%appName%_%appVersion%_Uninstall";
    public string UninstallGroupNameTemplate
    {
        get => _uninstallGroupNameTemplate;
        set { if (Set(ref _uninstallGroupNameTemplate, value)) OnPropertyChanged(nameof(UninstallGroupNamePreview)); }
    }

    public string UninstallGroupNamePreview => GroupAssignmentNamer.Build(UninstallGroupNameTemplate, "Contoso", "Acme Reader", "1.2.3");

    // ── Intune Defaults ────────────────────────────────────────────────
    private string _defaultInstallCommand = AppSettings.IntuneDefaultsConfig.DefaultInstallCommand;
    public string DefaultInstallCommand { get => _defaultInstallCommand; set => Set(ref _defaultInstallCommand, value, [nameof(IntuneDefaultsConfigured)]); }

    private string _defaultUninstallCommand = AppSettings.IntuneDefaultsConfig.DefaultUninstallCommand;
    public string DefaultUninstallCommand { get => _defaultUninstallCommand; set => Set(ref _defaultUninstallCommand, value, [nameof(IntuneDefaultsConfigured)]); }

    public bool IntuneDefaultsConfigured =>
        !string.IsNullOrWhiteSpace(_defaultInstallCommand) && !string.IsNullOrWhiteSpace(_defaultUninstallCommand);

    public IReadOnlyList<AppSettings.RestartBehaviorOption> RestartBehaviors { get; } = AppSettings.IntuneDefaultsConfig.RestartBehaviors;

    private string _defaultRestartBehavior = AppSettings.IntuneDefaultsConfig.DefaultRestartBehavior;
    public string DefaultRestartBehavior { get => _defaultRestartBehavior; set => Set(ref _defaultRestartBehavior, value); }

    private string _defaultMaxRunTimeMinutes = AppSettings.IntuneDefaultsConfig.DefaultMaxRunTimeMinutes.ToString();
    public string DefaultMaxRunTimeMinutes { get => _defaultMaxRunTimeMinutes; set => Set(ref _defaultMaxRunTimeMinutes, value); }

    private string _publishWaitMinutes = AppSettings.IntuneDefaultsConfig.DefaultPublishWaitMinutes.ToString();
    /// <summary>Minutes a publish waits for Intune to process the content before skipping assignments.</summary>
    public string PublishWaitMinutes { get => _publishWaitMinutes; set => Set(ref _publishWaitMinutes, value); }

    private string _defaultPrivacyUrl = "";
    public string DefaultPrivacyUrl { get => _defaultPrivacyUrl; set => Set(ref _defaultPrivacyUrl, value); }

    private string _defaultInformationUrl = "";
    public string DefaultInformationUrl { get => _defaultInformationUrl; set => Set(ref _defaultInformationUrl, value); }

    private string _defaultOwner = "";
    public string DefaultOwner { get => _defaultOwner; set => Set(ref _defaultOwner, value); }

    private string _defaultDeveloper = "";
    public string DefaultDeveloper { get => _defaultDeveloper; set => Set(ref _defaultDeveloper, value); }

    /// <summary>The end-user notification choices, by label; saved as their Graph value.</summary>
    public IReadOnlyList<string> NotificationChoices { get; } =
        AssignmentOptions.NotificationChoices.Select(c => c.Label).ToList();

    private string _defaultNotification = AssignmentOptions.NotificationChoices[0].Label;
    public string DefaultNotification { get => _defaultNotification; set => Set(ref _defaultNotification, value); }

    private string _displayNameTemplate = AppSettings.IntuneDefaultsConfig.DefaultDisplayNameTemplate;
    public string DisplayNameTemplate
    {
        get => _displayNameTemplate;
        set { if (Set(ref _displayNameTemplate, value)) OnPropertyChanged(nameof(DisplayNamePreview)); }
    }

    public string DisplayNamePreview => GroupAssignmentNamer.Build(DisplayNameTemplate, "Contoso", "Acme Reader", "1.2.3");

    private string _newGroupNameInput = "";
    public string NewGroupNameInput { get => _newGroupNameInput; set => Set(ref _newGroupNameInput, value); }

    public ObservableCollection<GroupAssignmentRow> ExistingGroups { get; } = new();

    public RelayCommand AddGroupCommand { get; }

    // ── Intune Defaults ────────────────────────────────────────────────
    public IReadOnlyList<string> OperatingSystems { get; } = RequirementInfo.SupportedOperatingSystems;

    private string _defaultOperatingSystem = "Windows 10 1607";
    public string DefaultOperatingSystem { get => _defaultOperatingSystem; set => Set(ref _defaultOperatingSystem, value); }

    private string _defaultMinFreeDiskSpaceMB = "";
    public string DefaultMinFreeDiskSpaceMB { get => _defaultMinFreeDiskSpaceMB; set => Set(ref _defaultMinFreeDiskSpaceMB, value); }

    private string _defaultMinMemoryMB = "";
    public string DefaultMinMemoryMB { get => _defaultMinMemoryMB; set => Set(ref _defaultMinMemoryMB, value); }

    private string _defaultMinProcessors = "";
    public string DefaultMinProcessors { get => _defaultMinProcessors; set => Set(ref _defaultMinProcessors, value); }

    private string _defaultMinCpuSpeedMHz = "";
    public string DefaultMinCpuSpeedMHz { get => _defaultMinCpuSpeedMHz; set => Set(ref _defaultMinCpuSpeedMHz, value); }

    private string _newReturnCodeInput = "";
    public string NewReturnCodeInput { get => _newReturnCodeInput; set => Set(ref _newReturnCodeInput, value); }

    private string _newReturnCodeDescription = "";
    public string NewReturnCodeDescription { get => _newReturnCodeDescription; set => Set(ref _newReturnCodeDescription, value); }

    public ObservableCollection<ReturnCodeRow> ReturnCodes { get; } = new();

    public RelayCommand AddReturnCodeCommand { get; }
    public RelayCommand RestoreDefaultReturnCodesCommand { get; }

    // ── Save feedback ──────────────────────────────────────────────────
    private string _saveStatus = "";
    public string SaveStatus { get => _saveStatus; set => Set(ref _saveStatus, value); }

    /// <summary>How the footer shows SaveStatus: ok after a save, warn for a failure, empty for a progress note.</summary>
    private string _saveStatusKind = "";
    public string SaveStatusKind { get => _saveStatusKind; private set => Set(ref _saveStatusKind, value); }

    public ObservableCollection<CertificateInfo> AvailableCertificates { get; } = new();

    /// <summary>
    /// The certificates that can sign code, for the Code signing picker. The sign-in certificate
    /// sits in the same store and Windows would sign with it, producing a signature devices reject.
    /// </summary>
    public ObservableCollection<CertificateInfo> CodeSigningCertificates { get; } = new();

    public RelayCommand SaveCommand { get; }
    public RelayCommand ResetCommand { get; }
    public AsyncRelayCommand SignInCommand { get; }
    public AsyncRelayCommand SignOutCommand { get; }
    public AsyncRelayCommand TestConnectionCommand { get; }

    public SettingsViewModel(SettingsService svc, IntuneAuthService auth)
    {
        _svc = svc;
        _auth = auth;
        SaveCommand = new RelayCommand(Save);
        ResetCommand = new RelayCommand(Reset, () => HasUnsavedChanges);
        OpenLogsFolderCommand = new RelayCommand(OpenLogsFolder);
        SignInCommand = new AsyncRelayCommand(SignInAsync);
        SignOutCommand = new AsyncRelayCommand(SignOutAsync);
        TestConnectionCommand = new AsyncRelayCommand(TestConnectionAsync, () => !IsTesting);
        AddGroupCommand = new RelayCommand(AddGroup);
        AddReturnCodeCommand = new RelayCommand(AddReturnCode);
        RestoreDefaultReturnCodesCommand = new RelayCommand(() => LoadReturnCodes(ReturnCodeInfo.Defaults()));
        ShowInteractiveTenantCommand = new RelayCommand(() => SetInteractiveTenantRequested(true));
        UseHomeTenantCommand = new RelayCommand(() => { SetInteractiveTenantRequested(false); TenantId = ""; });
        ThemeService.Changed += SyncTheme;
        LoadFromSettings();
        LoadCertificatesFromStore();

        // The view is built once but the sign-in lives in AppServices.Auth, so read the
        // current state and follow it rather than assuming this page did the signing in.
        SyncSignInState();
        _auth.StateChanged += SyncSignInState;

        // An unparseable file was set aside at startup; say so rather than looking fresh.
        if (_svc.LoadError != null)
        {
            SaveStatusKind = "warn";
            SaveStatus = _svc.LoadError;
        }
        MarkClean();
    }

    private void LoadFromSettings()
    {
        var s = _svc.Settings;
        _theme = s.Theme;
        IsInteractive = s.AuthMode == AuthMode.Interactive;
        TenantId = s.Authentication.TenantId;
        SetInteractiveTenantRequested(false);
        ClientId = s.Authentication.ClientId;
        AuthThumbprint = s.Authentication.CertificateThumbprint;
        AuthUseStoreCert = true;

        CodeSigningEnabled = s.CodeSigning.Enabled;
        CodeSignThumbprint = s.CodeSigning.CertificateThumbprint;
        CodeSignCertName = s.CodeSigning.CertificateName;
        CodeSignCertSubject = s.CodeSigning.CertificateSubject;
        CodeSignTimestampServer = s.CodeSigning.TimestampServer;
        SigningScope = s.CodeSigning.Scope;
        SigningSelectedPaths = s.CodeSigning.SelectedPaths;
        CodeSignUseStoreCert = true;

        IntuneApplicationsPath = s.NetworkPaths.IntuneApplications;
        PSADTTemplatePath = s.NetworkPaths.PSADTTemplate;
        IntuneWinAppUtilPath = s.NetworkPaths.IntuneWinAppUtil;
        RemoteStagingFolder = s.NetworkPaths.RemoteStagingFolder;
        PsExecPath = s.NetworkPaths.PsExec;
        RemoteTestMethod = s.RemoteTest.Method;
        UploadLogsFolder = s.NetworkPaths.UploadLogsFolder;
        Layout.Load(s.PackageLayout);

        CreateGroupPerPackage = s.GroupAssignment.CreateGroupPerPackage;
        GroupNameTemplate = s.GroupAssignment.GroupNameTemplate;
        NewGroupIntent = s.GroupAssignment.NewGroupIntent;
        CreateUninstallGroupPerPackage = s.GroupAssignment.CreateUninstallGroupPerPackage;
        UninstallGroupNameTemplate = s.GroupAssignment.UninstallGroupNameTemplate;
        ExistingGroups.Clear();
        foreach (var g in s.GroupAssignment.ExistingGroups)
            ExistingGroups.Add(new GroupAssignmentRow(g.GroupName, g.Intent, RemoveGroup));

        var req = s.IntuneDefaults.Requirements;
        DefaultOperatingSystem = req.MinimumOperatingSystem;
        DefaultMinFreeDiskSpaceMB = req.MinimumFreeDiskSpaceMB?.ToString() ?? "";
        DefaultMinMemoryMB = req.MinimumMemoryMB?.ToString() ?? "";
        DefaultMinProcessors = req.MinimumNumberOfProcessors?.ToString() ?? "";
        DefaultMinCpuSpeedMHz = req.MinimumCpuSpeedMHz?.ToString() ?? "";
        LoadReturnCodes(s.IntuneDefaults.ReturnCodes);

        DefaultInstallCommand = s.IntuneDefaults.InstallCommand;
        DefaultUninstallCommand = s.IntuneDefaults.UninstallCommand;
        DefaultRestartBehavior = RestartBehaviors.Any(o => o.Value == s.IntuneDefaults.RestartBehavior)
            ? s.IntuneDefaults.RestartBehavior
            : AppSettings.IntuneDefaultsConfig.DefaultRestartBehavior;
        DefaultMaxRunTimeMinutes = s.IntuneDefaults.MaxRunTimeMinutes.ToString();
        PublishWaitMinutes = s.IntuneDefaults.PublishWaitMinutes.ToString();
        DefaultPrivacyUrl = s.IntuneDefaults.PrivacyUrl;
        DefaultInformationUrl = s.IntuneDefaults.InformationUrl;
        DefaultOwner = s.IntuneDefaults.Owner;
        DefaultDeveloper = s.IntuneDefaults.Developer;
        DefaultNotification = AssignmentOptions.NotificationLabel(s.IntuneDefaults.Notifications);
        DisplayNameTemplate = s.IntuneDefaults.DisplayNameTemplate;
    }

    private void LoadReturnCodes(IEnumerable<ReturnCodeInfo> codes)
    {
        ReturnCodes.Clear();
        foreach (var c in codes)
            ReturnCodes.Add(new ReturnCodeRow(c.Code, c.Type, c.Description, RemoveReturnCode));
    }

    private void AddReturnCode()
    {
        if (!int.TryParse(NewReturnCodeInput.Trim(), out var code)) return;
        if (ReturnCodes.Any(r => r.Code == code.ToString())) return;
        ReturnCodes.Add(new ReturnCodeRow(code, ReturnCodeType.Success, NewReturnCodeDescription.Trim(), RemoveReturnCode));
        NewReturnCodeInput = "";
        NewReturnCodeDescription = "";
    }

    private void RemoveReturnCode(ReturnCodeRow row) => ReturnCodes.Remove(row);

    private void AddGroup()
    {
        var name = NewGroupNameInput.Trim();
        if (string.IsNullOrEmpty(name)) return;
        ExistingGroups.Add(new GroupAssignmentRow(name, AssignmentIntent.Required, RemoveGroup));
        NewGroupNameInput = "";
    }

    private void RemoveGroup(GroupAssignmentRow row) => ExistingGroups.Remove(row);

    /// <summary>Read again each time Settings opens, so a certificate installed meanwhile is listed.</summary>
    public void LoadCertificatesFromStore()
    {
        AvailableCertificates.Clear();
        foreach (var location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
        {
            try
            {
                using var store = new X509Store(StoreName.My, location);
                store.Open(OpenFlags.ReadOnly);
                foreach (var cert in store.Certificates)
                {
                    using (cert)
                    {
                        AvailableCertificates.Add(new CertificateInfo
                        {
                            FriendlyName = cert.FriendlyName,
                            Subject = cert.Subject,
                            SubjectName = cert.GetNameInfo(X509NameType.SimpleName, false),
                            IssuerName = cert.GetNameInfo(X509NameType.SimpleName, true),
                            NotAfter = cert.NotAfter,
                            HasPrivateKey = cert.HasPrivateKey,
                            CanSignCode = NativeCodeSigner.UsageProblem(cert) == null,
                            Thumbprint = cert.Thumbprint
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                SaveStatusKind = "warn";
                SaveStatus = $"Could not read the {location} certificate store: {ex.Message}";
            }
        }
        if (!string.IsNullOrEmpty(AuthThumbprint))
            SelectedAuthCert = AvailableCertificates.FirstOrDefault(c => c.Thumbprint == AuthThumbprint);
        // The saved certificate stays listed when it has become unusable (expired, say), so the
        // picker shows what is configured; publishing refuses it with the reason.
        CodeSigningCertificates.Clear();
        foreach (var cert in AvailableCertificates.Where(c => c.CanSignCode || IsSavedCodeSignCert(c)))
            CodeSigningCertificates.Add(cert);
        if (!string.IsNullOrEmpty(CodeSignThumbprint))
            SelectedCodeSignCert = CodeSigningCertificates.FirstOrDefault(IsSavedCodeSignCert);
    }

    private bool IsSavedCodeSignCert(CertificateInfo cert) =>
        !string.IsNullOrEmpty(CodeSignThumbprint) && cert.Thumbprint.Equals(CodeSignThumbprint, StringComparison.OrdinalIgnoreCase);

    private async Task SignInAsync()
    {
        SaveStatusKind = "";
        SaveStatus = "Signing in…";
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(
                System.Windows.Application.Current.MainWindow).Handle;
            var mode = IsInteractive ? AuthMode.Interactive : AuthMode.AppRegistration;
            await _auth.SignInAsync(mode, CurrentAuthConfig(), hwnd);
            SaveStatus = "";
        }
        catch (MsalClientException ex) when (ex.ErrorCode == "authentication_canceled")
        {
            SaveStatus = "";
        }
        catch (Exception ex)
        {
            SaveStatusKind = "warn";
            SaveStatus = $"Sign-in failed: {ex.Message}";
        }
    }

    private async Task SignOutAsync()
    {
        await _auth.SignOutAsync();
        ConnectionChecks.Clear();
        ConnectionStatus = "";
        ConnectionOk = false;
    }

    private void SyncSignInState()
    {
        IsSignedIn = _auth.IsSignedIn;
        SignedInUser = _auth.SignedInUser ?? "";
        OnPropertyChanged(nameof(TenantDisplay));
        // A verdict belongs to the sign-in it was tested with.
        PermissionSummary = "Not tested";
    }

    private async Task TestConnectionAsync()
    {
        ConnectionChecks.Clear();
        ConnectionOk = false;
        PermissionSummary = "Not tested";
        IsTesting = true;
        try
        {
            // App-only auth has no sign-in button, so the test signs in with the tenant, client and certificate
            // currently on screen.
            if (IsAppRegistration)
            {
                var missing = AppRegistrationProblem();
                if (missing != null)
                {
                    ConnectionStatus = missing;
                    return;
                }

                ConnectionStatus = "Signing in with the app registration…";
                try
                {
                    await _auth.SignInAsync(AuthMode.AppRegistration, CurrentAuthConfig(), nint.Zero);
                }
                catch (Exception ex)
                {
                    ConnectionStatus = $"App registration sign-in failed: {ex.Message}";
                    return;
                }
            }
            else if (!_auth.IsSignedIn)
            {
                ConnectionStatus = "Sign in first, then test the connection.";
                return;
            }

            // The test verifies publishing, so it asks for the scopes a publish would: group
            // creation too, while one of the create-a-group toggles on screen is on.
            var scopes = CreateGroupPerPackage || CreateUninstallGroupPerPackage
                ? IntuneAuthService.PublishScopes.Concat(IntuneAuthService.GroupCreateScopes).ToArray()
                : IntuneAuthService.PublishScopes;
            if (!await _auth.EnsureScopesAsync(scopes, IntuneAuthService.MainWindowHandle()))
            {
                ConnectionStatus = IntuneAuthService.ConsentDeclinedMessage(scopes);
                return;
            }

            ConnectionStatus = "Testing connection to Microsoft Intune…";
            // Group creation is checked against the toggles on screen, like the sign-in fields.
            var result = await AppServices.Apps.TestConnectionAsync(CreateGroupPerPackage || CreateUninstallGroupPerPackage);
            foreach (var c in result.Checks)
                ConnectionChecks.Add(new ConnectionCheckRow { Name = c.Name, Ok = c.Ok, Detail = c.Detail });
            ConnectionOk = result.Success;
            ConnectionStatus = result.Message;
            PermissionSummary = result.PermissionSummary;
        }
        catch (Exception ex)
        {
            ConnectionStatus = $"Connection test failed: {ex.Message}";
        }
        finally
        {
            IsTesting = false;
        }
    }

    private AppSettings.AuthConfig CurrentAuthConfig() => new()
    {
        TenantId = TenantId.Trim(),
        ClientId = ClientId.Trim(),
        CertificateThumbprint = IsAppRegistration ? AuthThumbprint.Trim() : ""
    };

    /// <summary>The first app-registration field still missing, phrased for the user; null when complete.</summary>
    private string? AppRegistrationProblem()
    {
        if (string.IsNullOrWhiteSpace(TenantId))
            return "Enter a Tenant ID before testing the connection.";
        if (string.IsNullOrWhiteSpace(ClientId))
            return "Enter an Application (Client) ID before testing the connection.";
        if (string.IsNullOrWhiteSpace(AuthThumbprint))
            return AuthUseStoreCert
                ? "Select a certificate before testing the connection."
                : "Enter a certificate thumbprint before testing the connection.";
        return null;
    }

    private void Reset()
    {
        LoadFromSettings();
        SaveStatus = "";
        MarkClean();
    }

    // ── Unsaved changes ────────────────────────────────────────────────
    // The form is compared with what it held when last loaded or saved. Appearance is left out: it saves on its own.
    private string _cleanSnapshot = "";

    private bool _hasUnsavedChanges;
    /// <summary>The form differs from the saved settings.</summary>
    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        private set { if (Set(ref _hasUnsavedChanges, value)) ResetCommand.RaiseCanExecuteChanged(); }
    }

    /// <summary>Compares the form with the saved settings again. The view calls it after any edit.</summary>
    public void RecheckUnsavedChanges()
    {
        HasUnsavedChanges = FormSnapshot() != _cleanSnapshot;
        // "Settings saved at …" would be wrong once the form changes again.
        if (HasUnsavedChanges && SaveStatusKind == "ok") SaveStatus = "";
    }

    private void MarkClean()
    {
        _cleanSnapshot = FormSnapshot();
        HasUnsavedChanges = false;
    }

    private string FormSnapshot()
    {
        var parts = new List<string?>
        {
            IsInteractive.ToString(), TenantId, ClientId, AuthThumbprint,
            CodeSigningEnabled.ToString(), CodeSignThumbprint, CodeSignCertName, CodeSignCertSubject, CodeSignTimestampServer,
            _selectedCodeSignCert?.Thumbprint, SigningScope.ToString(), SigningSelectedPaths,
            IntuneApplicationsPath, PSADTTemplatePath, IntuneWinAppUtilPath, RemoteStagingFolder, PsExecPath, UploadLogsFolder,
            RemoteTestMethod.ToString(),
            System.Text.Json.JsonSerializer.Serialize(Layout.ToConfig()),
            CreateGroupPerPackage.ToString(), GroupNameTemplate, NewGroupIntent.ToString(),
            CreateUninstallGroupPerPackage.ToString(), UninstallGroupNameTemplate,
            DefaultOperatingSystem, DefaultMinFreeDiskSpaceMB, DefaultMinMemoryMB, DefaultMinProcessors, DefaultMinCpuSpeedMHz,
            DefaultInstallCommand, DefaultUninstallCommand, DefaultRestartBehavior, DefaultMaxRunTimeMinutes, PublishWaitMinutes,
            DefaultPrivacyUrl, DefaultInformationUrl, DisplayNameTemplate,
            DefaultOwner, DefaultDeveloper, DefaultNotification,
        };
        parts.AddRange(ExistingGroups.Select(g => $"group:{g.GroupName}:{g.Intent}"));
        parts.AddRange(ReturnCodes.Select(r => $"code:{r.Code}:{r.Type}:{r.Description}"));
        return string.Join("\u001f", parts);
    }

    private static string Fallback(string text, string fallback) =>
        string.IsNullOrWhiteSpace(text) ? fallback : text.Trim();

    private void Save()
    {
        var invalidCode = ReturnCodes.FirstOrDefault(r => r.ToInfo() == null);
        if (invalidCode != null)
        {
            SaveStatusKind = "warn";
            SaveStatus = $"Return code '{invalidCode.Code}' is not a number. Nothing was saved.";
            return;
        }
        if (Layout.HasFolderNameProblem || Layout.HasVersionFolderProblem)
        {
            SaveStatusKind = "warn";
            SaveStatus = $"Package folder name: {(Layout.HasFolderNameProblem ? Layout.FolderNameProblem : Layout.VersionFolderProblem)} Nothing was saved.";
            return;
        }
        if (HasRemoteStagingProblem)
        {
            SaveStatusKind = "warn";
            SaveStatus = $"Remote test staging folder: {RemoteStagingProblem} Nothing was saved.";
            return;
        }
        // A folder that is there but is not a v4 template would only fail at Generate. A share
        // that can't be reached right now is let through: it may be fine once it is back.
        if (IsPsadtTemplateWrong && Directory.Exists(TemplateFolder(_psadtTemplatePath.Trim())))
        {
            SaveStatusKind = "warn";
            SaveStatus = $"PSADT template path: {PsadtTemplateStatus} Nothing was saved.";
            return;
        }
        // A zip is unpacked now, and the folder it becomes is what gets saved.
        var templateZip = _psadtTemplatePath.Trim().Trim('"');
        if (ZipSource.IsZip(templateZip))
        {
            try
            {
                PSADTTemplatePath = TemplateZip.Unpack(templateZip);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                SaveStatusKind = "warn";
                SaveStatus = $"PSADT template path: {ex.Message} Nothing was saved.";
                return;
            }
        }

        var s = _svc.Settings;
        s.AuthMode = IsInteractive ? AuthMode.Interactive : AuthMode.AppRegistration;
        s.Authentication.TenantId = TenantId;
        s.Authentication.ClientId = ClientId;
        s.Authentication.CertificateThumbprint = AuthThumbprint;

        s.CodeSigning.Enabled = CodeSigningEnabled;
        s.CodeSigning.CertificateThumbprint = CodeSignThumbprint;
        s.CodeSigning.TimestampServer = CodeSignTimestampServer;
        s.CodeSigning.Scope = SigningScope;
        s.CodeSigning.SelectedPaths = SigningSelectedPaths.Trim();
        s.CodeSigning.CertificateName = _selectedCodeSignCert?.FriendlyName ?? CodeSignCertName;
        s.CodeSigning.CertificateSubject = _selectedCodeSignCert?.Subject ?? CodeSignCertSubject;

        s.NetworkPaths.IntuneApplications = IntuneApplicationsPath;
        s.NetworkPaths.PSADTTemplate = PSADTTemplatePath;
        s.NetworkPaths.IntuneWinAppUtil = IntuneWinAppUtilPath;
        s.NetworkPaths.RemoteStagingFolder = RemoteStagingFolder.Trim();
        s.NetworkPaths.PsExec = PsExecPath.Trim().Trim('"');
        s.RemoteTest.Method = RemoteTestMethod;
        s.NetworkPaths.UploadLogsFolder = UploadLogsFolder.Trim();
        s.PackageLayout = Layout.ToConfig();

        s.GroupAssignment.CreateGroupPerPackage = CreateGroupPerPackage;
        s.GroupAssignment.GroupNameTemplate = GroupNameTemplate;
        s.GroupAssignment.NewGroupIntent = NewGroupIntent;
        s.GroupAssignment.CreateUninstallGroupPerPackage = CreateUninstallGroupPerPackage;
        s.GroupAssignment.UninstallGroupNameTemplate = UninstallGroupNameTemplate;
        s.GroupAssignment.ExistingGroups = ExistingGroups
            .Select(g => new AppSettings.ExistingGroupAssignment
            {
                GroupName = g.GroupName,
                Intent = g.Intent
            })
            .ToList();

        s.IntuneDefaults.Requirements = RequirementInfo.Parse(
            DefaultOperatingSystem, DefaultMinFreeDiskSpaceMB, DefaultMinMemoryMB, DefaultMinProcessors, DefaultMinCpuSpeedMHz);
        s.IntuneDefaults.ReturnCodes = ReturnCodes.Select(r => r.ToInfo()).OfType<ReturnCodeInfo>().ToList();

        s.IntuneDefaults.InstallCommand = Fallback(DefaultInstallCommand, AppSettings.IntuneDefaultsConfig.DefaultInstallCommand);
        s.IntuneDefaults.UninstallCommand = Fallback(DefaultUninstallCommand, AppSettings.IntuneDefaultsConfig.DefaultUninstallCommand);
        s.IntuneDefaults.RestartBehavior = DefaultRestartBehavior;
        // Intune accepts 1–1440 minutes; anything else falls back to the portal default.
        s.IntuneDefaults.MaxRunTimeMinutes = int.TryParse(DefaultMaxRunTimeMinutes.Trim(), out var minutes) && minutes is >= 1 and <= 1440
            ? minutes
            : AppSettings.IntuneDefaultsConfig.DefaultMaxRunTimeMinutes;
        DefaultMaxRunTimeMinutes = s.IntuneDefaults.MaxRunTimeMinutes.ToString();
        s.IntuneDefaults.PublishWaitMinutes = int.TryParse(PublishWaitMinutes.Trim(), out var wait) && wait is >= 1 and <= AppSettings.IntuneDefaultsConfig.MaxPublishWaitMinutes
            ? wait
            : AppSettings.IntuneDefaultsConfig.DefaultPublishWaitMinutes;
        PublishWaitMinutes = s.IntuneDefaults.PublishWaitMinutes.ToString();
        s.IntuneDefaults.PrivacyUrl = DefaultPrivacyUrl.Trim();
        s.IntuneDefaults.InformationUrl = DefaultInformationUrl.Trim();
        s.IntuneDefaults.Owner = DefaultOwner.Trim();
        s.IntuneDefaults.Developer = DefaultDeveloper.Trim();
        s.IntuneDefaults.Notifications = AssignmentOptions.NotificationValue(DefaultNotification);
        s.IntuneDefaults.DisplayNameTemplate = Fallback(DisplayNameTemplate, AppSettings.IntuneDefaultsConfig.DefaultDisplayNameTemplate);

        TryPersist();
    }

    /// <summary>Writes the settings file and reports what actually happened.</summary>
    private void TryPersist()
    {
        try
        {
            _svc.Save();
            SaveStatusKind = "ok";
            SaveStatus = $"Settings saved at {DateTime.Now:t}";
            MarkClean();
        }
        catch (Exception ex)
        {
            SaveStatusKind = "warn";
            SaveStatus = $"Settings could not be saved: {ex.Message}";
        }
    }
}
