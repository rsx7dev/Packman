using Packman.Services;
using System.Collections.ObjectModel;
using System.IO;

namespace Packman.ViewModels;

/// <summary>
/// "Get from WinGet" on the Package step: search the community repository, download the
/// installer and hand it to the same reader a browsed file goes through.
/// </summary>
public sealed class WingetImportViewModel : ObservableObject
{
    private readonly CreatePackageViewModel _create;
    private CancellationTokenSource? _cts;

    public WingetImportViewModel(CreatePackageViewModel create)
    {
        _create = create;
        ToggleCommand = new RelayCommand(() => IsOpen = !IsOpen);
        SearchCommand = new AsyncRelayCommand(SearchAsync, () => !IsBusy && Query.Trim().Length >= 2);
        DownloadCommand = new AsyncRelayCommand(DownloadAsync, () => !IsBusy && Selected != null);
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsBusy);
    }

    public RelayCommand ToggleCommand { get; }
    public AsyncRelayCommand SearchCommand { get; }
    public AsyncRelayCommand DownloadCommand { get; }
    public RelayCommand CancelCommand { get; }

    public ObservableCollection<WingetPackage> Results { get; } = new();

    private bool _isOpen;
    public bool IsOpen { get => _isOpen; set => Set(ref _isOpen, value); }

    private string _query = "";
    public string Query
    {
        get => _query;
        set { if (Set(ref _query, value)) SearchCommand.RaiseCanExecuteChanged(); }
    }

    private WingetPackage? _selected;
    public WingetPackage? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) DownloadCommand.RaiseCanExecuteChanged(); }
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            SearchCommand.RaiseCanExecuteChanged();
            DownloadCommand.RaiseCanExecuteChanged();
            CancelCommand.RaiseCanExecuteChanged();
        }
    }

    private string _status = "";
    public string Status { get => _status; private set => Set(ref _status, value); }

    private async Task SearchAsync()
    {
        var query = Query.Trim();
        await RunAsync($"Searching WinGet for \"{query}\"…", async ct =>
        {
            var packages = await WingetService.SearchAsync(query, ct);
            Results.Clear();
            foreach (var package in packages) Results.Add(package);
            Selected = Results.FirstOrDefault();
            return packages.Count == 0 ? $"Nothing in WinGet matches \"{query}\"." : "";
        });
    }

    private async Task DownloadAsync()
    {
        if (Selected is not { } package) return;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Packman", "WinGet", package.Id);
        await RunAsync($"Downloading {package.Name} {package.Version}…", async ct =>
        {
            var installer = await WingetService.DownloadAsync(package, _create.Architecture, folder, ct);
            _create.LoadSource(installer);
            IsOpen = false;
            return "";
        });
    }

    /// <summary>One winget call at a time; its failure becomes the status line, not a dialog.</summary>
    private async Task RunAsync(string busyText, Func<CancellationToken, Task<string>> work)
    {
        _cts = new CancellationTokenSource();
        IsBusy = true;
        Status = busyText;
        try { Status = await work(_cts.Token); }
        catch (OperationCanceledException) { Status = "Cancelled."; }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Status = ex.Message;
        }
        finally
        {
            IsBusy = false;
            _cts.Dispose();
            _cts = null;
        }
    }
}
