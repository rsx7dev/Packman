using Packman.Helpers;
using Packman.Models;
using Packman.Services;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;

namespace Packman.ViewModels;

/// <summary>
/// The Application detail screen: metadata, assignments, detection rules and the
/// install-status rollup for one app, plus its source folder on the share.
/// </summary>
public sealed class ApplicationDetailViewModel : ObservableObject
{
    private readonly IntuneService _apps = AppServices.Apps;
    // The list's row for this app: what is changed here shows in the list without a reload.
    private readonly IntuneApplication _row;

    public ApplicationDetailViewModel(IntuneApplication app)
    {
        _row = app;
        _iconPath = app.IconPath;
        CancelUpdateCommand = new RelayCommand(CancelUpdate, () => IsUpdating);
        _groupSearchBox = new IncrementalSearch<EntraGroup>(q => _apps.SearchGroupsAsync(q), () => OnPropertyChanged(nameof(HasGroupResults)));
        _memberSearchBox = new IncrementalSearch<GroupMember>(q => _apps.SearchMembersAsync(q, _memberKind), () => OnPropertyChanged(nameof(HasMemberResults)));
        Devices = new DeviceStatusViewModel((progress, ct) => _apps.GetDeviceInstallStatusAsync(app.Id, progress, ct));
        // Seed from the list row so the header renders now; LoadAsync fills the rest.
        Detail = new ApplicationDetail
        {
            Id = app.Id,
            DisplayName = app.DisplayName,
            Version = app.Version,
            Publisher = app.Publisher,
            Category = app.Category,
            LastModified = app.LastModified,
            LastModifiedDateTime = app.LastModified,
            PublishingState = app.PublishingState,
        };
    }

    private ApplicationDetail _detail = null!;
    public ApplicationDetail Detail
    {
        get => _detail;
        private set
        {
            _detail = value;
            OnPropertyChanged(nameof(Detail));
            OnPropertyChanged(nameof(HasInstall));
            OnPropertyChanged(nameof(HasUninstall));
            OnPropertyChanged(nameof(HeaderMeta));
            OnPropertyChanged(nameof(CategoryText));
            OnPropertyChanged(nameof(OwnerText));
            OnPropertyChanged(nameof(HasCategory));
            OnPropertyChanged(nameof(HasOwner));
            OnPropertyChanged(nameof(ShowDescription));
            OnPropertyChanged(nameof(HasAnyRelationships));
            OnPropertyChanged(nameof(HasNoRelationships));
            OnPropertyChanged(nameof(StatsEmptyText));
            OnPropertyChanged(nameof(HasRelationshipData));
            OnPropertyChanged(nameof(RelationshipStatusText));
        }
    }

    /// <summary>Header subtitle, e.g. "Contoso · 4.2.0 · System"; blank parts are left out. Every app here is Win32, so that is not repeated.</summary>
    public string HeaderMeta => string.Join(" · ",
        new[] { Detail.Publisher, Detail.Version, Detail.InstallContext }.Where(p => !string.IsNullOrWhiteSpace(p)));

    public bool HasCategory => !string.IsNullOrWhiteSpace(Detail.Category);
    public bool HasOwner => !string.IsNullOrWhiteSpace(Detail.Owner);
    public string CategoryText => HasCategory ? Detail.Category : "None";
    public string OwnerText => HasOwner ? Detail.Owner : "Not set";

    /// <summary>A description that only repeats the app's name says nothing, so it is not shown.</summary>
    public bool ShowDescription => !string.IsNullOrWhiteSpace(Detail.Description) &&
        !string.Equals(Detail.Description.Trim(), Detail.DisplayName.Trim(), StringComparison.OrdinalIgnoreCase);

    // ── Connection: every write to Intune needs a session; signed out, the page is read-only ──
    public bool IsSignedIn => AppServices.Auth.IsSignedIn;

    /// <summary>Called by the view when the sign-in state changes.</summary>
    public void RaiseConnectionChanged() =>
        RaiseAll(nameof(IsSignedIn), nameof(CanRepublish), nameof(CanAddAssignment), nameof(CanEditInfo));

    private DateTime? _loadedAt;
    /// <summary>When the detail was last loaded from Intune; shown when the figures may be stale.</summary>
    public string LastSyncedText => _loadedAt is { } t ? $"Last synced {t:g}" : "";

    // ── Tabs: Overview (with the package source) / Deployment ──
    private string _tab = "overview";
    public string Tab
    {
        get => _tab;
        set
        {
            if (!Set(ref _tab, value)) return;
            OnPropertyChanged(nameof(IsOverview));
            OnPropertyChanged(nameof(IsDeployment));
        }
    }
    public bool IsOverview => _tab == "overview";
    public bool IsDeployment => _tab == "deployment";

    public bool HasInstall => !string.IsNullOrWhiteSpace(Detail.InstallCommand);
    public bool HasUninstall => !string.IsNullOrWhiteSpace(Detail.UninstallCommand);

    public ObservableCollection<DetectionRuleDisplay> DetectionDisplays { get; } = new();
    /// <summary>Rows to show, counting a new rule that is still being written.</summary>
    public bool HasDetectionRules => DetectionDisplays.Count > 0;
    public bool HasAssignments => Detail.AssignedGroups.Count > 0;
    public string DetectionRulesHint => Detail.DetectionRules.Count switch
    {
        0 => "No rules",
        1 => "1 rule",
        var n => $"{n} rules · all must match",
    };

    // ── Package source (network share) ──
    private string? _sourcePath;
    public string? SourcePath
    {
        get => _sourcePath;
        private set
        {
            if (!Set(ref _sourcePath, value)) return;
            OnPropertyChanged(nameof(HasSource));
            OnPropertyChanged(nameof(SourcePathDisplay));
            OnPropertyChanged(nameof(SourceHintText));
            OnPropertyChanged(nameof(SourceHintOk));
            OnPropertyChanged(nameof(CanUpdatePackage));
            OnPropertyChanged(nameof(CanRepublish));
            CancelUpdateCommand.RaiseCanExecuteChanged();
        }
    }
    public bool HasSource => !string.IsNullOrEmpty(_sourcePath);
    public string SourcePathDisplay => _sourcePath ?? "No linked package folder on the configured share";
    public string SourceHintText => HasSource
        ? "Package folder linked to this app — ready for updates"
        : "No package folder with a packman.id for this app and tenant — only apps uploaded through Packman can be updated here";
    public bool SourceHintOk => HasSource;

