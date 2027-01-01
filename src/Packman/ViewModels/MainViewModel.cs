using Packman.Helpers;
using Packman.Models;
using Packman.Services;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;

namespace Packman.ViewModels;

/// <summary>Which optional tool page is covering the wizard, if any.</summary>
public enum PackageTool { None, EditScript, RemoteTest }

public sealed class MainViewModel : ObservableObject
{
    private readonly SettingsService _settingsService;
    private readonly IntuneAuthService _auth;

    public SettingsService SettingsService => _settingsService;

    public ObservableCollection<StepViewModel> Steps { get; }
    public CreatePackageViewModel CreatePackage { get; } = new();
    public WingetImportViewModel Winget { get; }
    public UpgradePackageViewModel Upgrade { get; } = new();
    public UploadStepViewModel Upload { get; }
    public RemoteTestViewModel RemoteTest { get; }

    /// <summary>The welcome card on the Create page: prerequisites and the EXE switches step.</summary>
    public SetupChecklistViewModel Checklist { get; }

    /// <summary>State of the in-app script editor (tabs, dirty files, search).</summary>
    public EditorSessionViewModel Editor { get; }

    private readonly IDialogService _dialogs = AppServices.Dialogs;

    private string _screenTitle = "Create Package";
    /// <summary>The page shown in the header and the window title.</summary>
    public string ScreenTitle { get => _screenTitle; set => Set(ref _screenTitle, value); }

    private bool _isNavHidden;
    /// <summary>True when the left nav is hidden and the bottom menu bar is shown. Remembered across runs.</summary>
    public bool IsNavHidden
    {
        get => _isNavHidden;
        set
        {
            if (!Set(ref _isNavHidden, value)) return;
            _settingsService.Settings.NavHidden = value;
            try
            {
                _settingsService.Save();
            }
            catch (Exception)
            {
                // The choice still applies for this run; it just won't be remembered.
            }
        }
    }

    public RelayCommand ToggleNavCommand { get; }

    /// <summary>True while the dark palette is showing; picks the title bar's sun or moon.</summary>
    public bool IsDarkTheme => ThemeService.IsDark;

    /// <summary>Title bar shortcut for Settings ▸ Appearance: flips between Dark and Light and remembers it.</summary>
    public RelayCommand ToggleThemeCommand { get; }

    private void ToggleTheme()
    {
        var theme = ThemeService.IsDark ? AppTheme.Light : AppTheme.Dark;
        _settingsService.Settings.Theme = theme;
        ThemeService.Apply(theme);
        try
        {
            _settingsService.Save();
        }
        catch (Exception)
        {
            // The theme still applies for this run; it just won't be remembered.
        }
    }

    private const int GenerateStep = 0;
    private const int UploadStep = 1;
    private const int ReviewStep = 2;

    private bool _isUpgradeMode;
    public bool IsUpgradeMode
    {
        get => _isUpgradeMode;
        set
        {
            if (!Set(ref _isUpgradeMode, value)) return;
            RaiseAll(nameof(PrimaryLabel), nameof(StepHint));
            RaisePrimaryState();
        }
    }

    public RelayCommand BackCommand { get; }
    public AsyncRelayCommand PrimaryCommand { get; }
    public RelayCommand<int> GoToStepCommand { get; }
    public RelayCommand OpenEditToolCommand { get; }
    /// <summary>Adds the script's deferral exit code to the return codes as Retry.</summary>
    public RelayCommand MapDeferReturnCodeCommand { get; }
    public RelayCommand OpenTestToolCommand { get; }
    public AsyncRelayCommand CloseToolCommand { get; }
    public AsyncRelayCommand ContinueToUploadCommand { get; }
    public RelayCommand OpenPackageFolderCommand { get; }

    /// <summary>Clears the wizard so a second package can be built without restarting.</summary>
    public AsyncRelayCommand NewPackageCommand { get; }

