using Packman.Helpers;
using Packman.Models;
using Packman.Services;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;

namespace Packman.ViewModels;

/// <summary>
/// The Applications library screen: loads the Win32 app list, then filters and pages it
/// client-side at 50 a page so a large tenant isn't one endless scroll.
/// </summary>
public sealed class ApplicationsViewModel : ObservableObject
{
    private const string AllCategories = "Category: All";
    private const string AllManufacturers = "Publisher: All";
    private const int PageSize = 50;

    private static readonly (string Label, int Days)[] UpdatedWindowChoices =
    {
        ("Updated: Any time", 0),
        ("Updated: Last 7 days", 7),
        ("Updated: Last 30 days", 30),
        ("Updated: Last 90 days", 90),
    };

    private readonly IntuneService _apps = AppServices.Apps;
    private readonly IntuneAuthService _auth = AppServices.Auth;

    private readonly List<IntuneApplication> _all = new();

    /// <summary>The current page of filtered apps; bound by the list.</summary>
    public ObservableCollection<IntuneApplication> Page { get; } = new();
    public ObservableCollection<string> Categories { get; } = new() { AllCategories };
    public ObservableCollection<string> Manufacturers { get; } = new() { AllManufacturers };
    public ObservableCollection<string> UpdatedWindows { get; } =
        new(UpdatedWindowChoices.Select(w => w.Label));

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand NextPageCommand { get; }
    public RelayCommand PrevPageCommand { get; }
    public RelayCommand<IntuneApplication> OpenCommand { get; }
    public RelayCommand ConnectCommand { get; }
    public RelayCommand SortByNameCommand { get; }
    public RelayCommand SortByUpdatedCommand { get; }
    public RelayCommand ViewInIntuneCommand { get; }
    public RelayCommand RepublishCommand { get; }
    public RelayCommand ShowDuplicatesCommand { get; }

    /// <summary>Raised by the rail's Republish; the host opens the detail page and starts the republish there.</summary>
    public event Action<IntuneApplication>? RepublishRequested;

    /// <summary>Raised on row activation; the host swaps in the detail screen.</summary>
    public event Action<IntuneApplication>? OpenRequested;

    /// <summary>Raised on "connect"; the host switches to Settings.</summary>
    public event Action? ConnectRequested;

    private bool _loadedOnce;
    private int _currentPage = 1;
    private int _totalCount;

    public ApplicationsViewModel()
    {
        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(force: true), () => !IsLoading);
        NextPageCommand = new RelayCommand(() => GoToPage(_currentPage + 1), () => CanNext);
        PrevPageCommand = new RelayCommand(() => GoToPage(_currentPage - 1), () => CanPrev);
        OpenCommand = new RelayCommand<IntuneApplication>(app => { if (app != null) OpenRequested?.Invoke(app); });
        ConnectCommand = new RelayCommand(() => ConnectRequested?.Invoke());
        SortByNameCommand = new RelayCommand(() => ToggleSort("name"));
        SortByUpdatedCommand = new RelayCommand(() => ToggleSort("updated"));
        ViewInIntuneCommand = new RelayCommand(() =>
        {
            if (SelectedApp == null) return;
            try { ApplicationDetailViewModel.OpenInIntune(SelectedApp.Id); }
            catch (Exception ex) { ErrorReporter.Report(ex); }
        });
        RepublishCommand = new RelayCommand(() => { if (SelectedApp != null) RepublishRequested?.Invoke(SelectedApp); }, () => CanRepublishSelected);
        // Narrows the list to the selected app's name, so its duplicates sit side by side.
        ShowDuplicatesCommand = new RelayCommand(() => { if (SelectedApp != null) Search = SelectedApp.DisplayName; });