    /// <summary>Path to the PSADT script in the source package, when found.</summary>
    public string? SourceScriptPath { get; private set; }

    public ObservableCollection<SourceCheck> SourceChecks { get; } = new();

    // ── Deployment status (the bar's star columns are bound to these counts) ──
    public bool HasSummary => Detail.Statistics is { TotalDevices: > 0 };
    public string TargetedDevicesText => (Detail.Statistics?.TotalDevices ?? 0).ToString("N0");
    public int SumInstalled => Detail.Statistics?.SuccessfulInstalls ?? 0;
    public int SumPending => Detail.Statistics?.PendingInstalls ?? 0;
    public int SumFailed => Detail.Statistics?.FailedInstalls ?? 0;
    public int SumNotInstalled => Detail.Statistics?.NotInstalled ?? 0;
    public int SumNotApplicable => Detail.Statistics?.NotApplicable ?? 0;

    /// <summary>The per-device list under the rollup; loads on its own so the page does not wait for it.</summary>
    public DeviceStatusViewModel Devices { get; init; }

    /// <summary>Shown instead of the counts when there are none to show.</summary>
    public string StatsEmptyText =>
        IsLoading ? "Loading deployment status…"
        : Detail.Statistics != null ? "No devices have reported for this app yet."
        : "Deployment status has not been loaded.";

    public bool HasRelationshipData => !IsLoading && Detail.Relationships is { Error.Length: 0 };
    /// <summary>Loaded and all three lists empty: one line instead of three "None"s.</summary>
    public bool HasNoRelationships => HasRelationshipData && Detail.Relationships is
        { Dependencies.Count: 0, Supersedes.Count: 0, SupersededBy.Count: 0 };
    public bool HasAnyRelationships => HasRelationshipData && !HasNoRelationships;
    public string RelationshipStatusText => IsLoading ? "Loading relationships…"
        : Detail.Relationships?.Error ?? "Relationships have not been loaded.";

    private bool _isLoading;
    public bool IsLoading { get => _isLoading; private set => Set(ref _isLoading, value,
        [nameof(StatsEmptyText), nameof(HasRelationshipData), nameof(RelationshipStatusText),
         nameof(HasNoRelationships), nameof(HasAnyRelationships)]); }

    private string _statusText = "";
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    // ── App information and icon: shown and edited in the rail ──
    private string _iconPath = "";
    /// <summary>The app's icon from Intune, saved to a temp file; empty shows the letter tile.</summary>
    public string IconPath { get => _iconPath; private set => Set(ref _iconPath, value); }