    private int _currentStepIndex;
    public int CurrentStepIndex
    {
        get => _currentStepIndex;
        set
        {
            if (value < 0 || value >= Steps.Count) return;
            if (!Set(ref _currentStepIndex, value)) return;
            for (int i = 0; i < Steps.Count; i++)
            {
                Steps[i].IsCurrent = i == value;
                Steps[i].IsDone = i < value;
            }
            if (value == UploadStep) Upload.RefreshFromPackage();
            if (value == ReviewStep) Upload.RefreshReview();
            if (value != GenerateStep) ErrorReporter.FireAndForget(RefreshPackageIssuesAsync);
            OnPropertyChanged(nameof(PrimaryLabel));
            OnPropertyChanged(nameof(StepHint));
            OnPropertyChanged(nameof(IsLastStep));
            OnPropertyChanged(nameof(StepPosition));
            OnPropertyChanged(nameof(ShowPrimaryKeyHint));
            RefreshStepLocks();
            RaisePrimaryState();
        }
    }

    private const string RunningLock = "Locked while running";
    private const string NeedsPackageLock = "Needs a package";

    private bool _isRepublishing;
    /// <summary>Set by the window while the Application detail page republishes content.</summary>
    public bool IsRepublishing
    {
        get => _isRepublishing;
        set { if (Set(ref _isRepublishing, value)) RefreshStepLocks(); }
    }

    private bool _isUploadPageRunning;
    /// <summary>Set by the window while the standalone Upload page publishes.</summary>
    public bool IsUploadPageRunning
    {
        get => _isUploadPageRunning;
        set { if (Set(ref _isUploadPageRunning, value)) RefreshStepLocks(); }
    }

    /// <summary>A generate, upgrade, publish or republish is in flight; the stepper and Back wait for it.</summary>
    public bool IsJobRunning => CreatePackage.IsGenerating || Upgrade.IsBusy || Upload.Publish.IsRunning || IsRepublishing || IsUploadPageRunning;

    private string? _backLockReason;
    public string? BackLockReason { get => _backLockReason; private set => Set(ref _backLockReason, value); }

    /// <summary>Re-evaluates which steps can be entered and tells the stepper and Back why not.</summary>
    private void RefreshStepLocks()
    {
        foreach (var step in Steps)
        {
            step.LockReason = IsJobRunning ? RunningLock
                            : step.Index > CurrentStepIndex && !HasPackage ? NeedsPackageLock
                            : null;
        }
        BackLockReason = IsJobRunning ? RunningLock : null;
        OnPropertyChanged(nameof(IsJobRunning));
        NewPackageCommand.RaiseCanExecuteChanged();
        GoToStepCommand.RaiseCanExecuteChanged();
        BackCommand.RaiseCanExecuteChanged();
    }

    // ── Optional tool pages (Edit Script / Remote Test) ─────────────────
    private PackageTool _activeTool = PackageTool.None;
    public PackageTool ActiveTool
    {
        get => _activeTool;
        private set
        {
            if (!Set(ref _activeTool, value)) return;
            // Edit script may have fixed, or introduced, a problem the check reports.
            if (value == PackageTool.None && CurrentStepIndex != GenerateStep)
                ErrorReporter.FireAndForget(RefreshPackageIssuesAsync);
            OnPropertyChanged(nameof(IsWizard));
            OnPropertyChanged(nameof(ShowActivityButton));
            OnPropertyChanged(nameof(IsToolOpen));
            OnPropertyChanged(nameof(IsEditToolOpen));
            OnPropertyChanged(nameof(IsTestToolOpen));
            OnPropertyChanged(nameof(ToolTitle));
            OnPropertyChanged(nameof(ToolSubtitle));
        }
    }

    public bool IsWizard => _activeTool == PackageTool.None;

    // The window opens on Create package.
    private bool _pageHasActivity = true;
    private bool _pageIsCreate = true;

    /// <summary>The title bar's Activity toggle shows on the pages that run jobs (and show the Activity panel).</summary>
    public bool ShowActivityButton => _pageHasActivity && (!_pageIsCreate || IsWizard);

