using System.IO;
using Packman.Helpers;
using Packman.Services;

namespace Packman.ViewModels;

/// <summary>
/// First-run setup: the one thing Packman cannot guess, the folder packages are written to.
/// The PSADT template ships with Packman, IntuneWinAppUtil is downloaded on the first publish,
/// and connecting to Intune is done in Settings when publishing, so none of them is asked here.
/// </summary>
public sealed class OnboardingViewModel : ObservableObject
{
    private readonly SettingsService _svc;
    private CancellationTokenSource? _cts;

    /// <summary>Raised after the packages folder has been saved.</summary>
    public event Action? Completed;

    private string _applicationsRoot;
    public string ApplicationsRoot
    {
        get => _applicationsRoot;
        set
        {
            if (!Set(ref _applicationsRoot, value)) return;
            ApplicationsRootCheck = null;
            _seenFor = null;
        }
    }

    private SetupCheck? _applicationsRootCheck;
    /// <summary>The result of the last check of the folder; null once the folder is edited.</summary>
    public SetupCheck? ApplicationsRootCheck { get => _applicationsRootCheck; private set => Set(ref _applicationsRootCheck, value); }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set { if (Set(ref _isBusy, value)) NextCommand.RaiseCanExecuteChanged(); }
    }

    public AsyncRelayCommand NextCommand { get; }
    public RelayCommand CancelCommand { get; }

    // The folder whose warning or "create it?" question is on screen. Pressing Get started
    // again for the same folder is the answer: continue anyway, or create the folder.
    private string? _seenFor;

    internal const string ContinueAnyway = " Press Get started again to continue anyway.";
    internal const string CreateQuestion =
        "This folder does not exist yet. Press Get started again to create it, or choose another folder.";

    /// <summary>
    /// What Get started runs: checks the folder, saves it and completes. A bad folder stays on the
    /// page. A missing folder is created on the second press, and a warning (read-only) is shown
    /// once before the second press continues, so it is read before the window closes.
    /// </summary>
    public async Task NextAsync()
    {
        if (IsBusy) return;

        var root = ApplicationsRoot.Trim();
        _cts = new CancellationTokenSource();
        IsBusy = true;
        try
        {
            var answered = _seenFor != null && _seenFor == root;
            // WaitAsync lets Cancel free the page while a dead share is still timing out.
            var (check, creatable) = await Task.Run(() =>
            {
                if (answered && CanCreate(root)) Directory.CreateDirectory(root);
                return (SetupChecks.ApplicationsRoot(root), CanCreate(root));
            }).WaitAsync(_cts.Token);
            // A folder edited while the check ran makes it stale; the user presses Get started again.
            if (root != ApplicationsRoot.Trim()) return;

            if (check.Kind == "bad" && creatable)
            {
                ApplicationsRootCheck = new("warn", CreateQuestion);
                _seenFor = root;
                return;
            }
            if (check.Kind == "warn" && !answered)
            {
                ApplicationsRootCheck = check with { Message = check.Message + ContinueAnyway };
                _seenFor = root;
                return;
            }
            ApplicationsRootCheck = check;
            if (check.Kind == "bad") return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ApplicationsRootCheck = new("bad", $"The folder could not be created: {ex.Message}");
            _seenFor = null;
            return;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            IsBusy = false;
        }

        _svc.Settings.NetworkPaths.IntuneApplications = root;
        try
        {
            _svc.Save();
        }
        catch (Exception ex)
        {
            ApplicationsRootCheck = new("bad", $"Settings could not be saved: {ex.Message}");
            return;
        }
        Completed?.Invoke();
    }

    /// <summary>A full path that is not there yet, on a drive or share that is: Packman can make it.</summary>
    private static bool CanCreate(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || Directory.Exists(path) || File.Exists(path))
                return false;
            var volume = Path.GetPathRoot(path);
            return !string.IsNullOrEmpty(volume) && Directory.Exists(volume);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    public OnboardingViewModel(SettingsService svc)
    {
        _svc = svc;
        _applicationsRoot = svc.Settings.NetworkPaths.IntuneApplications;
        NextCommand = new AsyncRelayCommand(NextAsync, () => !IsBusy);
        CancelCommand = new RelayCommand(() => _cts?.Cancel());
    }
}