    /// <summary>An app without an icon, or an icon that cannot be read, keeps the letter tile.</summary>
    private async Task LoadIconAsync()
    {
        try
        {
            IconPath = _row.IconPath = await _apps.DownloadAppIconAsync(Detail.Id) ?? "";
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"The app icon could not be loaded: {ex.Message}");
        }
    }

    private bool _isSavingInfo;
    public bool IsSavingInfo { get => _isSavingInfo; private set => Set(ref _isSavingInfo, value, [nameof(CanEditInfo)]); }
    public bool CanEditInfo => IsSignedIn && !_isSavingInfo && !IsUpdating;

    /// <summary>Uploads a PNG or JPEG as the app's icon in Intune.</summary>
    public async Task ChangeIconAsync(string imagePath)
    {
        if (!await ConsentAsync(IntuneAuthService.PublishScopes, m => StatusText = m)) return;
        IsSavingInfo = true;
        try
        {
            await _apps.UpdateAppIconAsync(Detail.Id, imagePath);
            IconPath = _row.IconPath = imagePath;
            StatusText = "";
            ActivityLog.Shared.Success($"Icon updated in Intune: {Path.GetFileName(imagePath)}");
        }
        catch (Exception ex)
        {
            StatusText = $"Could not change the icon: {ex.Message}";
        }
        finally
        {
            IsSavingInfo = false;
        }
    }

    private bool _isEditingInfo;
    public bool IsEditingInfo { get => _isEditingInfo; private set => Set(ref _isEditingInfo, value); }

    private string _editName = "", _editDescription = "", _editPublisher = "", _editOwner = "", _editDeveloper = "", _editNotes = "";
    public string EditName { get => _editName; set => Set(ref _editName, value); }
    public string EditDescription { get => _editDescription; set => Set(ref _editDescription, value); }
    public string EditPublisher { get => _editPublisher; set => Set(ref _editPublisher, value); }
    public string EditOwner { get => _editOwner; set => Set(ref _editOwner, value); }
    public string EditDeveloper { get => _editDeveloper; set => Set(ref _editDeveloper, value); }
    public string EditNotes { get => _editNotes; set => Set(ref _editNotes, value); }

    private string _infoProblem = "";
    /// <summary>Why the edited information was not saved; shown under the form.</summary>
    public string InfoProblem { get => _infoProblem; private set => Set(ref _infoProblem, value); }

    /// <summary>The tenant's categories as pills in the edit form; the app's own are ticked.</summary>
    public ObservableCollection<AppCategory> EditCategories { get; } = new();
    public bool HasEditCategories => EditCategories.Count > 0;

    private string _categoriesHint = "";
    /// <summary>Why there are no categories to pick from.</summary>
    public string CategoriesHint { get => _categoriesHint; private set => Set(ref _categoriesHint, value); }

    private async Task LoadEditCategoriesAsync()
    {
        EditCategories.Clear();
        OnPropertyChanged(nameof(HasEditCategories));
        if (Detail.CategoryIds is not { } current)
        {
            CategoriesHint = "This app's categories could not be read, so they cannot be changed here.";
            return;
        }
        try
        {
            CategoriesHint = "Loading categories…";
            var all = await _apps.GetAppCategoriesAsync();
            foreach (var c in all)
            {
                c.IsSelected = current.Contains(c.Id, StringComparer.OrdinalIgnoreCase);
                EditCategories.Add(c);
            }
            CategoriesHint = all.Count == 0 ? "This tenant has no app categories. Add them in the Intune admin center." : "";
        }
        catch (Exception ex)
        {
            CategoriesHint = $"Categories could not be loaded: {ex.Message}";
        }
        OnPropertyChanged(nameof(HasEditCategories));
    }

    public void BeginEditInfo()
    {
        EditName = Detail.DisplayName;
        EditDescription = Detail.Description;
        EditPublisher = Detail.Publisher;
        EditOwner = Detail.Owner;
        EditDeveloper = Detail.Developer;
        EditNotes = Detail.Notes;
        InfoProblem = "";
        IsEditingInfo = true;
        ErrorReporter.FireAndForget(LoadEditCategoriesAsync);
    }

    public void CancelEditInfo() => IsEditingInfo = false;

    /// <summary>Saves the edited fields to Intune, then reloads the page from it.</summary>
    public async Task SaveInfoAsync()
    {
        if (string.IsNullOrWhiteSpace(EditName) || string.IsNullOrWhiteSpace(EditDescription) || string.IsNullOrWhiteSpace(EditPublisher))
        {
            InfoProblem = "Intune needs a name, a description and a publisher.";
            return;
        }
        if (!await ConsentAsync(IntuneAuthService.PublishScopes, m => InfoProblem = m)) return;
        IsSavingInfo = true;
        try
        {
            await _apps.UpdateAppInformationAsync(Detail.Id,
                new AppInformationEdit(EditName, EditDescription, EditPublisher, EditOwner, EditDeveloper, EditNotes));
            // No pills means the categories never loaded; the app's own are left as they are.
            if (HasEditCategories && Detail.CategoryIds is { } current)
            {
                var wanted = EditCategories.Where(c => c.IsSelected).ToList();
                await _apps.SetAppCategoriesAsync(Detail.Id, current, wanted.Select(c => c.Id).ToList());
                _row.Category = wanted.Count > 0 ? string.Join(", ", wanted.Select(c => c.Name)) : "Uncategorized";
            }
            InfoProblem = "";
            IsEditingInfo = false;
            ActivityLog.Shared.Success($"App information saved in Intune: {EditName.Trim()}");
        }
        catch (Exception ex)
        {
            InfoProblem = $"Could not save: {ex.Message}";
            return;
        }
        finally
        {
            IsSavingInfo = false;
        }
        await LoadAsync();
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        StatusText = "";
        try
        {
            Detail = await _apps.GetApplicationDetailAsync(Detail.Id);
            _rulesLoaded = true;
            _loadedAt = DateTime.Now;
            OnPropertyChanged(nameof(LastSyncedText));
            RebuildDetection();
            RaiseDerived();
            await Task.WhenAll(LocateSourceAsync(), LoadIconAsync());
        }
        catch (Exception ex)
        {
            StatusText = $"Could not load full details: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task<bool> DeleteAsync()
    {
        if (!await ConsentAsync(IntuneAuthService.PublishScopes, m => StatusText = m)) return false;
        try
        {
            await _apps.DeleteApplicationAsync(Detail.Id);
            return true;
        }
        catch (Exception ex)
        {
            StatusText = $"Could not retire app: {ex.Message}";
            return false;
        }
    }

    /// <summary>Asks for <paramref name="scopes"/> before a change; reports and returns false when declined.</summary>
    private static async Task<bool> ConsentAsync(string[] scopes, Action<string> report)
    {
        if (await AppServices.Auth.EnsureScopesAsync(scopes, IntuneAuthService.MainWindowHandle())) return true;
        report(IntuneAuthService.ConsentDeclinedMessage(scopes));
        return false;
    }

    // ── Package content update (regenerate .intunewin, keep the app's metadata) ──

    /// <summary>The share folder has to be resolved before the package can be rebuilt.</summary>
    public bool CanUpdatePackage => HasSource && !IsUpdating;

    /// <summary>Republish also needs a session: the new content is uploaded to Intune.</summary>
    public bool CanRepublish => CanUpdatePackage && IsSignedIn;

    private CancellationTokenSource? _updateCts;

    private bool _isUpdating;
    public bool IsUpdating
    {
        get => _isUpdating;
        private set
        {
            if (!Set(ref _isUpdating, value)) return;
            OnPropertyChanged(nameof(CanUpdatePackage));
            OnPropertyChanged(nameof(CanRepublish));
            CancelUpdateCommand.RaiseCanExecuteChanged();
        }
    }

    private string _updateStatus = "";
    public string UpdateStatus { get => _updateStatus; private set => Set(ref _updateStatus, value); }

    private int _updatePercent;
    public int UpdatePercent { get => _updatePercent; private set => Set(ref _updatePercent, value); }

    public void CancelUpdate() => _updateCts?.Cancel();

    public RelayCommand CancelUpdateCommand { get; }

    /// <summary>
    /// Rebuilds the .intunewin from the package on the share and publishes it as a new content version of this app.
    /// Only the payload devices download changes; everything else keeps its tenant values.
    /// </summary>
    public async Task<bool> UpdatePackageContentAsync()
    {
        if (IsUpdating) return false;

        var packagePath = SourcePath;
        if (string.IsNullOrEmpty(packagePath))
        {
            StatusText = "No linked package folder on the share — only apps uploaded through Packman can be updated here.";
            return false;
        }

        if (!await ConsentAsync(IntuneAuthService.PublishScopes, m => StatusText = m)) return false;

        var settings = AppServices.Settings.Settings;
        NativeCodeSigner? signer = null;
        if (settings.CodeSigning.Enabled)
            signer = new NativeCodeSigner(settings.CodeSigning.CertificateThumbprint, settings.CodeSigning.TimestampServer);

        StatusText = "";
        UpdateStatus = "Starting…";
        UpdatePercent = 0;
        IsUpdating = true;

        _updateCts?.Dispose();
        _updateCts = new CancellationTokenSource();
        var token = _updateCts.Token;

        try
        {
            var uploadService = new IntuneUploadService(
                AppServices.Auth.CreateSessionTokenProvider(), AppServices.Auth.TenantId ?? "", signer, settings.NetworkPaths.IntuneWinAppUtilInUse)
                { SigningScope = SigningScope.From(settings.CodeSigning) };

            var progress = new DetailProgress(this);
            var appId = Detail.Id;
            var appName = Detail.DisplayName;
            var version = Detail.Version;

            await Task.Run(() => uploadService.UpdatePackageContentAsync(
                appId, appName, packagePath, version, progress, token), token);

            IsUpdating = false;

            // Size and last-modified come from Graph, and the checklist compares against them.
            await LoadAsync();
            if (uploadService.ShareWarning != null)
                StatusText = uploadService.ShareWarning;
            return true;
        }
        catch (OperationCanceledException)
        {
            StatusText = "Package update cancelled. Check the committed content version in Intune before retrying; the final request may already have completed.";
            return false;
        }
        catch (Exception ex)
        {
            StatusText = $"Could not update the package: {ex.Message}";
            return false;
        }
        finally
        {
            IsUpdating = false;
            _updateCts?.Dispose();
            _updateCts = null;
        }
    }

    /// <summary>Marshals upload progress back onto the UI thread.</summary>
    private sealed class DetailProgress : IUploadProgress
    {
        private readonly ApplicationDetailViewModel _vm;
        public DetailProgress(ApplicationDetailViewModel vm) => _vm = vm;

        public void UpdateProgress(int percentage, string message)
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher == null)
            {
                Apply(percentage, message);
                return;
            }
            dispatcher.Invoke(() => Apply(percentage, message));
        }

        private void Apply(int percentage, string message)
        {
            _vm.UpdatePercent = percentage;
            _vm.UpdateStatus = message;
        }
    }

    /// <summary>Opens the app's blade in the Intune admin center. The Applications list uses it too.</summary>
    public static void OpenInIntune(string appId) =>
        Process.Start(new ProcessStartInfo($"https://intune.microsoft.com/#view/Microsoft_Intune_Apps/SettingsMenu/~/0/appId/{appId}") { UseShellExecute = true });

    public void OpenInIntune()
    {
        try { OpenInIntune(Detail.Id); }
        catch (Exception ex) { StatusText = $"Could not open browser: {ex.Message}"; }
    }

    private void RaiseDerived()
    {
        OnPropertyChanged(nameof(HasDetectionRules));
        OnPropertyChanged(nameof(HasAssignments));
        OnPropertyChanged(nameof(DetectionRulesHint));
        OnPropertyChanged(nameof(HasSummary));
        OnPropertyChanged(nameof(TargetedDevicesText));
        OnPropertyChanged(nameof(SumInstalled));
        OnPropertyChanged(nameof(SumPending));
        OnPropertyChanged(nameof(SumFailed));
        OnPropertyChanged(nameof(SumNotInstalled));
        OnPropertyChanged(nameof(SumNotApplicable));
    }

    private void RebuildDetection()
    {
        // Rules still being written are not in Detail yet and must survive the rebuild.
        var unsaved = DetectionDisplays.Where(d => d.IsNew).ToList();
        DetectionDisplays.Clear();
        foreach (var r in Detail.DetectionRules)
            DetectionDisplays.Add(DetectionRuleDisplay.From(r));
        foreach (var display in unsaved)
            DetectionDisplays.Add(display);
    }

    // ── Detection rule editing (the whole array is PATCHed on save) ──

    /// <summary>
    /// Whether the rules on screen are the app's own. Until a load succeeds the list is the
    /// empty seed, and saving it would replace every rule the app has in Intune.
    /// </summary>
    private bool _rulesLoaded;

    private const string RulesNotLoadedMessage =
        "This app's detection rules have not loaded, so they can't be changed yet. Open the app again once Intune is reachable.";

    /// <summary>Starts a new rule. It joins the app's rules only when it is saved. Null before the rules have loaded.</summary>
    public DetectionRuleDisplay? AddDetectionRule(DetectionRuleType type)
    {
        if (!_rulesLoaded)
        {
            StatusText = RulesNotLoadedMessage;
            return null;
        }

        var rule = new DetectionRule { Type = type, DetectionType = "exists" };
        var display = DetectionRuleDisplay.From(rule, isNew: true);
        DetectionDisplays.Add(display);
        display.BeginEdit();
        OnPropertyChanged(nameof(HasDetectionRules));
        return display;
    }

    /// <summary>Cancelling a never-saved rule removes it.</summary>
    public void DiscardNewRule(DetectionRuleDisplay display)
    {
        Detail.DetectionRules.Remove(display.Rule);
        DetectionDisplays.Remove(display);
        OnPropertyChanged(nameof(HasDetectionRules));
        OnPropertyChanged(nameof(DetectionRulesHint));
    }

    /// <summary>
    /// Saves one edited or new rule. A rule Intune did not take goes back to what it was,
    /// with the editor still open on what was typed.
    /// </summary>
    public async Task<bool> SaveDetectionRuleAsync(DetectionRuleDisplay display)
    {
        if (display.EditProblem is { } problem)
        {
            StatusText = problem;
            return false;
        }

        var wasNew = display.IsNew;
        var before = display.Snapshot();
        display.ApplyEdit();
        if (wasNew) Detail.DetectionRules.Add(display.Rule);

        if (await SaveDetectionRulesAsync()) return true;

        if (wasNew) Detail.DetectionRules.Remove(display.Rule);
        display.ReopenEdit(before, wasNew);
        OnPropertyChanged(nameof(HasDetectionRules));
        OnPropertyChanged(nameof(DetectionRulesHint));
        return false;
    }

    public async Task<bool> SaveDetectionRulesAsync()
    {
        if (!_rulesLoaded)
        {
            StatusText = RulesNotLoadedMessage;
            return false;
        }
        if (!await ConsentAsync(IntuneAuthService.PublishScopes, m => StatusText = m)) return false;
        try
        {
            await _apps.UpdateDetectionRulesAsync(Detail.Id, Detail.DetectionRules);
            StatusText = "";
            RebuildDetection();
            OnPropertyChanged(nameof(HasDetectionRules));
            OnPropertyChanged(nameof(DetectionRulesHint));
            return true;
        }
        catch (Exception ex)
        {
            StatusText = $"Could not save detection rules: {ex.Message}";
            return false;
        }
    }

    public async Task DeleteDetectionRuleAsync(DetectionRuleDisplay display)
    {
        Detail.DetectionRules.Remove(display.Rule);
        if (!await SaveDetectionRulesAsync())
        {
            // PATCH failed; put the rule back so the UI matches Intune.
            Detail.DetectionRules.Add(display.Rule);
            RebuildDetection();
            OnPropertyChanged(nameof(HasDetectionRules));
            OnPropertyChanged(nameof(DetectionRulesHint));
        }
    }

    // ── Assignment editing ──

    public string[] IntentChoices { get; } = { "Required", "Available", "Uninstall" };

    private string _selectedIntent = "Required";
    public string SelectedIntent { get => _selectedIntent; set => Set(ref _selectedIntent, value); }

    private readonly IncrementalSearch<EntraGroup> _groupSearchBox;
    private readonly IncrementalSearch<GroupMember> _memberSearchBox;

    private string _groupSearch = "";
    public string GroupSearch
    {
        get => _groupSearch;
        set
        {
            if (!Set(ref _groupSearch, value)) return;
            _selectedGroup = null;
            OnPropertyChanged(nameof(CanAddAssignment));
            if (!AppServices.Auth.HasScopes(IntuneAuthService.DirectoryScopes))
            {
                StatusText = IntuneAuthService.DirectoryAccessHint;
                return;
            }
            ErrorReporter.FireAndForget(() => _groupSearchBox.RunAsync(value));
        }
    }

    public ObservableCollection<EntraGroup> GroupResults => _groupSearchBox.Results;
    public bool HasGroupResults => _groupSearchBox.HasResults;

    private EntraGroup? _selectedGroup;
    public bool CanAddAssignment => _selectedGroup != null && IsSignedIn;

    public void SelectGroupResult(EntraGroup group)
    {
        _selectedGroup = group;
        _groupSearch = group.DisplayName;     // field write: don't retrigger the search
        OnPropertyChanged(nameof(GroupSearch));
        OnPropertyChanged(nameof(CanAddAssignment));
        _groupSearchBox.Clear();
    }

    public async Task AddAssignmentAsync()
    {
        if (_selectedGroup == null) return;
        if (!await ConsentAsync(IntuneAuthService.PublishScopes, m => StatusText = m)) return;
        try
        {
            await _apps.AddAssignmentAsync(Detail.Id, _selectedGroup.Id, SelectedIntent.ToLowerInvariant());
            _selectedGroup = null;
            _groupSearch = "";
            OnPropertyChanged(nameof(GroupSearch));
            OnPropertyChanged(nameof(CanAddAssignment));
            await RefreshAssignmentsAsync();
            StatusText = "";
        }
        catch (Exception ex)
        {
            StatusText = $"Could not add assignment: {ex.Message}";
        }
    }

    public async Task RemoveAssignmentAsync(AssignedGroup group)
    {
        if (string.IsNullOrEmpty(group.AssignmentId))
        {
            StatusText = "This assignment has no id — refresh and try again.";
            return;
        }
        if (!await ConsentAsync(IntuneAuthService.PublishScopes, m => StatusText = m)) return;
        try
        {
            await _apps.RemoveAssignmentAsync(Detail.Id, group.AssignmentId);
            await RefreshAssignmentsAsync();
            StatusText = "";
        }
        catch (Exception ex)
        {
            StatusText = $"Could not remove assignment: {ex.Message}";
        }
    }

    private async Task RefreshAssignmentsAsync()
    {
        Detail.AssignedGroups = await _apps.GetAssignedGroupsAsync(Detail.Id);
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(HasAssignments));
    }

    // ── Group members slide-over ──

    private AssignedGroup? _flyoutGroup;
    public AssignedGroup? FlyoutGroup { get => _flyoutGroup; private set { _flyoutGroup = value; OnPropertyChanged(nameof(FlyoutGroup)); } }

    private bool _isFlyoutOpen;
    public bool IsFlyoutOpen { get => _isFlyoutOpen; private set => Set(ref _isFlyoutOpen, value); }

    /// <summary>The members of the kind being shown, then nested groups.</summary>
    public ObservableCollection<GroupMember> Members { get; } = new();
    private List<GroupMember> _allMembers = [];

    /// <summary>Whether the panel searches for and lists users or devices.</summary>
    private MemberKind _memberKind = MemberKind.Users;
    public MemberKind MemberKindShown
    {
        get => _memberKind;
        set
        {
            if (_memberKind == value) return;
            _memberKind = value;
            RaiseAll(nameof(MemberKindShown), nameof(ShowsUsers), nameof(ShowsDevices), nameof(MemberSearchHint), nameof(NoMembersOfKindText));
            ShowMembersOfKind();
            // The typed text stays; it is searched again as the other kind.
            ErrorReporter.FireAndForget(() => _memberSearchBox.RunAsync(_memberSearch));
        }
    }

    // A radio button only ever sets its own property to true.
    public bool ShowsUsers { get => _memberKind == MemberKind.Users; set { if (value) MemberKindShown = MemberKind.Users; } }
    public bool ShowsDevices { get => _memberKind == MemberKind.Devices; set { if (value) MemberKindShown = MemberKind.Devices; } }

    public string MemberSearchHint => _memberKind == MemberKind.Users
        ? "Name, email or sign-in name"
        : "Device name";

    /// <summary>A group holding users and devices: Intune then installs per person and per device at once.</summary>
    public bool HasMixedMembers => GroupMember.IsMixed(_allMembers);

    public bool HasNoMembersOfKind => FlyoutHasGroup && _membersLoaded && Members.Count == 0;
    public string NoMembersOfKindText => _memberKind == MemberKind.Users ? "No users in this group." : "No devices in this group.";
    private bool _membersLoaded;

    private void ShowMembersOfKind()
    {
        Members.Clear();
        foreach (var member in GroupMember.Visible(_allMembers, _memberKind)) Members.Add(member);
        RaiseAll(nameof(HasMixedMembers), nameof(HasNoMembersOfKind));
    }

    private string _membersStatus = "";
    public string MembersStatus { get => _membersStatus; private set => Set(ref _membersStatus, value); }

    /// <summary>True for real groups; All Devices/Users have no member list.</summary>
    public bool FlyoutHasGroup => !string.IsNullOrEmpty(_flyoutGroup?.GroupId);

    /// <summary>Opens the panel on <paramref name="group"/>, showing the kind of member it mostly holds.</summary>
    public Task OpenMembersAsync(AssignedGroup group) => LoadMembersAsync(group, pickKind: true);

    /// <param name="pickKind">False after a change in the open panel: the packager's own choice of users or devices stays.</param>
    private async Task LoadMembersAsync(AssignedGroup group, bool pickKind)
    {
        FlyoutGroup = group;
        OnPropertyChanged(nameof(FlyoutHasGroup));
        _allMembers = [];
        _membersLoaded = false;
        ShowMembersOfKind();
        _memberSearchBox.Clear();
        _memberSearch = "";
        OnPropertyChanged(nameof(MemberSearch));
        IsFlyoutOpen = true;

        if (!FlyoutHasGroup)
        {
            MembersStatus = "Built-in assignment target — membership is implicit.";
            return;
        }

        // Member lookup, search and changes need the directory scopes, granted on Advanced.
        if (!AppServices.Auth.HasScopes(IntuneAuthService.DirectoryScopes))
        {
            MembersStatus = IntuneAuthService.DirectoryAccessHint;
            return;
        }

        MembersStatus = "Loading members…";
        try
        {
            var members = await _apps.GetGroupMembersAsync(group.GroupId);
            if (!ReferenceEquals(_flyoutGroup, group)) return;   // flyout switched meanwhile
            _allMembers = members;
            _membersLoaded = true;
            if (pickKind && _memberKind != GroupMember.DefaultKind(members))
            {
                _memberKind = GroupMember.DefaultKind(members);
                RaiseAll(nameof(MemberKindShown), nameof(ShowsUsers), nameof(ShowsDevices), nameof(MemberSearchHint), nameof(NoMembersOfKindText));
            }
            ShowMembersOfKind();
            MembersStatus = GroupMember.Summary(members);
        }
        catch (Exception ex)
        {
            MembersStatus = $"Could not load members: {ex.Message}";
        }
    }

    public void CloseFlyout() => IsFlyoutOpen = false;

    private string _memberSearch = "";
    public string MemberSearch
    {
        get => _memberSearch;
        set
        {
            if (!Set(ref _memberSearch, value)) return;
            ErrorReporter.FireAndForget(() => _memberSearchBox.RunAsync(value));
        }
    }

    public ObservableCollection<GroupMember> MemberSearchResults => _memberSearchBox.Results;
    public bool HasMemberResults => _memberSearchBox.HasResults;

    public async Task AddMemberAsync(GroupMember member)
    {
        var group = _flyoutGroup;
        if (group == null || string.IsNullOrEmpty(group.GroupId)) return;
        try
        {
            var added = await _apps.AddGroupMemberAsync(group.GroupId, member.Id);
            _memberSearch = "";
            OnPropertyChanged(nameof(MemberSearch));
            _memberSearchBox.Clear();
            await LoadMembersAsync(group, pickKind: false);
            if (!added && ReferenceEquals(_flyoutGroup, group))
                MembersStatus = $"{member.DisplayName} is already a member. {MembersStatus}";
        }
        catch (Exception ex)
        {
            MembersStatus = ex is GraphException { IsForbidden: true }
                ? "No permission to change membership — the signed-in account needs GroupMember.ReadWrite.All."
                : $"Could not add member: {ex.Message}";
        }
    }

    public async Task RemoveMemberAsync(GroupMember member)
    {
        var group = _flyoutGroup;
        if (group == null || string.IsNullOrEmpty(group.GroupId)) return;
        try
        {
            await _apps.RemoveGroupMemberAsync(group.GroupId, member.Id);
            await LoadMembersAsync(group, pickKind: false);
        }
        catch (Exception ex)
        {
            MembersStatus = ex is GraphException { IsForbidden: true }
                ? "No permission to change membership — the signed-in account needs GroupMember.ReadWrite.All."
                : $"Could not remove member: {ex.Message}";
        }
    }

    /// <summary>
    /// Finds the version folder on the share that packman.id links to this app, and runs the integrity checks.
    /// Runs off the UI thread; a failure leaves "not found".
    /// </summary>
    private async Task LocateSourceAsync()
    {
        var root = AppServices.Settings.Settings.NetworkPaths.IntuneApplications;
        var tenantId = AppServices.Auth.TenantId;
        var d = Detail;

        var (path, script, checks, claims) = await Task.Run(() =>
        {
            var linked = PackageSourceLocator.FindAllLinked(root, d.Id, tenantId);
            var p = linked.Count == 1 ? linked[0] : null;
            return p == null
                ? ((string?)null, (string?)null, new List<SourceCheck>(), linked)
                : (p, PsadtLayout.FindScript(p), BuildChecks(p, d.Size, d.SizeFormatted), linked);
        });

        // Two folders claiming one app: republishing either could ship the wrong content.
        if (claims.Count > 1)
            StatusText = "More than one package folder is linked to this app, so none is used for Republish content or Edit script:\n" +
                string.Join("\n", claims) + "\nDelete Intune\\packman.id from the folders that are not this app's package.";

        SourceScriptPath = script;
        SourceChecks.Clear();
        foreach (var c in checks) SourceChecks.Add(c);
        SourcePath = path;
    }

    private static List<SourceCheck> BuildChecks(string packagePath, long intuneSize, string intuneSizeText)
    {
        var checks = new List<SourceCheck>();

        var script = PsadtLayout.FindScript(packagePath);
        checks.Add(script != null
            ? new SourceCheck(Path.GetFileName(script), "deployment script present", ok: true)
            : new SourceCheck("Invoke-AppDeployToolkit.ps1", "deployment script not found", ok: false));

        var intuneDir = PsadtLayout.IntuneFolder(packagePath);
        var intunewin = Directory.Exists(intuneDir) ? Directory.GetFiles(intuneDir, "*.intunewin").FirstOrDefault() : null;
        if (intunewin == null)
        {
            checks.Add(new SourceCheck("*.intunewin", "package file not found", ok: false));
        }
        else
        {
            var size = new FileInfo(intunewin).Length;
            // Graph reports the committed upload, so allow for encryption overhead.
            var matches = intuneSize <= 0 || Math.Abs(size - intuneSize) <= intuneSize * 0.1;
            checks.Add(new SourceCheck(Path.GetFileName(intunewin), matches
                ? $"{ByteSize.Format(size)} — matches the Intune upload"
                : $"{ByteSize.Format(size)} on share vs {intuneSizeText} in Intune — re-upload?", ok: matches));
        }

        // Packages made with the Icon folder off have none, which is not a defect.
        var iconDir = PsadtLayout.IconFolder(packagePath);
        if (Directory.Exists(iconDir))
        {
            var hasIcon = Directory.EnumerateFiles(iconDir).Any();
            checks.Add(new SourceCheck(hasIcon ? @"Icon\" + Path.GetFileName(Directory.EnumerateFiles(iconDir).First()) : @"Icon\",
                hasIcon ? "icon present" : "no icon file", ok: hasIcon));
        }

        return checks;
    }


}