    /// <summary>The window switched pages: whether the new one has the Activity panel, and whether it is Create.</summary>
    public void SetActivePage(bool hasActivity, bool isCreate)
    {
        _pageHasActivity = hasActivity;
        _pageIsCreate = isCreate;
        OnPropertyChanged(nameof(ShowActivityButton));
    }

    public bool IsToolOpen => _activeTool != PackageTool.None;

    public bool IsEditToolOpen => _activeTool == PackageTool.EditScript;
    public bool IsTestToolOpen => _activeTool == PackageTool.RemoteTest;

    public string ToolTitle => _activeTool switch
    {
        PackageTool.EditScript => "Edit script",
        PackageTool.RemoteTest => "Remote test",
        _ => "",
    };

    public string ToolSubtitle => _activeTool switch
    {
        PackageTool.EditScript => "Review and customize the generated PSADT deployment files",
        PackageTool.RemoteTest => "Test the generated package on a remote Windows device",
        _ => "",
    };


    // ── Package state surfaced to the Generate screen ───────────────────
    public bool HasPackage => !string.IsNullOrEmpty(CreatePackage.CurrentPackagePath);
    public bool CanEditPackageInputs => !HasPackage && !CreatePackage.IsGenerating && !Upgrade.IsBusy;

    /// <summary>Trailing folder name, for the tool breadcrumb.</summary>
    public string PackageName
    {
        get
        {
            var path = CreatePackage.CurrentPackagePath;
            return string.IsNullOrEmpty(path) ? "" : Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
        }
    }

    public string PackagePathShort => HasPackage ? CreatePackage.CurrentPackagePath : "no package yet";

    public string PrimaryLabel
    {
        get
        {
            if (CurrentStepIndex == GenerateStep)
            {
                if (HasPackage) return "Continue to configure";
                return IsUpgradeMode ? "Upgrade package" : "Generate package";
            }
            if (CurrentStepIndex == UploadStep) return "Continue to review";
            return "Publish to Intune";
        }
    }

    public string StepHint => CurrentStepIndex switch
    {
        GenerateStep => HasPackage ? "Package ready. Edit or test it before you configure." : "Creates files on your share. Nothing is uploaded yet.",
        UploadStep => "Configuration only. Nothing has been uploaded.",
        ReviewStep when Upload.ConfigurationProblem is { } problem => $"Fix this on Configure first: {problem}",
        _ => "Publishing builds the .intunewin and creates the app and assignment in Microsoft Intune."
    };

    public bool IsLastStep => CurrentStepIndex == Steps.Count - 1;

    /// <summary>The ↵ hint hides while an upload is in flight.</summary>
    public bool ShowPrimaryKeyHint => !Upload.Publish.IsRunning;

    public string StepPosition => $"step {CurrentStepIndex + 1} of {Steps.Count}";

    // ── Gates on the primary button ─────────────────────────────────────
    /// <summary>
    /// The first input Generate still needs, or null. String checks only: CanExecute runs often,
    /// and the paths are checked for real when the package is built.
    /// </summary>
    public string? GenerateLockReason
    {
        get
        {
            if (CurrentStepIndex != GenerateStep || HasPackage || IsUpgradeMode) return null;
            var paths = _settingsService.Settings.NetworkPaths;
            return Blank(CreatePackage.SourcesPath) ? "Choose the installer or source folder"
                : Blank(CreatePackage.AppName) ? "Enter the application name"
                : Blank(CreatePackage.Manufacturer) ? "Enter the manufacturer"
                : Blank(CreatePackage.Version) ? "Enter the version"
                : Blank(paths.IntuneApplications) ? "Set the output share in Settings"
                : null;
        }
    }

    public bool CanGenerate => GenerateLockReason == null;

    private static bool Blank(string? value) => string.IsNullOrWhiteSpace(value);

