using System.IO;
using Packman.Helpers;
using Packman.Services;

namespace Packman.ViewModels;

/// <summary>First-run setup asks where packages are written and, optionally, for a PSADT template of your own.</summary>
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

    private bool _useOwnTemplate;
    /// <summary>Off uses the template that ships with Packman.</summary>
    public bool UseOwnTemplate
    {
        get => _useOwnTemplate;
        set { if (Set(ref _useOwnTemplate, value)) { OnPropertyChanged(nameof(UseBuiltInTemplate)); TemplateCheck = null; } }
    }

    // A radio button only ever sets its own property to true.
    public bool UseBuiltInTemplate { get => !_useOwnTemplate; set { if (value) UseOwnTemplate = false; } }

    private string _templatePath = "";
    /// <summary>A PSADT v4 template folder, or a zip of one.</summary>
    public string TemplatePath
    {
        get => _templatePath;
        set { if (Set(ref _templatePath, value)) TemplateCheck = null; }
    }

    private SetupCheck? _templateCheck;
    /// <summary>What is wrong with the chosen template; null until Get started finds a problem.</summary>
    public SetupCheck? TemplateCheck { get => _templateCheck; private set => Set(ref _templateCheck, value); }

    private static SetupCheck CheckTemplate(string path)
    {
        if (!ZipSource.IsZip(path)) return SetupChecks.Template(path);
        return TemplateZip.Problem(path) is { } problem ? new("bad", problem) : new("ok", "PSADT v4 template zip.");
    }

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
    /// What Get started runs: checks the folder, saves it and completes. A missing folder is created on the
    /// second press, and a warning is shown once before the second press continues.
    /// </summary>
    public async Task NextAsync()
    {
        if (IsBusy) return;

        var root = ApplicationsRoot.Trim();
        var template = UseOwnTemplate ? TemplatePath.Trim().Trim('"') : "";
        _cts = new CancellationTokenSource();
        IsBusy = true;
        try
        {
            // Checked before the folder, so nothing is created while the template still needs fixing.
            if (UseOwnTemplate)
            {
                var check = await Task.Run(() => CheckTemplate(template)).WaitAsync(_cts.Token);
                if (check.Kind == "bad")
                {
                    TemplateCheck = check;
                    return;
                }
            }

            var answered = _seenFor != null && _seenFor == root;
            // WaitAsync lets Cancel free the page while a dead share is still timing out.
            var (rootCheck, creatable) = await Task.Run(() =>
            {
                if (answered && CanCreate(root)) Directory.CreateDirectory(root);
                return (SetupChecks.ApplicationsRoot(root), CanCreate(root));
            }).WaitAsync(_cts.Token);
            // A folder edited while the check ran makes it stale; the user presses Get started again.
            if (root != ApplicationsRoot.Trim()) return;

            if (rootCheck.Kind == "bad" && creatable)
            {
                ApplicationsRootCheck = new("warn", CreateQuestion);
                _seenFor = root;
                return;
            }
            if (rootCheck.Kind == "warn" && !answered)
            {
                ApplicationsRootCheck = rootCheck with { Message = rootCheck.Message + ContinueAnyway };
                _seenFor = root;
                return;
            }
            ApplicationsRootCheck = rootCheck;
            if (rootCheck.Kind == "bad") return;

            // A zip becomes a folder of its own; that folder is the template from here on.
            if (UseOwnTemplate && ZipSource.IsZip(template))
            {
                try
                {
                    template = await Task.Run(() => TemplateZip.Unpack(template)).WaitAsync(_cts.Token);
                    // The zip had the script; this also wants the PSAppDeployToolkit folder beside it.
                    if (SetupChecks.Template(template) is { Kind: "bad" } incomplete)
                    {
                        TemplateCheck = incomplete;
                        return;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    TemplateCheck = new("bad", $"The zip could not be unpacked: {ex.Message}");
                    return;
                }
            }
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
        _svc.Settings.NetworkPaths.PSADTTemplate = template;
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