/// <summary>One row of the package source's integrity checklist.</summary>
public sealed class SourceCheck
{
    public SourceCheck(string file, string note, bool ok)
    {
        File = file;
        Note = note;
        IsOk = ok;
    }
    public string File { get; }
    public string Note { get; }
    public bool IsOk { get; }
}

/// <summary>One choice in a detection editor dropdown: display label + Graph value.</summary>
public sealed record Option(string Label, string Value);

/// <summary>
/// A detection rule as a "type tag + summary" row with inline edit state. ApplyEdit
/// writes back to the rule; the view model PATCHes the whole array afterwards.
/// </summary>
public sealed class DetectionRuleDisplay : ObservableObject
{
    private static readonly Option[] Operators =
    {
        new("=", "equal"), new("≠", "notEqual"), new(">", "greaterThan"),
        new("≥", "greaterThanOrEqual"), new("<", "lessThan"), new("≤", "lessThanOrEqual"),
    };
    private static readonly Option[] FileTypes =
    {
        new("Exists", "exists"), new("Does not exist", "doesNotExist"), new("Version", "version"),
        new("Size (MB)", "sizeInMB"), new("Modified date", "modifiedDate"), new("Created date", "createdDate"),
    };
    private static readonly Option[] RegistryTypes =
    {
        new("Exists", "exists"), new("Does not exist", "doesNotExist"), new("String", "string"),
        new("Integer", "integer"), new("Version", "version"),
    };