    /// <summary>Why the primary button is disabled, for its tooltip; null when it is not.</summary>
    public string? PrimaryLockReason => CurrentStepIndex switch
    {
        GenerateStep => GenerateLockReason,
        ReviewStep when !Upload.CanAttemptPublish => "Sign in to Intune on the Settings page first",
        ReviewStep when _packageIssues == null => "Checking the package…",
        ReviewStep when _packageIssues is { Count: > 0 } issues => issues[0],
        ReviewStep when Upload.ConfigurationProblem is { } problem => problem,
        _ => null,
    };

    private void RaisePrimaryState()
    {
        RaiseAll(nameof(GenerateLockReason), nameof(CanGenerate), nameof(PrimaryLockReason), nameof(CanPublish), nameof(StepHint));
        PrimaryCommand.RaiseCanExecuteChanged();
    }

    // ── Package readiness (checked on Configure and Review) ─────────────
    private IReadOnlyList<string>? _packageIssues;
    private int _packageCheckSequence;

    /// <summary>What PackagePreflight found; null while the check runs.</summary>
    public IReadOnlyList<string>? PackageIssues
    {
        get => _packageIssues;
        private set
        {
            if (!Set(ref _packageIssues, value, [nameof(PackageReady), nameof(PackageState), nameof(PackageStateKind), nameof(PackageIssue)])) return;
            RaisePrimaryState();
        }
    }

    public bool PackageReady => HasPackage && _packageIssues is { Count: 0 };

    public string PackageState => !HasPackage ? "Not generated"
        : _packageIssues == null ? "Checking…"
        : _packageIssues.Count == 0 ? "Ready"
        : "Needs attention";

    public string PackageStateKind => !HasPackage ? "bad" : _packageIssues == null ? "pending" : _packageIssues.Count == 0 ? "ok" : "bad";

    /// <summary>The first issue, for the rail's status row.</summary>
    public string PackageIssue => _packageIssues?.FirstOrDefault() ?? "";

    public bool CanPublish => Upload.CanAttemptPublish && PackageReady && Upload.ConfigurationProblem == null;

    /// <summary>Re-runs the package checks. It reads the script on the share, so it never runs on the UI thread.</summary>
    private async Task RefreshPackageIssuesAsync()
    {
        var sequence = ++_packageCheckSequence;
        var path = CreatePackage.CurrentPackagePath;
        PackageIssues = null;
        if (string.IsNullOrEmpty(path)) return;

        ScriptReview = null;
        var (issues, review) = await Task.Run(() => (PackagePreflight.Check(path), ReviewScript(path)));
        // A newer check, or another package, owns the result now.
        if (sequence != _packageCheckSequence) return;
        PackageIssues = issues;
        ScriptReview = review;
    }

    // ── Suggestions (shown on Review; they never block publishing) ──────
    private ScriptReview? _scriptReview;
    private int _deferExitCode = PsadtConfig.DefaultDeferExitCode;

    private ScriptReview? ScriptReview
    {
        get => _scriptReview;
        set { _scriptReview = value; RaiseSuggestions(); }
    }

    private void RaiseSuggestions() => RaiseAll(nameof(Suggestions), nameof(HasScriptSuggestions), nameof(HasSuggestions), nameof(NeedsDeferReturnCode), nameof(DeferReturnCodeText));

