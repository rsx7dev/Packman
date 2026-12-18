using Packman.Helpers;
using Packman.Models;
using Packman.Services;
using System.Collections.ObjectModel;
using System.IO;

namespace Packman.ViewModels;

/// <summary>
/// The standalone "Upload to Intune" page: pick a built package, set its deploy mode,
/// detection rules, requirements, return codes and assignment groups, and publish.
/// </summary>
public sealed class UploadToIntuneViewModel : PublishFormViewModel
{
    private static readonly string[] NewRuleDependents =
    [
        nameof(IsFileMethod), nameof(IsFileVersionMethod), nameof(IsRegistryMethod),
        nameof(IsMsiMethod), nameof(HasNoMsiProductCode),
    ];

    public UploadToIntuneViewModel() : base(AppServices.Settings, AppServices.Auth)
    {
        AddRuleCommand = new RelayCommand(AddDetectionRule, () => CanAddRule);
        RemoveRuleCommand = new RelayCommand<DetectionRule>(r => { if (r != null) DetectionRules.Remove(r); });
        UploadCommand = new AsyncRelayCommand(UploadAsync, () => UploadEnabled);
        DetectionRules.CollectionChanged += (_, _) =>
            RaiseAll(nameof(HasDetectionRule), nameof(DetectionState), nameof(DetectionDetail));
        GroupPicker.SelectedGroups.CollectionChanged += (_, _) =>
            RaiseAll(nameof(HasAssignment), nameof(AssignmentState), nameof(AssignmentDetail));
        Auth.StateChanged += RaiseConnection;

        Publish.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PublishRunViewModel.IsPublishing))
                UploadCommand.RaiseCanExecuteChanged();
            if (e.PropertyName is nameof(PublishRunViewModel.IsPublishing) or nameof(PublishRunViewModel.StatusText))
                OnPropertyChanged(nameof(FooterText));
        };
        Publish.Dismissed += succeeded =>
        {
            if (succeeded) ClearForm();
            UploadCommand.RaiseCanExecuteChanged();
        };
    }

    // ── Sign-in state ───────────────────────────────────
    public string ConnectionLabel => Auth.IsSignedIn ? "Connected" : "Not connected";
    public string ConnectionDetail => Auth.IsSignedIn ? Auth.TenantName : "";

    /// <summary>Refreshes sign-in and settings dependent text.</summary>
    public void Refresh()
    {
        RaiseConnection();
        // Settings may have changed: locked requirements and return codes follow them.
        if (!OverrideRequirements) ApplyIntuneDefaults();
        RaiseAll(nameof(InstallCommandPreview), nameof(UninstallCommandPreview), nameof(CommandsReady), nameof(CommandsState), nameof(InstallSummaryText));
        UploadCommand.RaiseCanExecuteChanged();
    }

    // Property changes only: the auth service can raise this off the UI thread.
    private void RaiseConnection() => RaiseAll(
        nameof(IsSignedIn), nameof(IsNotSignedIn), nameof(SignedInUser), nameof(TenantName),
        nameof(ConnectionLabel), nameof(ConnectionDetail), nameof(CanAttemptPublish), nameof(ShowSignInCallout));

    /// <summary>Centre of the footer: the publish status while publishing, else the last problem, else the idle note.</summary>
    public string FooterText =>
        Publish.IsPublishing ? Publish.StatusText
        : HasValidationError ? ValidationError
        : "Nothing has been uploaded yet.";

    // ── Package selection ───────────────────────────────
    private string _packageRoot = "";
    public string PackageRoot { get => _packageRoot; private set => Set(ref _packageRoot, value); }

    private string _packageFolderName = "";
    public string PackageFolderName { get => _packageFolderName; private set => Set(ref _packageFolderName, value); }

    private bool _isValidated;
    public bool IsValidated
    {
        get => _isValidated;
        private set { if (Set(ref _isValidated, value)) UploadCommand.RaiseCanExecuteChanged(); }
    }

    private string _validationError = "";
    public string ValidationError
    {
        get => _validationError;
        private set => Set(ref _validationError, value, [nameof(HasValidationError), nameof(FooterText)]);
    }
    public bool HasValidationError => !string.IsNullOrEmpty(ValidationError);

    private string _appName = "";
    public string AppName { get => _appName; private set => Set(ref _appName, value, [nameof(DisplayTitle)]); }

    private string _manufacturer = "";
    public string Manufacturer { get => _manufacturer; private set => Set(ref _manufacturer, value, [nameof(DisplayTitle)]); }

    private string _version = "";
    public string Version { get => _version; private set => Set(ref _version, value); }

    private string _installContext = "System";
    public string InstallContext { get => _installContext; private set => Set(ref _installContext, value, [nameof(InstallSummaryText)]); }
    protected override string PackageContext => InstallContext;

    // AppArch from the script; empty when it has none, which lets the upload allow every architecture.
    private string _architecture = "";
    protected override string PackageArchitecture => _architecture;

    private string _packageMeta = "";
    /// <summary>"version · arch · context" for the identity tile.</summary>
    public string PackageMeta { get => _packageMeta; private set => Set(ref _packageMeta, value); }

    private string _packageIconPath = "";
    /// <summary>First file in the package's Icon folder, if any.</summary>
    public string PackageIconPath { get => _packageIconPath; private set => Set(ref _packageIconPath, value); }
    /// <summary>Makes <paramref name="imagePath"/> the package's icon and shows it.</summary>
    public void ChangeIcon(string imagePath) => PackageIconPath = PsadtLayout.ReplaceIcon(_packageRoot, imagePath);

    private string _sizeText = "";
    public string SizeText { get => _sizeText; private set => Set(ref _sizeText, value); }

    public string DisplayTitle => GroupAssignmentNamer.VendorAndName(Manufacturer, AppName);

    private string _intuneDisplayName = "";
    /// <summary>Title in Intune. Seeded from the package metadata, editable before upload.</summary>
    public string IntuneDisplayName { get => _intuneDisplayName; set => Set(ref _intuneDisplayName, value); }

    /// <summary>
    /// Validates a folder as a v4 package and pulls metadata, install context and an
    /// MSI detection rule out of it.
    /// </summary>
    public void ProcessSelectedFolder(string selectedPath)
    {
        ValidationError = "";
        try
        {
            var root = PsadtLayout.PackageRoot(selectedPath);
            if (!PsadtLayout.IsPackage(root))
            {
                Fail($"{PsadtLayout.SetupFileName} not found. Select the package folder that contains the Application folder.");
                return;
            }

            var scriptPath = PsadtScript.Find(root);
            if (scriptPath == null)
            {
                Fail($"{PsadtLayout.ScriptName} not found in the Application folder.");
                return;
            }

            var script = PsadtScript.Load(scriptPath);
            Manufacturer = script.Vendor;
            AppName = script.AppName;
            Version = script.AppVersion;
            InstallContext = script.InstallContext;
            _architecture = script.AppArch;
            OnPropertyChanged(nameof(InheritedRequirementsText));
            PackageMeta = string.Join(" · ", new[] { Version, _architecture, InstallContext }.Where(v => !string.IsNullOrWhiteSpace(v)));

            PackageIconPath = PsadtLayout.FindIcon(root) ?? "";

            // A different package starts from the saved defaults, as the wizard does.
            if (root != PackageRoot)
            {
                ResetToSettings();
                SelectedDeployMode = PsadtLayout.DeployModeDefault;
            }

            IntuneDisplayName = GroupAssignmentNamer.BuildDisplayName(
                Settings.IntuneDefaults.DisplayNameTemplate, Manufacturer, AppName, Version);

            PackageRoot = root;
            PackageFolderName = new DirectoryInfo(root).Name;

            BuildDetectionRules(root);
            IsValidated = true;

            // The share can be slow; the size arrives when it arrives.
            SizeText = "…";
            ErrorReporter.FireAndForget(async () =>
            {
                var size = await Task.Run(() => DirectoryCopy.TotalSize(root));
                if (PackageRoot == root) SizeText = ByteSize.Format(size);
            });
        }
        catch (Exception ex)
        {
            Fail($"Could not read package: {ex.Message}");
        }
    }

    private void Fail(string message)
    {
        IsValidated = false;
        ValidationError = message;
    }

    // ── Detection rules ─────────────────────────────────
    public ObservableCollection<DetectionRule> DetectionRules { get; } = new();

    /// <summary>Product code of the staged MSI, used to pre-fill MSI detection.</summary>
    private string _msiProductCode = "";

    // An MSI package gets its product code as the rule: it is exact and needs no guessing
    // at an install path. Anything else starts empty; the packager adds a rule.
    private void BuildDetectionRules(string root)
    {
        DetectionRules.Clear();
        _msiProductCode = "";
        try
        {
            var filesFolder = PsadtLayout.FilesFolder(root);
            var msiFile = Directory.Exists(filesFolder)
                ? Directory.GetFiles(filesFolder, "*.msi", SearchOption.TopDirectoryOnly).FirstOrDefault()
                : null;
            if (msiFile != null)
            {
                var msi = MsiInfoService.ExtractMsiInfo(msiFile);
                if (msi.IsValid && !string.IsNullOrEmpty(msi.ProductCode))
                {
                    _msiProductCode = msi.ProductCode;
                    DetectionRules.Add(DetectionRuleFactory.Msi(msi.ProductCode));
                }
            }
        }
        catch { /* leave the list empty; the packager adds a rule by hand */ }

        NewRuleProductCode = _msiProductCode;
        OnPropertyChanged(nameof(HasNoMsiProductCode));
    }

    public List<string> DetectionMethods { get; } = DetectionMethod.All;
    public IReadOnlyList<string> RegistryHives { get; } = RegistryHiveNames.All;
    public ObservableCollection<string> Operators { get; } =
        new() { "greaterThanOrEqual", "equal", "notEqual", "greaterThan", "lessThan", "lessThanOrEqual" };

    private string _newRuleMethod = DetectionMethod.FileExists;
    public string NewRuleMethod
    {
        get => _newRuleMethod;
        set
        {
            if (!Set(ref _newRuleMethod, value)) return;
            if (IsMsiMethod && string.IsNullOrWhiteSpace(_newRuleProductCode))
                NewRuleProductCode = _msiProductCode;
            RaiseAll(NewRuleDependents);
            AddRuleCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsFileMethod => _newRuleMethod is DetectionMethod.FileExists or DetectionMethod.FileVersion;
    public bool IsFileVersionMethod => _newRuleMethod == DetectionMethod.FileVersion;
    public bool IsRegistryMethod => _newRuleMethod == DetectionMethod.RegistryKey;
    public bool IsMsiMethod => _newRuleMethod == DetectionMethod.MsiProductCode;

    /// <summary>MSI detection selected but no product code was found.</summary>
    public bool HasNoMsiProductCode => IsMsiMethod && string.IsNullOrWhiteSpace(_msiProductCode);

    private string _newRulePath = "";
    public string NewRulePath { get => _newRulePath; set { if (Set(ref _newRulePath, value)) AddRuleCommand.RaiseCanExecuteChanged(); } }

    private string _newRuleName = "";
    public string NewRuleName { get => _newRuleName; set { if (Set(ref _newRuleName, value)) AddRuleCommand.RaiseCanExecuteChanged(); } }

    private string _newRuleOperator = DetectionRuleFactory.DefaultVersionOperator;
    public string NewRuleOperator { get => _newRuleOperator; set => Set(ref _newRuleOperator, value); }

    private string _newRuleValue = "";
    public string NewRuleValue { get => _newRuleValue; set { if (Set(ref _newRuleValue, value)) AddRuleCommand.RaiseCanExecuteChanged(); } }

    private string _newRuleHive = RegistryHiveNames.LocalMachine;
    public string NewRuleHive { get => _newRuleHive; set { if (Set(ref _newRuleHive, value)) AddRuleCommand.RaiseCanExecuteChanged(); } }

    private string _newRuleKeyPath = "";
    public string NewRuleKeyPath { get => _newRuleKeyPath; set { if (Set(ref _newRuleKeyPath, value)) AddRuleCommand.RaiseCanExecuteChanged(); } }

    private string _newRuleValueName = "";
    public string NewRuleValueName { get => _newRuleValueName; set => Set(ref _newRuleValueName, value); }

    private string _newRuleProductCode = "";
    public string NewRuleProductCode
    {
        get => _newRuleProductCode;
        set { if (Set(ref _newRuleProductCode, value)) AddRuleCommand.RaiseCanExecuteChanged(); }
    }

    // The same completeness the wizard's Configure step asks for.
    public bool CanAddRule => _newRuleMethod switch
    {
        DetectionMethod.RegistryKey => !string.IsNullOrWhiteSpace(NewRuleKeyPath) && !string.IsNullOrWhiteSpace(NewRuleHive),
        DetectionMethod.MsiProductCode => DetectionInput.NormalizeProductCode(NewRuleProductCode) != null,
        DetectionMethod.FileVersion => !string.IsNullOrWhiteSpace(NewRulePath) && !string.IsNullOrWhiteSpace(NewRuleName)
                                       && DetectionInput.IsVersion(NewRuleValue),
        _ => !string.IsNullOrWhiteSpace(NewRulePath) && !string.IsNullOrWhiteSpace(NewRuleName),
    };

    private void AddDetectionRule()
    {
        var rule = DetectionRuleFactory.FromMethod(
            _newRuleMethod,
            NewRulePath, NewRuleName, NewRuleValue, NewRuleOperator,
            NewRuleHive, NewRuleKeyPath, NewRuleValueName,
            NewRuleProductCode,
            is32BitApp: string.Equals(_architecture, "x86", StringComparison.OrdinalIgnoreCase));
        if (rule == null) return;

        DetectionRules.Add(rule);
        switch (_newRuleMethod)
        {
            case DetectionMethod.RegistryKey:
                NewRuleKeyPath = "";
                NewRuleValueName = "";
                break;
            case DetectionMethod.MsiProductCode:
                break;
            default:
                NewRulePath = "";
                NewRuleName = "";
                NewRuleValue = "";
                break;
        }
    }

    public bool HasDetectionRule => DetectionRules.Count > 0;
    public string DetectionState => HasDetectionRule ? "Ready" : "Incomplete";
    public string DetectionDetail => DetectionRules.Count switch
    {
        0 => "Add a detection rule",
        1 => "1 rule",
        var n => $"{n} rules",
    };

    // ── Assignment groups ───────────────────────────────
    /// <summary>Shared group picker; each group carries its own intent.</summary>
    public GroupPickerViewModel GroupPicker { get; } = new();

    public bool HasAssignment => GroupPicker.SelectedGroups.Count > 0;
    public string AssignmentState => GroupPicker.SelectedGroups.Count switch
    {
        0 => "Unassigned",
        1 => "1 group",
        var n => $"{n} groups",
    };
    public string AssignmentDetail => HasAssignment ? "" : "Publishes without an assignment.";

    // ── Publishing ──────────────────────────────────────
    public bool UploadEnabled =>
        IsValidated && CanAttemptPublish && !Publish.IsPublishing;

    private async Task UploadAsync()
    {
        if (!UploadEnabled) return;

        if (DetectionRules.Count == 0)
        {
            ValidationError = "Add at least one detection rule before publishing; Intune would accept the app and never detect it.";
            return;
        }

        if (ReturnCodeProblem is { } returnCodeProblem)
        {
            ValidationError = returnCodeProblem;
            return;
        }
        ValidationError = "";

        if (await ConnectForPublishAsync(createsGroups: false) is { } connectProblem)
        {
            ValidationError = connectProblem;
            return;
        }
        if (!await PublishGuard.ConfirmNewAppAsync(PackageRoot, Auth,
                id => AppServices.Apps.ApplicationExistsAsync(id), AppServices.Dialogs))
            return;
        var appInfo = new ApplicationInfo
        {
            Name = AppName.Trim(),
            Manufacturer = string.IsNullOrWhiteSpace(Manufacturer) ? "Unknown" : Manufacturer.Trim(),
            Version = string.IsNullOrWhiteSpace(Version) ? "1.0.0" : Version.Trim(),
            SourcesPath = PackageRoot,
            InstallContext = InstallContext,
            Architecture = _architecture,
            DisplayName = IntuneDisplayName,
        };

        await RunPublishAsync(
            $"Publishing {DisplayTitle}…",
            new PublishRequest(appInfo, PackageRoot, DetectionRules.ToList(), InstallCommandPreview, UninstallCommandPreview,
                appInfo.DisplayName, appInfo.InstallContext)
            {
                IconPath = string.IsNullOrEmpty(PackageIconPath) ? null : PackageIconPath,
                PickedGroups = GroupPicker.AssignableGroups,
            });
    }

    /// <summary>Clears every package-derived field for the next package.</summary>
    private void ClearForm()
    {
        IsValidated = false;
        ValidationError = "";
        PackageRoot = "";
        PackageFolderName = "";
        AppName = "";
        Manufacturer = "";
        Version = "";
        InstallContext = "System";
        _architecture = "";
        PackageMeta = "";
        PackageIconPath = "";
        SizeText = "";
        IntuneDisplayName = "";
        DetectionRules.Clear();
        GroupPicker.SelectedGroups.Clear();
        _msiProductCode = "";
        NewRuleMethod = DetectionMethod.FileExists;
        NewRulePath = NewRuleName = NewRuleValue = NewRuleKeyPath = NewRuleValueName = NewRuleProductCode = "";
        NewRuleHive = RegistryHiveNames.LocalMachine;
        NewRuleOperator = DetectionRuleFactory.DefaultVersionOperator;
        OnPropertyChanged(nameof(HasNoMsiProductCode));
        ResetToSettings();
        SelectedDeployMode = PsadtLayout.DeployModeDefault;
    }

    // ── Commands ────────────────────────────────────────
    public RelayCommand AddRuleCommand { get; }
    public RelayCommand<DetectionRule> RemoveRuleCommand { get; }
    public AsyncRelayCommand UploadCommand { get; }
}