    public DetectionRule Rule { get; private init; } = null!;
    public string TypeTag { get; private init; } = "";
    public bool IsNew { get; private set; }

    public string Summary => Compose(Rule);

    public bool IsMsi => Rule.Type == DetectionRuleType.MSI;
    public bool IsFile => Rule.Type == DetectionRuleType.File;
    public bool IsRegistry => Rule.Type == DetectionRuleType.Registry;
    public bool IsScript => Rule.Type == DetectionRuleType.Script;
    public bool IsFileOrRegistry => IsFile || IsRegistry;
    /// <summary>Script rules carry base64 PowerShell, edited as a file rather than fields.</summary>
    public bool CanEdit => !IsScript;

    public IReadOnlyList<Option> OperatorChoices => Operators;
    public IReadOnlyList<Option> DetectionTypeChoices => IsRegistry ? RegistryTypes : FileTypes;

    private bool _isEditing;
    public bool IsEditing { get => _isEditing; private set => Set(ref _isEditing, value); }

    private string _editPath = "";
    public string EditPath { get => _editPath; set => Set(ref _editPath, value); }

    private string _editName = "";
    public string EditName { get => _editName; set => Set(ref _editName, value); }

    private bool _editCheckVersion;
    public bool EditCheckVersion
    {
        get => _editCheckVersion;
        set { if (Set(ref _editCheckVersion, value)) OnPropertyChanged(nameof(EditNeedsValue)); }
    }