    /// <summary>Reads the script for advice; null when it cannot be read or does not parse (preflight reports that).</summary>
    private ScriptReview? ReviewScript(string packageRoot)
    {
        try
        {
            var application = PsadtLayout.ApplicationFolder(packageRoot);
            _deferExitCode = PsadtConfig.DeferExitCode(application);
            return ScriptAdvisor.Review(File.ReadAllText(PsadtLayout.ScriptPath(packageRoot)), ScriptContext.ForPackage(application));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The script lets users defer, and Intune would report the deferral's exit code as a failure.</summary>
    public bool NeedsDeferReturnCode => _scriptReview is { AllowsDeferral: true }
        && !Upload.ReturnCodes.Any(r => r.Code.Trim() == _deferExitCode.ToString() && r.Type == ReturnCodeType.Retry);

    public string DeferReturnCodeText =>
        $"The script lets users defer, and PSADT then exits with {_deferExitCode}. Intune reports that as a failed install unless {_deferExitCode} is mapped to Retry.";

    public IReadOnlyList<string> Suggestions =>
        _scriptReview?.Advice.Take(6).Select(a => $"Script line {a.Line}: {a.Message}").ToList() ?? [];

    public bool HasScriptSuggestions => Suggestions.Count > 0;
    public bool HasSuggestions => HasScriptSuggestions || NeedsDeferReturnCode;

    private void MapDeferReturnCode()
    {
        var code = _deferExitCode.ToString();
        // This package's own return codes from here on, so a settings save does not put the defaults back.
        Upload.OverrideRequirements = true;
        foreach (var row in Upload.ReturnCodes.Where(r => r.Code.Trim() == code).ToList()) Upload.ReturnCodes.Remove(row);
        Upload.ReturnCodes.Add(new ReturnCodeRow(_deferExitCode, ReturnCodeType.Retry, "User deferred the installation", r => Upload.ReturnCodes.Remove(r)));
        RaiseSuggestions();
    }

    // ── First-run card ──────────────────────────────────────────────────
    /// <summary>Only before a package exists: afterwards the page is about that package.</summary>
    public bool ShowSetupChecklist => Checklist.IsVisible && !HasPackage;

    // ── Intune connection (title bar pill and rails) ────────────────────
    public bool IsConnected => _auth.IsSignedIn;
    public string ConnectionLabel => _auth.IsSignedIn ? "Connected" : "Not connected";
    public string TenantName => _auth.IsSignedIn ? _auth.TenantName : "Not signed in";
    public string ConnectionStatusText => _auth.IsSignedIn
        ? $"Connected to Microsoft Intune · tenant {_auth.TenantName} · {_auth.SignedInUser}"
        : "Not connected. Sign in on the Settings page.";

    // ── Package preview (rail beside the Package step) ──────────────────
    public bool OutputShareReady => !string.IsNullOrWhiteSpace(_settingsService.Settings.NetworkPaths.IntuneApplications);
    public string OutputShare => OutputShareReady ? _settingsService.Settings.NetworkPaths.IntuneApplications : "Not set";

    /// <summary>
    /// Where the package lands: the real folder once generated, otherwise the folder the
    /// current name and version resolve to on the output share.
    /// </summary>
    public string PackageFolderPreview
    {
        get
        {
            if (HasPackage) return CreatePackage.CurrentPackagePath;
            if (!OutputShareReady) return "Set the output share in Settings";
            if (string.IsNullOrWhiteSpace(CreatePackage.AppName)) return "Enter the application name";
            try
            {
                var app = CreatePackage.BuildApplicationInfo();
                return PackagePaths.PackageFolder(_settingsService.Settings.NetworkPaths.IntuneApplications,
                    _settingsService.Settings.PackageLayout.Naming, app.Manufacturer, app.Name, app.Version, app.Architecture);
            }
            catch (Exception)
            {
                return "Check the name and version";
            }
        }
    }

    /// <summary><see cref="PackageFolderPreview"/> relative to the output share, which is the same for every package.</summary>
    public string PackageFolderRelative
    {
        get
        {
            var full = PackageFolderPreview;
            if (!OutputShareReady) return full;
            var root = _settingsService.Settings.NetworkPaths.IntuneApplications.TrimEnd('\\', '/') + "\\";
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full[root.Length..] : full;
        }
    }

    /// <summary>Settings saved: paths and defaults the rails summarise may have changed.</summary>
    public void RefreshFromSettings()
    {
        RaiseAll(nameof(OutputShareReady), nameof(OutputShare), nameof(PackageFolderPreview), nameof(PackageFolderRelative), nameof(PackageFolders));
        CreatePackage.PsadtLogFolder = PsadtConfig.LogFolder(_settingsService.Settings.NetworkPaths.PSADTTemplateInUse);
        Upload.SettingsChanged();
        Upload.RaiseReadiness();
        RaisePrimaryState();
    }

    /// <summary>The folders a new package gets, as listed on the Create page.</summary>
    public IReadOnlyList<string> PackageFolders
    {
        get
        {
            var layout = _settingsService.Settings.PackageLayout;
            return new[] { PsadtLayout.ApplicationFolderName, PsadtLayout.IntuneFolderName }
                .Concat(PsadtLayout.OptionalFolders(layout.IconFolder, layout.ExtraFolders))
                .Select(folder => folder + "\\").ToList();
        }
    }

    public MainViewModel() : this(AppServices.Settings, AppServices.Auth) { }

    /// <summary>Tests: a settings file and sign-in of their own instead of the app's.</summary>
    internal MainViewModel(SettingsService settingsService, IntuneAuthService auth)
    {
        _settingsService = settingsService;
        _auth = auth;
        Winget = new WingetImportViewModel(CreatePackage);
        Upload = new UploadStepViewModel(CreatePackage, _settingsService, _auth);
        Upload.ReturnCodes.CollectionChanged += (_, _) => RaiseSuggestions();
        MapDeferReturnCodeCommand = new RelayCommand(MapDeferReturnCode);
        RemoteTest = new RemoteTestViewModel(_settingsService, CreatePackage, hasPublishStep: true);
        Editor = new EditorSessionViewModel(CreatePackage, _dialogs);
        Checklist = new SetupChecklistViewModel(_settingsService, _auth);
        Checklist.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SetupChecklistViewModel.IsVisible))
                OnPropertyChanged(nameof(ShowSetupChecklist));
        };

