using Packman.Models;
using Packman.Services;
using System.Collections.ObjectModel;
using System.IO;

namespace Packman.ViewModels;

/// <summary>
/// The Catalog page: search the published recipes, read one, and hand its installer to Create.
/// </summary>
public sealed class CatalogViewModel : ObservableObject
{
    private const int PageSize = 50;
    public const string AllTiers = "All", ImprovedTiers = "Curated", VerifiedTier = "Verified";

    private IReadOnlyList<CatalogEntry> _all = [];
    private CancellationTokenSource? _recipeCts;
    private CancellationTokenSource? _downloadCts;

    /// <summary>The download is in; the host starts a new package from it and says whether it did.</summary>
    public Func<CatalogRecipe, CatalogInstaller, string, Task<bool>>? Use { get; set; }

    public CatalogViewModel()
    {
        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(refresh: true), () => !IsLoading);
        NextPageCommand = new RelayCommand(() => GoToPage(_currentPage + 1), () => _currentPage < _maxPage);
        PrevPageCommand = new RelayCommand(() => GoToPage(_currentPage - 1), () => _currentPage > 1);
        UseCommand = new AsyncRelayCommand(UseAsync, () => Recipe != null && SelectedArchitecture != null && !IsDownloading);
        CancelCommand = new RelayCommand(() => _downloadCts?.Cancel(), () => IsDownloading);
    }

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand NextPageCommand { get; }
    public RelayCommand PrevPageCommand { get; }
    public AsyncRelayCommand UseCommand { get; }
    public RelayCommand CancelCommand { get; }

    public ObservableCollection<CatalogEntry> Page { get; } = [];
    public IReadOnlyList<string> Tiers { get; } = [AllTiers, ImprovedTiers, VerifiedTier];

    // ── The list ────────────────────────────────────────────────────────────

    private bool _isLoading;
    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (!Set(ref _isLoading, value, [nameof(ShowEmpty), nameof(ShowPager)])) return;
            RefreshCommand.RaiseCanExecuteChanged();
        }
    }

    private string _loadProblem = "";
    /// <summary>Why the list is missing or is a stored copy; empty when it is current.</summary>
    public string LoadProblem { get => _loadProblem; private set => Set(ref _loadProblem, value, [nameof(HasLoadProblem), nameof(EmptyText)]); }
    public bool HasLoadProblem => _loadProblem.Length > 0;
    /// <summary>The list is showing, but from the stored copy.</summary>
    public bool ShowStaleNote => HasLoadProblem && _all.Count > 0;

    private string _updatedText = "";
    public string UpdatedText { get => _updatedText; private set => Set(ref _updatedText, value); }

    private string _search = "";
    public string Search
    {
        get => _search;
        set { if (Set(ref _search, value)) { _currentPage = 1; ApplyFilters(); } }
    }

    private string _selectedTier = AllTiers;
    public string SelectedTier
    {
        get => _selectedTier;
        set { if (value != null && Set(ref _selectedTier, value)) { _currentPage = 1; ApplyFilters(); } }
    }

    public string SearchPlaceholder => _all.Count > 0 ? $"Search {_all.Count:N0} apps" : "Search the Catalog";

    private int _currentPage = 1, _maxPage = 1;

    private string _pageDisplay = "Page 1 of 1";
    public string PageDisplay { get => _pageDisplay; private set => Set(ref _pageDisplay, value); }

    private string _rangeText = "";
    public string RangeText { get => _rangeText; private set => Set(ref _rangeText, value); }

    public bool ShowPager => !IsLoading && _all.Count > 0;
    public bool ShowEmpty => !IsLoading && Page.Count == 0;
    public string EmptyTitle => _all.Count == 0 ? "The Catalog is not available" : "No apps match";
    public string EmptyText => _all.Count == 0
        ? (HasLoadProblem ? LoadProblem : "Press Refresh to download the Catalog.")
        : "Try another name, publisher or WinGet ID. An app that is not here can still be packaged from Create, with Get the installer from WinGet.";

    /// <summary>Loads the list when the page is shown; <paramref name="refresh"/> skips the stored copy.</summary>
    public async Task LoadAsync(bool refresh = false)
    {
        if (IsLoading || (_all.Count > 0 && !refresh)) return;
        IsLoading = true;
        try
        {
            var result = await CatalogService.LoadIndexAsync(refresh, CancellationToken.None);
            _all = result.Index.Apps;
            LoadProblem = result.Problem.Length > 0 ? $"Showing the copy from {result.FetchedUtc.ToLocalTime():g}. {result.Problem}" : "";
            UpdatedText = DateTime.TryParse(result.Index.Generated, null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var built)
                ? $"Built {built.ToLocalTime():MMM d, HH:mm}" : "";
        }
        catch (InvalidOperationException ex)
        {
            LoadProblem = ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
        RaiseAll(nameof(SearchPlaceholder), nameof(EmptyTitle), nameof(EmptyText), nameof(ShowStaleNote));
        ApplyFilters();
    }

    private void GoToPage(int page)
    {
        _currentPage = Math.Clamp(page, 1, _maxPage);
        ApplyFilters();
    }

    private bool Matches(CatalogEntry entry)
    {
        if (_selectedTier == ImprovedTiers && !entry.IsImproved) return false;
        if (_selectedTier == VerifiedTier && entry.Tier != CatalogTier.Verified) return false;
        var words = _search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.All(w => entry.Name.Contains(w, StringComparison.OrdinalIgnoreCase)
                              || entry.Publisher.Contains(w, StringComparison.OrdinalIgnoreCase)
                              || entry.Id.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    private void ApplyFilters()
    {
        // Verified and curated recipes lead, then a name that starts with what was typed.
        var typed = _search.Trim();
        var filtered = _all.Where(Matches)
            .OrderBy(e => e.Tier == CatalogTier.Verified ? 0 : e.IsImproved ? 1 : 2)
            .ThenBy(e => typed.Length > 0 && e.Name.StartsWith(typed, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _maxPage = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)PageSize));
        _currentPage = Math.Clamp(_currentPage, 1, _maxPage);
        var skip = (_currentPage - 1) * PageSize;
        var paged = filtered.Skip(skip).Take(PageSize).ToList();

        var selectedId = _selected?.Id;
        Page.Clear();
        foreach (var entry in paged) Page.Add(entry);
        Selected = paged.FirstOrDefault(e => e.Id == selectedId);

        PageDisplay = $"Page {_currentPage} of {_maxPage}";
        RangeText = filtered.Count > 0 ? $"Showing {skip + 1}–{skip + paged.Count} of {filtered.Count:N0}" : "";
        NextPageCommand.RaiseCanExecuteChanged();
        PrevPageCommand.RaiseCanExecuteChanged();
        RaiseAll(nameof(ShowEmpty), nameof(ShowPager));
    }

    // ── The selected recipe ─────────────────────────────────────────────────

    private CatalogEntry? _selected;
    public CatalogEntry? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            ErrorReporter.FireAndForget(() => ShowRecipeAsync(value));
        }
    }

    private CatalogRecipe? _recipe;
    public CatalogRecipe? Recipe
    {
        get => _recipe;
        private set
        {
            if (!Set(ref _recipe, value, [nameof(TierExplanation), nameof(Architectures), nameof(ProcessesText), nameof(HasProcesses), nameof(Notes), nameof(HasNotes)])) return;
            // Cleared first, so the new list starts with no stale choice.
            _selectedArchitecture = null;
            OnPropertyChanged(nameof(SelectedArchitecture));
            SelectedArchitecture = Architectures.Contains("x64") ? "x64" : Architectures.FirstOrDefault();
            UseCommand.RaiseCanExecuteChanged();
        }
    }

    private string _recipeStatus = "";
    /// <summary>"Loading…" or why the recipe could not be read.</summary>
    public string RecipeStatus { get => _recipeStatus; private set => Set(ref _recipeStatus, value); }

    private async Task ShowRecipeAsync(CatalogEntry? entry)
    {
        _recipeCts?.Cancel();
        _recipeCts = null;
        Recipe = null;
        DownloadStatus = "";
        if (entry == null) { RecipeStatus = ""; return; }

        var cts = _recipeCts = new CancellationTokenSource();
        RecipeStatus = "Loading the recipe…";
        try
        {
            var recipe = await CatalogService.GetRecipeAsync(entry.Id, cts.Token);
            if (cts.IsCancellationRequested) return;
            Recipe = recipe;
            RecipeStatus = "";
        }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException ex)
        {
            if (!cts.IsCancellationRequested) RecipeStatus = ex.Message;
        }
    }

    public string TierExplanation => _recipe == null ? "" : CatalogTier.Explain(_recipe.Tier);
    public IReadOnlyList<string> Architectures =>
        _recipe?.Installers.Select(i => i.Architecture).Where(CatalogRecipe.CanPackage).ToList() ?? [];
    public bool HasProcesses => _recipe?.CloseProcesses.Count > 0;
    public string ProcessesText => _recipe == null ? "" : string.Join(", ", _recipe.CloseProcesses.Select(p => p.Name));
    public string Notes => _recipe?.Notes ?? "";
    public bool HasNotes => Notes.Length > 0;

    private string? _selectedArchitecture;
    public string? SelectedArchitecture
    {
        get => _selectedArchitecture;
        set
        {
            if (!Set(ref _selectedArchitecture, value)) return;
            RaiseAll(nameof(Installer), nameof(TypeText), nameof(ContextText), nameof(InstallText), nameof(InstallSource),
                nameof(UninstallText), nameof(UninstallSource), nameof(DetectionText), nameof(DetectionSource),
                nameof(DownloadHost), nameof(Sha256Short));
            UseCommand.RaiseCanExecuteChanged();
        }
    }

    public CatalogInstaller? Installer => _recipe?.Installers.FirstOrDefault(i => i.Architecture == _selectedArchitecture);

    public string TypeText => Installer?.Type switch
    {
        "msi" or "wix" => "MSI",
        "inno" => "Inno Setup",
        "nullsoft" => "NSIS",
        "burn" => "WiX Burn",
        null => "",
        _ => "EXE",
    };

    public string ContextText => Installer == null ? "" : Installer.IsUserScope ? "User" : "System";

    public string InstallText => Installer is not { } i ? ""
        : i.Install.Arguments.Length > 0 ? i.Install.Arguments
        : i.IsMsi ? "PSADT's own quiet MSI install" : "";
    public string InstallSource => SourceLabel(Installer?.Install.Source);

    public string UninstallText => Installer?.Uninstall switch
    {
        { Method: "msi" } u => $"MSI product code {u.ProductCode}",
        { Method: "uninstallString" } u => $"The uninstaller registered for \"{u.Key}\", with {u.Arguments}",
        { Method: "file" } u => $"{u.Path} {u.Arguments}".Trim(),
        _ => "",
    };
    public string UninstallSource => SourceLabel(Installer?.Uninstall.Source);

    public string DetectionText => Installer?.Detection switch
    {
        { Type: "msi" } d => $"MSI product code {d.ProductCode}",
        { Type: "uninstallKey" } d when Installer!.IsUserScope =>
            $"Uninstall key \"{d.Key}\" is per user, which Intune cannot read: set a file rule in Configure",
        { Type: "uninstallKey" } d => $"Uninstall key \"{d.Key}\", version {Symbol(d.Operator)} {d.Version}",
        { Type: "file" } d => d.Version.Length > 0 ? $"{d.Path}\\{d.File}, version {Symbol(d.Operator)} {d.Version}" : $"{d.Path}\\{d.File} exists",
        _ => "",
    };
    public string DetectionSource => SourceLabel(Installer?.Detection.Source);

    private static string Symbol(string op) => op == "==" ? "=" : "≥";

    private static string SourceLabel(string? source) => source switch
    {
        "manifest" => "from the WinGet manifest",
        "type" => "from the installer type",
        "curated" => "curated",
        _ => "",
    };

    public string DownloadHost => Uri.TryCreate(Installer?.Url, UriKind.Absolute, out var uri) ? uri.Host : "";
    public string Sha256Short => Installer is { Sha256.Length: 64 } i ? $"{i.Sha256[..8]}…{i.Sha256[^6..]}" : "";

    // ── Download and use ────────────────────────────────────────────────────

    private bool _isDownloading;
    public bool IsDownloading
    {
        get => _isDownloading;
        private set
        {
            if (!Set(ref _isDownloading, value)) return;
            UseCommand.RaiseCanExecuteChanged();
            CancelCommand.RaiseCanExecuteChanged();
        }
    }

    private string _downloadStatus = "";
    public string DownloadStatus { get => _downloadStatus; private set => Set(ref _downloadStatus, value); }

    private async Task UseAsync()
    {
        if (Recipe is not { } recipe || Installer is not { } installer) return;
        var folder = Path.Combine(CatalogService.CacheFolder, "Downloads", recipe.Id, installer.Architecture);
        var what = $"{recipe.Name} {recipe.Version}";
        _downloadCts = new CancellationTokenSource();
        IsDownloading = true;
        DownloadStatus = $"Downloading {what}…";
        try
        {
            var progress = new Progress<string>(done => DownloadStatus = $"Downloading {what}: {done}");
            var file = await CatalogService.DownloadAsync(installer, folder, progress, _downloadCts.Token);
            DownloadStatus = Use != null && await Use(recipe, installer, file)
                ? ""
                : "Downloaded, but not used: the package that is open is busy or has unsaved scripts.";
        }
        catch (OperationCanceledException) { DownloadStatus = "Cancelled."; }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            DownloadStatus = ex.Message;
        }
        finally
        {
            IsDownloading = false;
            _downloadCts.Dispose();
            _downloadCts = null;
        }
    }
}