    private string _editDetectionType = "exists";
    public string EditDetectionType
    {
        get => _editDetectionType;
        set { if (Set(ref _editDetectionType, value)) OnPropertyChanged(nameof(EditNeedsValue)); }
    }

    /// <summary>Whether the operator + value inputs apply to the current edit state.</summary>
    public bool EditNeedsValue => IsMsi
        ? EditCheckVersion
        : _editDetectionType is "version" or "string" or "integer" or "sizeInMB" or "modifiedDate" or "createdDate";

    private string _editOperator = "equal";
    public string EditOperator { get => _editOperator; set => Set(ref _editOperator, value); }

    private string _editValue = "";
    public string EditValue { get => _editValue; set => Set(ref _editValue, value); }

    public void BeginEdit()
    {
        EditPath = Rule.Path;
        EditName = IsMsi ? "" : Rule.FileOrFolderName;
        EditCheckVersion = Rule.CheckVersion;
        EditDetectionType = string.IsNullOrEmpty(Rule.DetectionType) ? "exists" : Rule.DetectionType;
        EditOperator = string.IsNullOrEmpty(Rule.Operator) || Rule.Operator == "notConfigured" ? "equal" : Rule.Operator;
        EditValue = IsMsi ? Rule.FileOrFolderName : Rule.DetectionValue;
        IsEditing = true;
    }