        Steps = new ObservableCollection<StepViewModel>
        {
            new(GenerateStep, "Package", "Installer and details"),
            new(UploadStep,   "Configure", "Detection, requirements, groups"),
            new(ReviewStep,   "Review & publish", "Check, then send to Intune") { IsLast = true },
        };

        _isNavHidden = _settingsService.Settings.NavHidden;
        ToggleNavCommand = new RelayCommand(() => IsNavHidden = !IsNavHidden);
        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        ThemeService.Changed += () => OnPropertyChanged(nameof(IsDarkTheme));

        BackCommand     = new RelayCommand(() => CurrentStepIndex--, () => CurrentStepIndex > 0 && !IsJobRunning);
        PrimaryCommand  = new AsyncRelayCommand(OnPrimaryAsync, () => !CreatePackage.IsGenerating && !Upgrade.IsBusy && !Upload.Publish.IsPublishing
                                                                    && (CurrentStepIndex != GenerateStep || CanGenerate)
                                                                    && (CurrentStepIndex != ReviewStep || CanPublish));
        GoToStepCommand = new RelayCommand<int>(i => CurrentStepIndex = i, i => !IsJobRunning && (i <= CurrentStepIndex || HasPackage));

        OpenEditToolCommand      = new RelayCommand(() => ActiveTool = PackageTool.EditScript, () => HasPackage);
        OpenTestToolCommand      = new RelayCommand(() => ActiveTool = PackageTool.RemoteTest, () => HasPackage);
        CloseToolCommand         = new AsyncRelayCommand(async () => { if (await SaveBeforeLeavingEditorAsync()) ActiveTool = PackageTool.None; });
        OpenPackageFolderCommand = new RelayCommand(OpenPackageFolder, () => HasPackage);
        NewPackageCommand        = new AsyncRelayCommand(StartNewPackageAsync, () => !IsJobRunning);

        ContinueToUploadCommand = new AsyncRelayCommand(async () =>
        {
            if (!await SaveBeforeLeavingEditorAsync()) return;
            ActiveTool = PackageTool.None;
            CurrentStepIndex = UploadStep;
        });

        Steps[GenerateStep].IsCurrent = true;
        RefreshStepLocks();

        _settingsService.Saved += RefreshFromSettings;
        CreatePackage.PsadtLogFolder = PsadtConfig.LogFolder(_settingsService.Settings.NetworkPaths.PSADTTemplateInUse);

        _auth.StateChanged += () =>
        {
            RaiseAll(nameof(IsConnected), nameof(ConnectionLabel), nameof(TenantName), nameof(ConnectionStatusText));
            RaisePrimaryState();
        };