        // Sign-out or a different tenant: the cached list belongs to the old session.
        _auth.StateChanged += () =>
        {
            _loadedOnce = false;
            _all.Clear();
            _glanceCache.Clear();
            _currentPage = 1;
            ApplyFilters();
            StatusText = _auth.IsSignedIn ? "" : "Sign in on the Settings page to load applications from Intune.";
            OnPropertyChanged(nameof(ShowEmpty));
            OnPropertyChanged(nameof(ShowConnectPrompt));
            OnPropertyChanged(nameof(ShowPager));
            // Once the page has been opened, a sign-in that finishes later (the silent one at
            // startup, or one in Settings) loads the list instead of leaving it empty.
            if (_auth.IsSignedIn && _requested)
                ErrorReporter.FireAndForget(() => LoadAsync());
        };
    }

    private string _search = "";
    public string Search
    {
        get => _search;
        set { if (Set(ref _search, value)) { _currentPage = 1; ApplyFilters(); } }
    }

    private string _selectedCategory = AllCategories;
    public string SelectedCategory
    {
        get => _selectedCategory;
        set { if (Set(ref _selectedCategory, value)) { _currentPage = 1; ApplyFilters(); } }
    }

    private string _selectedManufacturer = AllManufacturers;
    public string SelectedManufacturer
    {
        get => _selectedManufacturer;
        set { if (Set(ref _selectedManufacturer, value)) { _currentPage = 1; ApplyFilters(); } }
    }

    private string _selectedUpdatedWindow = UpdatedWindowChoices[0].Label;
    public string SelectedUpdatedWindow
    {
        get => _selectedUpdatedWindow;
        set { if (Set(ref _selectedUpdatedWindow, value)) { _currentPage = 1; ApplyFilters(); } }
    }

    // ── Sorting (column headers): default is Updated, newest first ──
    private string _sortColumn = "updated";
    private bool _sortDesc = true;

    public string NameHeader => _sortColumn == "name" ? (_sortDesc ? "Application ↓" : "Application ↑") : "Application";
    public string UpdatedHeader => _sortColumn == "updated" ? (_sortDesc ? "Updated ↓" : "Updated ↑") : "Updated";

    // ── Selection: one click selects (rail shows it), double click or Enter opens ──
    private IntuneApplication? _selectedApp;
    public IntuneApplication? SelectedApp
    {
        get => _selectedApp;
        set
        {
            if (!Set(ref _selectedApp, value,
                    [nameof(SelectedState), nameof(SelectedCategoryText), nameof(HasSelectedCategory), nameof(SelectedIdShort),
                     nameof(DuplicateCount), nameof(HasDuplicates), nameof(DuplicateText)]))
                return;
            ShowGlance(value);
        }
    }

    /// <summary>The publishing state as a badge (bound through StatusBadgeTemplate).</summary>
    public StateBadge? SelectedState => SelectedApp switch
    {
        null => null,
        { PublishingState: "" } => new StateBadge("Unknown", "mut"),
        { ShowStateWarning: true } a => new StateBadge(a.StateWarningText, "warn"),
        _ => new StateBadge("Published", "ok"),
    };

    public bool HasSelectedCategory => !string.IsNullOrWhiteSpace(SelectedApp?.Category);
    public string SelectedCategoryText => HasSelectedCategory ? SelectedApp!.Category : "Uncategorized";

    public string SelectedIdShort => SelectedApp?.Id is { Length: > 13 } id ? $"{id[..8]}…{id[^4..]}" : SelectedApp?.Id ?? "";

    // ── Duplicates: another app in the tenant with the same name and version ──

    /// <summary>How many other apps share the selected app's name and version.</summary>
    public int DuplicateCount => SelectedApp is { } sel
        ? _all.Count(a => a.Id != sel.Id && IsSameRelease(a, sel))
        : 0;
    public bool HasDuplicates => DuplicateCount > 0;
    public string DuplicateText => DuplicateCount == 1
        ? "Same name and version as 1 other app"
        : $"Same name and version as {DuplicateCount} other apps";

    private static bool IsSameRelease(IntuneApplication a, IntuneApplication b) =>
        string.Equals(a.DisplayName.Trim(), b.DisplayName.Trim(), StringComparison.OrdinalIgnoreCase) &&
        string.Equals(a.Version.Trim(), b.Version.Trim(), StringComparison.OrdinalIgnoreCase);

    // ── At a glance: install status, assignments and the linked share folder of the selected app ──
    // Loaded after a short pause, so arrowing through the list does not fire a request per row.

    private readonly Dictionary<string, AppGlance> _glanceCache = new();
    private CancellationTokenSource? _glanceCts;

    private AppGlance? _glance;
    /// <summary>What was loaded for the selected app; null while loading or with nothing selected.</summary>
    public AppGlance? Glance
    {
        get => _glance;
        private set
        {
            if (!Set(ref _glance, value)) return;
            RaiseAll(nameof(HasGlanceSummary), nameof(GlanceEmptyText), nameof(HasSelectedSource),
                nameof(CanRepublishSelected), nameof(SelectedSourceTip), nameof(RepublishTip));
            RepublishCommand.RaiseCanExecuteChanged();
        }
    }

    private bool _isGlanceLoading;
    public bool IsGlanceLoading
    {
        get => _isGlanceLoading;
        private set { if (Set(ref _isGlanceLoading, value)) OnPropertyChanged(nameof(GlanceEmptyText)); }
    }

    public bool HasGlanceSummary => Glance?.Statistics.HasDevices == true;
    public string GlanceEmptyText =>
        IsGlanceLoading ? "Loading install status…"
        : !_auth.IsSignedIn ? "Sign in to see install status."
        : Glance == null ? ""
        : Glance.HasError ? Glance.Error
        : "No devices have reported for this app yet.";

    public bool HasSelectedSource => !string.IsNullOrEmpty(Glance?.SourcePath);
    public bool CanRepublishSelected => HasSelectedSource && _auth.IsSignedIn;
    public string SelectedSourceTip => HasSelectedSource
        ? Glance!.SourcePath!
        : "No package folder with a packman.id for this app was found on the share";
    public string RepublishTip => HasSelectedSource
        ? "Rebuild and upload new content for this same Intune app"
        : "Only apps whose package folder Packman linked through packman.id can be republished";

    private void ShowGlance(IntuneApplication? app)
    {
        _glanceCts?.Cancel();
        _glanceCts = null;
        if (app == null || !_auth.IsSignedIn)
        {
            IsGlanceLoading = false;
            Glance = null;
            return;
        }
        if (_glanceCache.TryGetValue(app.Id, out var cached))
        {
            IsGlanceLoading = false;
            Glance = cached;
            return;
        }
        Glance = null;
        IsGlanceLoading = true;
        var cts = _glanceCts = new CancellationTokenSource();
        ErrorReporter.FireAndForget(() => LoadGlanceAsync(app, cts.Token));
    }

    private async Task LoadGlanceAsync(IntuneApplication app, CancellationToken ct)
    {
        try
        {
            await Task.Delay(200, ct);
            var root = AppServices.Settings.Settings.NetworkPaths.IntuneApplications;
            var tenantId = _auth.TenantId;
            var groups = _apps.GetAssignedGroupsAsync(app.Id, ct);
            var stats = _apps.GetInstallationStatisticsAsync(app.Id, ct);
            // Two folders claiming one app are ambiguous; the detail page explains that case.
            var source = Task.Run(() =>
            {
                var linked = PackageSourceLocator.FindAllLinked(root, app.Id, tenantId);
                return linked.Count == 1 ? linked[0] : null;
            }, ct);
            await Task.WhenAll(groups, stats, source);
            var glance = new AppGlance(stats.Result, groups.Result, source.Result);
            _glanceCache[app.Id] = glance;
            if (ct.IsCancellationRequested || SelectedApp?.Id != app.Id) return;
            Glance = glance;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            if (SelectedApp?.Id == app.Id)
                Glance = new AppGlance(new InstallationStatistics(), [], null, $"Could not load install status: {ex.Message}");
        }
        finally
        {
            if (!ct.IsCancellationRequested && SelectedApp?.Id == app.Id) IsGlanceLoading = false;
        }
    }

    private DateTime? _lastRefreshed;
    /// <summary>When the list last finished loading from Intune; shown in the footer.</summary>
    public string LastRefreshedText => _lastRefreshed is { } t ? $"Last refreshed at {t:t}" : "";

    private void ToggleSort(string column)
    {
        if (_sortColumn == column)
        {
            _sortDesc = !_sortDesc;
        }
        else
        {
            _sortColumn = column;
            _sortDesc = column == "updated";   // dates newest-first, names A→Z
        }
        OnPropertyChanged(nameof(NameHeader));
        OnPropertyChanged(nameof(UpdatedHeader));
        _currentPage = 1;
        ApplyFilters();
    }

    public int CurrentPage { get => _currentPage; private set => Set(ref _currentPage, value); }

    private int _maxPage = 1;
    public int MaxPage { get => _maxPage; private set => Set(ref _maxPage, value); }

    private bool _canPrev, _canNext;
    public bool CanPrev { get => _canPrev; private set { if (Set(ref _canPrev, value)) PrevPageCommand.RaiseCanExecuteChanged(); } }
    public bool CanNext { get => _canNext; private set { if (Set(ref _canNext, value)) NextPageCommand.RaiseCanExecuteChanged(); } }

    private string _pageDisplay = "Page 1 of 1";
    public string PageDisplay { get => _pageDisplay; private set => Set(ref _pageDisplay, value); }

    private string _rangeText = "";
    public string RangeText { get => _rangeText; private set => Set(ref _rangeText, value); }

    public bool ShowPager => !IsLoading && _all.Count > 0;

    private bool _isLoading;
    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (!Set(ref _isLoading, value)) return;
            OnPropertyChanged(nameof(ShowEmpty));
            OnPropertyChanged(nameof(ShowConnectPrompt));
            OnPropertyChanged(nameof(ShowPager));
            RefreshCommand.RaiseCanExecuteChanged();
        }
    }

    private string _statusText = "";
    public string StatusText
    {
        get => _statusText;
        private set { if (Set(ref _statusText, value)) OnPropertyChanged(nameof(HasStatus)); }
    }
    public bool HasStatus => !string.IsNullOrEmpty(_statusText);

    private string _loadStatus = "";
    public string LoadStatus { get => _loadStatus; private set => Set(ref _loadStatus, value); }

    /// <summary>Shown when nobody is signed in.</summary>
    public bool ShowConnectPrompt => !IsLoading && !_auth.IsSignedIn;

    public bool ShowEmpty => !IsLoading && _auth.IsSignedIn && _all.Count == 0;

    // The page has asked for the list at least once.
    private bool _requested;

    public async Task LoadAsync(bool force = false)
    {
        _requested = true;
        if (IsLoading) return;

        if (!_auth.IsSignedIn)
        {
            _all.Clear();
            ApplyFilters();
            StatusText = "Sign in on the Settings page to load applications from Intune.";
            OnPropertyChanged(nameof(ShowEmpty));
            OnPropertyChanged(nameof(ShowConnectPrompt));
            return;
        }

        if (_loadedOnce && !force) return;

        IsLoading = true;
        StatusText = "";
        LoadStatus = "Connecting to Microsoft Intune…";
        try
        {
            var progress = new Progress<int>(n => LoadStatus = $"Loading applications… {n} fetched");
            var apps = await _apps.GetApplicationsAsync(force, progress);
            _all.Clear();
            _all.AddRange(apps);
            _glanceCache.Clear();
            _loadedOnce = true;
            _lastRefreshed = DateTime.Now;
            OnPropertyChanged(nameof(LastRefreshedText));
            _currentPage = 1;
            RebuildCategories();
            RebuildManufacturers();
            ApplyFilters();
            if (_all.Count == 0)
                StatusText = "No Win32 applications found in this tenant.";
        }
        catch (Exception ex)
        {
            StatusText = $"Could not load applications: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(ShowEmpty));
            OnPropertyChanged(nameof(ShowPager));
        }
    }

    private void GoToPage(int page)
    {
        _currentPage = Math.Clamp(page, 1, MaxPage);
        ApplyFilters();
    }

    private void ApplyFilters()
    {
        var matched = _all.Where(Matches);
        var filtered = (_sortColumn switch
        {
            "name" => _sortDesc ? matched.OrderByDescending(a => a.DisplayName) : matched.OrderBy(a => a.DisplayName),
            _ => _sortDesc ? matched.OrderByDescending(a => a.LastModified) : matched.OrderBy(a => a.LastModified),
        }).ToList();
        _totalCount = filtered.Count;

        MaxPage = _totalCount > 0 ? (int)Math.Ceiling(_totalCount / (double)PageSize) : 1;
        if (_currentPage > MaxPage) _currentPage = MaxPage;
        if (_currentPage < 1) _currentPage = 1;
        CurrentPage = _currentPage;

        var skip = (_currentPage - 1) * PageSize;
        var paged = filtered.Skip(skip).Take(PageSize).ToList();

        // Clearing the page makes the list drop its selection; keep it when the app is still shown.
        var selectedId = _selectedApp?.Id;
        Page.Clear();
        foreach (var a in paged) Page.Add(a);
        var stillShown = paged.FirstOrDefault(a => a.Id == selectedId);
        if (ReferenceEquals(stillShown, _selectedApp) && stillShown != null)
        {
            // Same app: a reload may have brought new install figures or duplicates.
            OnPropertyChanged(nameof(DuplicateCount));
            OnPropertyChanged(nameof(HasDuplicates));
            OnPropertyChanged(nameof(DuplicateText));
            if (!_glanceCache.ContainsKey(stillShown.Id)) ShowGlance(stillShown);
        }
        SelectedApp = stillShown;
        LoadPageIcons(paged);

        PageDisplay = $"Page {_currentPage} of {MaxPage}";
        RangeText = _totalCount > 0 ? $"Showing {skip + 1}–{skip + paged.Count} of {_totalCount}" : "No applications";
        CanPrev = _currentPage > 1;
        CanNext = _currentPage < MaxPage;
    }

    private CancellationTokenSource? _iconsCts;

    /// <summary>Fetches the icons of the rows on screen, a few at a time; a new page drops the rest.</summary>
    private void LoadPageIcons(List<IntuneApplication> rows)
    {
        _iconsCts?.Cancel();
        var ct = (_iconsCts = new CancellationTokenSource()).Token;
        var waiting = new ConcurrentQueue<IntuneApplication>(rows.Where(a => a.IconPath.Length == 0));
        for (var i = 0; i < Math.Min(4, waiting.Count); i++)
            ErrorReporter.FireAndForget(async () =>
            {
                while (!ct.IsCancellationRequested && waiting.TryDequeue(out var app))
                {
                    try
                    {
                        app.IconPath = await _apps.GetAppIconAsync(app) ?? "";
                    }
                    catch (Exception ex)
                    {
                        // A row without its icon keeps the letter tile.
                        Debug.WriteLine($"The icon of {app.DisplayName} could not be loaded: {ex.Message}");
                    }
                }
            });
    }

    private void RebuildCategories()
    {
        var previous = _selectedCategory;
        Categories.Clear();
        Categories.Add(AllCategories);
        foreach (var c in _all
                     .SelectMany(a => a.Category.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                     .Distinct()
                     .OrderBy(c => c))
            Categories.Add(c);

        // Field, not property: the setter would run ApplyFilters a second time.
        _selectedCategory = !string.IsNullOrEmpty(previous) && Categories.Contains(previous) ? previous : AllCategories;
        OnPropertyChanged(nameof(SelectedCategory));
    }

    private void RebuildManufacturers()
    {
        var previous = _selectedManufacturer;
        Manufacturers.Clear();
        Manufacturers.Add(AllManufacturers);
        foreach (var m in _all
                     .Select(a => a.Publisher.Trim())
                     .Where(m => !string.IsNullOrEmpty(m))
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(m => m))
            Manufacturers.Add(m);

        _selectedManufacturer = !string.IsNullOrEmpty(previous) && Manufacturers.Contains(previous) ? previous : AllManufacturers;
        OnPropertyChanged(nameof(SelectedManufacturer));
    }

    private bool Matches(IntuneApplication a)
    {
        if (!string.IsNullOrEmpty(_selectedCategory) && _selectedCategory != AllCategories &&
            !a.Category.Split(',', StringSplitOptions.TrimEntries).Contains(_selectedCategory))
            return false;

        if (!string.IsNullOrEmpty(_selectedManufacturer) && _selectedManufacturer != AllManufacturers &&
            !string.Equals(a.Publisher.Trim(), _selectedManufacturer, StringComparison.OrdinalIgnoreCase))
            return false;

        var days = UpdatedWindowChoices.FirstOrDefault(w => w.Label == _selectedUpdatedWindow).Days;
        if (days > 0 && IntuneApplication.ToUtc(a.LastModified) < DateTime.UtcNow.AddDays(-days))
            return false;

        if (string.IsNullOrWhiteSpace(_search)) return true;
        var q = _search.Trim();
        return a.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || a.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>A label and kind for StatusBadgeTemplate.</summary>
public sealed record StateBadge(string StatusLabel, string StatusKind);

/// <summary>The Applications rail's summary of one app: install rollup, assignments and its share folder.</summary>
public sealed record AppGlance(InstallationStatistics Statistics, List<AssignedGroup> AssignedGroups, string? SourcePath, string Error = "")
{
    public bool HasError => Error.Length > 0;
}