    public void CancelEdit() => IsEditing = false;

    /// <summary>Why the fields being edited can't make a rule Intune can evaluate, or null when they can.</summary>
    public string? EditProblem
    {
        get
        {
            if (string.IsNullOrWhiteSpace(EditPath))
                return IsMsi ? "The rule needs an MSI product code." : IsRegistry ? "The rule needs a registry key path." : "The rule needs a folder path.";
            if (IsFile && string.IsNullOrWhiteSpace(EditName))
                return "The rule needs a file or folder name.";
            if (EditNeedsValue && string.IsNullOrWhiteSpace(EditValue))
                return "The rule needs a value to compare against.";
            if (IsMsi && DetectionInput.NormalizeProductCode(EditPath) == null)
                return DetectionInput.ProductCodeProblem;
            // An MSI rule compares the product version when its check is on; a file rule when its type is "version".
            if (EditNeedsValue && (IsMsi || EditDetectionType == "version") && !DetectionInput.IsVersion(EditValue))
                return DetectionInput.VersionProblem;
            return null;
        }
    }

    /// <summary>The rule's saved fields, to put back when a save is refused.</summary>
    public DetectionRule Snapshot() => new()
    {
        Type = Rule.Type,
        Path = Rule.Path,
        FileOrFolderName = Rule.FileOrFolderName,
        CheckVersion = Rule.CheckVersion,
        Operator = Rule.Operator,
        DetectionType = Rule.DetectionType,
        DetectionValue = Rule.DetectionValue,
    };