        CreatePackage.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CreatePackageViewModel.IsGenerating))
            {
                PrimaryCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanEditPackageInputs));
                RefreshStepLocks();
            }
            if (e.PropertyName == nameof(CreatePackageViewModel.CurrentPackagePath))
                RaisePackageDependents();
            if (e.PropertyName is nameof(CreatePackageViewModel.AppName) or nameof(CreatePackageViewModel.Manufacturer)
                                or nameof(CreatePackageViewModel.Version))
                RaiseAll(nameof(PackageFolderPreview), nameof(PackageFolderRelative));
            if (e.PropertyName is nameof(CreatePackageViewModel.SourcesPath) or nameof(CreatePackageViewModel.AppName)
                                or nameof(CreatePackageViewModel.Manufacturer) or nameof(CreatePackageViewModel.Version))
                RaisePrimaryState();
        };
        Upgrade.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UpgradePackageViewModel.IsBusy))
            {
                PrimaryCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanEditPackageInputs));
                RefreshStepLocks();
            }
        };
        Upload.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UploadStepViewModel.ConfigurationProblem)) RaisePrimaryState();
        };
        Upload.Publish.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PublishRunViewModel.IsPublishing)
                              or nameof(PublishRunViewModel.IsRunning)
                              or nameof(PublishRunViewModel.IsComplete))
            {
                PrimaryCommand.RaiseCanExecuteChanged();
                NewPackageCommand.RaiseCanExecuteChanged();
                RaiseAll(nameof(ShowPrimaryKeyHint));
                RefreshStepLocks();
            }
        };
    }

    private void RaisePackageDependents()
    {
        OnPropertyChanged(nameof(HasPackage));
        OnPropertyChanged(nameof(CanEditPackageInputs));
        OnPropertyChanged(nameof(PackageName));
        OnPropertyChanged(nameof(PackagePathShort));
        RaiseAll(nameof(PackageFolderPreview), nameof(PackageFolderRelative));
        OnPropertyChanged(nameof(PrimaryLabel));
        OnPropertyChanged(nameof(StepHint));
        RaiseAll(nameof(ShowSetupChecklist), nameof(PackageReady), nameof(PackageState), nameof(PackageStateKind));
        RaisePrimaryState();
        OpenEditToolCommand.RaiseCanExecuteChanged();
        OpenTestToolCommand.RaiseCanExecuteChanged();
        OpenPackageFolderCommand.RaiseCanExecuteChanged();
        NewPackageCommand.RaiseCanExecuteChanged();
        RefreshStepLocks();
    }

    /// <summary>
    /// The publish checks read the script from disk, so leaving the editor offers to save first.
    /// False means the user cancelled and the editor stays open.
    /// </summary>
    private async Task<bool> SaveBeforeLeavingEditorAsync() =>
        ActiveTool != PackageTool.EditScript || await Editor.PromptSaveAllAsync();

    private async Task StartNewPackageAsync()
    {
        if (!await Editor.PromptSaveAllAsync()) return;

        ActiveTool = PackageTool.None;
        CreatePackage.Reset();
        Upgrade.Reset();
        Upload.Supersedence.Reset();
        Upload.ForgetPackage();
        CurrentStepIndex = GenerateStep;
        RaisePackageDependents();
    }

    /// <summary>
    /// Starts a new package from a Catalog download. False when a job is running or the user kept the
    /// script editor open, and nothing changed.
    /// </summary>
    public async Task<bool> UseRecipeAsync(CatalogRecipe recipe, CatalogInstaller installer, string file)
    {
        if (IsJobRunning || !await Editor.PromptSaveAllAsync()) return false;
        await StartNewPackageAsync();   // asks about the editor again, which now has nothing unsaved
        await CreatePackage.ApplyRecipeAsync(recipe, installer, file);
        return true;
    }

    private async Task OnPrimaryAsync()
    {
        if (CurrentStepIndex == GenerateStep)
        {
            // With a package present the button advances instead of regenerating.
            if (HasPackage)
            {
                CurrentStepIndex = UploadStep;
                return;
            }

            if (IsUpgradeMode)
                await RunUpgradeAsync();
            else
                await RunCreateAsync();
            return;
        }

        if (CurrentStepIndex == UploadStep)
        {
            CurrentStepIndex = ReviewStep;
            return;
        }

        if (!await Editor.PromptSaveAllAsync()) return;
        await Upload.UploadAsync();
    }

    private async Task RunCreateAsync()
    {
        // A file still being read would be built as the wrong package type.
        await CreatePackage.InstallerRead;

        // Ask before replacing, rather than reporting the collision after the fact.
        var existing = CreatePackage.FindExistingPackage(_settingsService.Settings);
        var overwrite = false;
        if (existing != null)
        {
            // Say what goes: script edits, anything added to the folder and, for a published
            // package, the link that lets Packman republish it.
            var link = PackageMarker.Read(existing);
            var linked = link == null ? "" :
                $"\n\nIt is linked to the Intune app \"{(string.IsNullOrWhiteSpace(link.DisplayName) ? link.AppId : link.DisplayName)}\". " +
                "Replacing it removes that link, so Republish content will no longer find this folder.";
            if (!_dialogs.Confirm(
                    $"A package for this version already exists:\n\n{existing}\n\n" +
                    $"Replacing it discards its script edits and everything else in that folder.{linked}\n\nReplace it?",
                    "Package already exists", "Replace package", "Keep existing"))
                return;
            overwrite = true;
        }

        var packagePath = await CreatePackage.GenerateAsync(_settingsService.Settings, overwrite);
        if (!string.IsNullOrEmpty(packagePath))
        {
            // A rebuilt package at the same path is a new package: Configure starts over.
            Upload.ForgetPackage();
            RaisePackageDependents();
        }
        else if (!CreatePackage.WasCancelled && !string.IsNullOrEmpty(CreatePackage.StatusText))
            _dialogs.Warn(CreatePackage.StatusText, "Package Generation");
    }

    private async Task RunUpgradeAsync()
    {
        var newPackagePath = await Upgrade.UpgradeAsync(_settingsService.Settings);
        if (string.IsNullOrEmpty(newPackagePath))
        {
            if (!string.IsNullOrEmpty(Upgrade.StatusText))
                _dialogs.Warn(Upgrade.StatusText, "Package Upgrade");
            return;
        }

        // Carry the upgraded metadata across so the tools and publish step work.
        var meta = Upgrade.LoadedMetadata;
        if (meta != null)
        {
            CreatePackage.AppName = meta.AppName;
            CreatePackage.Manufacturer = meta.Manufacturer;
            CreatePackage.UserInstall = meta.InstallContext.Equals("User", StringComparison.OrdinalIgnoreCase);
        }
        CreatePackage.Version = Upgrade.NewVersion;
        CreatePackage.SourcesPath = Upgrade.NewSourcePath;
        // An icon read from a file picked earlier in Create mode is not this package's.
        CreatePackage.ExtractedIconPath = "";
        // The architecture is the package's own, not the Create form's default.
        if (PsadtScript.Find(newPackagePath) is { } upgradedScript &&
            PsadtScript.Load(upgradedScript).AppArch is { Length: > 0 } arch)
            CreatePackage.Architecture = arch;
        CreatePackage.CurrentPackagePath = newPackagePath;
        Upload.ForgetPackage();

        // Supersedence is opt-in: the linked previous version is only offered on Configure.
        Upload.Supersedence.Reset();
        if (_auth.IsSignedIn)
            await Upload.Supersedence.SuggestAsync(await PackageMarker.PredecessorAppIdAsync(Upgrade.ExistingPackagePath,
                id => AppServices.Apps.ApplicationExistsAsync(id)));

        RaisePackageDependents();
    }

    private void OpenPackageFolder()
    {
        var path = CreatePackage.CurrentPackagePath;
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;

        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to open package folder: {ex.Message}");
        }
    }

}