    /// <summary>Undoes <see cref="ApplyEdit"/> after a failed save; the edit fields keep what was typed.</summary>
    public void ReopenEdit(DetectionRule before, bool wasNew)
    {
        Rule.Path = before.Path;
        Rule.FileOrFolderName = before.FileOrFolderName;
        Rule.CheckVersion = before.CheckVersion;
        Rule.Operator = before.Operator;
        Rule.DetectionType = before.DetectionType;
        Rule.DetectionValue = before.DetectionValue;
        IsNew = wasNew;
        IsEditing = true;
        OnPropertyChanged(nameof(Summary));
    }

    public void ApplyEdit()
    {
        // The product code in the form the upload pickers send, so create and edit agree.
        Rule.Path = IsMsi ? DetectionInput.NormalizeProductCode(EditPath) ?? EditPath.Trim() : EditPath.Trim();
        if (IsMsi)
        {
            Rule.CheckVersion = EditCheckVersion;
            Rule.FileOrFolderName = EditCheckVersion ? EditValue.Trim() : "";
            Rule.Operator = EditCheckVersion ? EditOperator : "";
        }
        else if (IsFile || IsRegistry)
        {
            Rule.FileOrFolderName = EditName.Trim();
            Rule.DetectionType = EditDetectionType;
            Rule.CheckVersion = IsFile && EditDetectionType == "version";
            Rule.Operator = EditNeedsValue ? EditOperator : "";
            Rule.DetectionValue = EditNeedsValue ? EditValue.Trim() : "";
        }
        IsEditing = false;
        IsNew = false;
        OnPropertyChanged(nameof(Summary));
    }

    public static DetectionRuleDisplay From(DetectionRule r, bool isNew = false) => new()
    {
        Rule = r,
        IsNew = isNew,
        TypeTag = r.Type switch
        {
            DetectionRuleType.MSI => "MSI",
            DetectionRuleType.File => "FILE",
            DetectionRuleType.Registry => "REG",
            DetectionRuleType.Script => "PS1",
            _ => r.Type.ToString().ToUpperInvariant(),
        },
    };

    private static string Compose(DetectionRule r) => r.Type switch
    {
        DetectionRuleType.MSI => r.CheckVersion
            ? $"{Dash(r.Path)} · version {OperatorSymbol(r.Operator)} {r.FileOrFolderName}"
            : $"{Dash(r.Path)} · product code present",
        DetectionRuleType.File => $@"{Dash(r.Path)}\{r.FileOrFolderName} · {DetectionSummary(r)}",
        DetectionRuleType.Registry => $"{Dash(r.Path)} · {Dash(r.FileOrFolderName)} · {DetectionSummary(r)}",
        DetectionRuleType.Script => "PowerShell detection script",
        _ => "",
    };

    private static string DetectionSummary(DetectionRule r) => r.DetectionType switch
    {
        "exists" => "exists",
        "doesNotExist" => "does not exist",
        "version" => $"version {OperatorSymbol(r.Operator)} {r.DetectionValue}",
        "string" => $"string {OperatorSymbol(r.Operator)} \"{r.DetectionValue}\"",
        "integer" => $"integer {OperatorSymbol(r.Operator)} {r.DetectionValue}",
        "sizeInMB" => $"size {OperatorSymbol(r.Operator)} {r.DetectionValue} MB",
        "modifiedDate" => $"modified {OperatorSymbol(r.Operator)} {r.DetectionValue}",
        "createdDate" => $"created {OperatorSymbol(r.Operator)} {r.DetectionValue}",
        _ => string.IsNullOrEmpty(r.DetectionType) ? "exists" : r.DetectionType,
    };

    private static string OperatorSymbol(string op) => op switch
    {
        "greaterThanOrEqual" => ">=",
        "greaterThan" => ">",
        "equal" => "=",
        "notEqual" => "!=",
        "lessThan" => "<",
        "lessThanOrEqual" => "<=",
        _ => string.IsNullOrEmpty(op) ? "=" : op,
    };

    private static string Dash(string s) => string.IsNullOrWhiteSpace(s) ? "—" : s;
}
