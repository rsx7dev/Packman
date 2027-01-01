using Packman.Helpers;
using Packman.Models;
using Packman.Services;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;

namespace Packman.ViewModels;

public class CreatePackageViewModel : ObservableObject
{
    private string _sourcesPath = "";
    private string _appName = "";
    private string _manufacturer = "";
    private string _version = "";
    private bool _userInstall = false;
    private string _architecture = "x64";
    private MsiInfoService.MsiInfo? _currentMsiInfo;
    private string _currentPackagePath = "";
    private string _statusText = "";
    private bool _isGenerating = false;
    private string _extractedIconPath = "";
    private string _installArguments = "";
    private string _uninstallArguments = "";
    private InstallerDetection? _detection;
    private string _installerError = "";
    private bool _isReadingInstaller;
    private string _msiSearch = "";
    private int _readSequence;
    private bool _isFolderSource;
    private bool _unpackSource = true;
    private IReadOnlyList<string> _sourceInstallers = [];
    private string _selectedInstaller = "";
    private string _pickedInstaller = "";

    // Fields the last installer filled in. The next installer replaces these; what the
    // user typed (anything through the public setters) is kept.
    private readonly HashSet<string> _autoFilled = new();

    public string SourcesPath
    {
        get => _sourcesPath;
        set
        {
            if (!Set(ref _sourcesPath, value)) return;
            _sourceInstallers = [];
            _selectedInstaller = "";
            _pickedInstaller = "";
            RaiseAll(nameof(IsZipSource), nameof(HasInstallerChoice), nameof(HasNoSourceInstallers),
                nameof(SourceInstallers), nameof(SelectedInstaller));
            RaiseRecipe();
            ResetInstaller();
        }
    }

    // A different source or installer must not inherit the previous file's insight or switches.
    private void ResetInstaller()
    {
        _readSequence++;
        _detection = null;
        InstallerError = "";
        IsReadingInstaller = false;
        MsiSearch = "";
        InstallArguments = "";
        UninstallArguments = "";
        CurrentMsiInfo = null;
        RaiseAll(nameof(InstallerType), nameof(PackageType), nameof(IsExeInstaller), nameof(HasSourceFile));
        RaiseInstallerState();
    }

    // ── Source kinds: one installer file, a folder, or a zip ────────────────
    private string CleanSourcePath => _sourcesPath.Trim().Trim('"').Trim();

    /// <summary>The Folder tab of the source picker. Switching tabs drops a source of the other kind.</summary>
    public bool IsFolderSource
    {
        get => _isFolderSource;
        set
        {
            if (!Set(ref _isFolderSource, value)) return;
            if (CleanSourcePath.Length > 0 && Directory.Exists(CleanSourcePath) != value) ClearSource();
        }
    }

    public bool IsZipSource => ZipSource.IsZip(CleanSourcePath) && File.Exists(CleanSourcePath);

    /// <summary>Extract a zip source into Files; off copies the archive as it is.</summary>
    public bool UnpackSource
    {
        get => _unpackSource;
        set { if (Set(ref _unpackSource, value) && IsZipSource) LoadSource(CleanSourcePath); }
    }

    /// <summary>A folder or unpacked zip can hold several installers, so the one to run is chosen.</summary>
    public bool HasInstallerChoice => Directory.Exists(CleanSourcePath) || (IsZipSource && _unpackSource);
    public bool HasNoSourceInstallers => HasInstallerChoice && _sourceInstallers.Count == 0 && LoadedSourcePath == CleanSourcePath;

    /// <summary>The MSI and EXE files inside the folder or zip, relative to its root.</summary>
    public IReadOnlyList<string> SourceInstallers => _sourceInstallers;

    public string SelectedInstaller
    {
        get => _selectedInstaller;
        set
        {
            // The list clears its selection while its items are swapped; only a listed installer counts.
            if (value == null || !_sourceInstallers.Contains(value) || !Set(ref _selectedInstaller, value)) return;
            _pickedInstaller = value;
            ReadSelectedInstaller();
        }
    }

    /// <summary>Files, folders and zips copied into Files beside the source.</summary>
    public ObservableCollection<ExtraSource> ExtraSources { get; } = [];
    public RelayCommand<ExtraSource> RemoveExtraSourceCommand { get; }

    public void AddExtraSources(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            var known = ExtraSources.Any(x => x.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (!known && !path.Equals(CleanSourcePath, StringComparison.OrdinalIgnoreCase))
                ExtraSources.Add(new ExtraSource(path));
        }
    }

    public string AppName
    {
        get => _appName;
        set { if (Set(ref _appName, value, [nameof(PreviewTitle)])) _autoFilled.Remove(nameof(AppName)); }
    }

    public string Manufacturer
    {
        get => _manufacturer;
        set { if (Set(ref _manufacturer, value)) _autoFilled.Remove(nameof(Manufacturer)); }
    }

    public string Version
    {
        get => _version;
        set { if (Set(ref _version, value, [nameof(PreviewMeta)])) _autoFilled.Remove(nameof(Version)); }
    }

    /// <summary>Loader write: fills a blank field from the installer and remembers it was not typed.</summary>
    private void Fill(ref string field, string? value, string name, params string[] dependents)
    {
        if (!string.IsNullOrWhiteSpace(field) || string.IsNullOrWhiteSpace(value)) return;
        Set(ref field, value, dependents, name);
        _autoFilled.Add(name);
    }

    /// <summary>Blanks what the previous installer filled in, so the new one can fill it again.</summary>
    private void ClearAutoFilled()
    {
        if (_autoFilled.Contains(nameof(AppName))) Set(ref _appName, "", [nameof(PreviewTitle)], nameof(AppName));
        if (_autoFilled.Contains(nameof(Manufacturer))) Set(ref _manufacturer, "", nameof(Manufacturer));
        if (_autoFilled.Contains(nameof(Version))) Set(ref _version, "", [nameof(PreviewMeta)], nameof(Version));
        _autoFilled.Clear();
    }

    public bool UserInstall
    {
        get => _userInstall;
        set { if (Set(ref _userInstall, value)) RaiseAll(nameof(InstallContextHelp), nameof(PreviewMeta), nameof(MsiWarnings), nameof(HasMsiWarnings)); }
    }

    /// <summary>One line under the SYSTEM / USER toggle.</summary>
    public string InstallContextHelp => _userInstall
        ? "Installs only for the current user, without requiring elevation."
        : "Installs for all users with elevated privileges (most common for managed apps).";

    /// <summary>Written to the script's AppArch field.</summary>
    public string Architecture
    {
        get => _architecture;
        set => Set(ref _architecture, value, [nameof(PreviewMeta), nameof(MsiWarnings), nameof(HasMsiWarnings)]);
    }

    private string _scriptAuthor = "";
    /// <summary>This package's AppScriptAuthor; empty uses the author from Settings.</summary>
    public string ScriptAuthor { get => _scriptAuthor; set => Set(ref _scriptAuthor, value); }

    public MsiInfoService.MsiInfo? CurrentMsiInfo
    {
        get => _currentMsiInfo;
        set { if (Set(ref _currentMsiInfo, value, [nameof(ProductCode), nameof(HasProductCode)])) RaiseInstallerState(); }
    }

    public string CurrentPackagePath
    {
        get => _currentPackagePath;
        set { if (Set(ref _currentPackagePath, value)) RaiseAddCanExecute(); }
    }

    public string StatusText
    {
        get => _statusText;
        set => Set(ref _statusText, value);
    }

    public bool IsGenerating
    {
        get => _isGenerating;
        set
        {
            if (!Set(ref _isGenerating, value)) return;
            CancelCommand.RaiseCanExecuteChanged();
            RaiseAddCanExecute();
        }
    }

    private CancellationTokenSource? _cts;

    /// <summary>The last generate was stopped by the user, so it is not an error to pop up.</summary>
    public bool WasCancelled { get; private set; }

    /// <summary>Stops the copy; the generator removes the half-built folder.</summary>
    public RelayCommand CancelCommand { get; }

    public CreatePackageViewModel()
    {
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsGenerating);
        RemoveExtraSourceCommand = new RelayCommand<ExtraSource>(extra => ExtraSources.Remove(extra));
        AddInstallSwitchCommand = new RelayCommand<string>(text => AddSwitch(text, uninstall: false), _ => CanAddArguments);
        AddUninstallSwitchCommand = new RelayCommand<string>(text => AddSwitch(text, uninstall: true), _ => CanAddArguments);
        AddMsiPropertyCommand = new RelayCommand<string>(
            argument => InstallArguments = ArgumentLine.Append(InstallArguments, argument), _ => CanAddArguments);
        AddMsiFeatureCommand = new RelayCommand<string>(
            feature => InstallArguments = AddFeature(InstallArguments, feature), _ => CanAddArguments);
    }

    public string ExtractedIconPath
    {
        get => _extractedIconPath;
        set => Set(ref _extractedIconPath, value);
    }

    // ── Package preview (the rail beside the Package step) ──────────────
    // The file the package runs: the picked installer, or the one chosen inside a folder or zip.
    private string InstallerName => HasInstallerChoice ? _selectedInstaller : CleanSourcePath;

    /// <summary>Installer kind read from the file extension.</summary>
    public string InstallerType => Path.GetExtension(InstallerName).ToLowerInvariant() switch
    {
        ".msi" => "MSI",
        ".exe" => "EXE",
        _ when string.IsNullOrWhiteSpace(_sourcesPath) => "Not selected",
        _ when HasInstallerChoice => "No installer",
        var ext => ext.TrimStart('.').ToUpperInvariant(),
    };

    /// <summary>EXE installers need their silent switches written into the script by hand.</summary>
    public bool IsExeInstaller => InstallerType == "EXE";

    /// <summary>An installer to write arguments for: the source file, or the one chosen inside a folder or zip. A zip copied as it is has none.</summary>
    public bool HasSourceFile
    {
        get
        {
            try { return HasInstallerChoice ? _selectedInstaller.Length > 0 : !IsZipSource && File.Exists(CleanSourcePath); }
            catch { return false; }
        }
    }

    public string ProductCode => _currentMsiInfo?.IsValid == true ? _currentMsiInfo.ProductCode : "";
    public bool HasProductCode => ProductCode.Length > 0;

    public string PreviewTitle => string.IsNullOrWhiteSpace(_appName) ? "New package" : _appName.Trim();
    public string PreviewMeta =>
        $"{(string.IsNullOrWhiteSpace(_version) ? "no version" : _version.Trim())} · {_architecture} · {(_userInstall ? "User" : "System")}";

    // ── Installer insight (the Installer block of the rail) ─────────────────
    /// <summary>Silent switches written into the install command; empty keeps the script's placeholder.</summary>
    public string InstallArguments
    {
        get => _installArguments;
        set => Set(ref _installArguments, value);
    }

    public string UninstallArguments
    {
        get => _uninstallArguments;
        set => Set(ref _uninstallArguments, value);
    }

    public bool IsReadingInstaller
    {
        get => _isReadingInstaller;
        private set { if (Set(ref _isReadingInstaller, value)) RaiseInstallerState(); }
    }

    /// <summary>Why the installer could not be read; empty when it could.</summary>
    public string InstallerError
    {
        get => _installerError;
        private set { if (Set(ref _installerError, value)) RaiseInstallerState(); }
    }

    public bool HasInstallerError => _installerError.Length > 0;

    /// <summary>What the rail's Installer block shows for an EXE: the detection, or Unknown when the read failed.</summary>
    private InstallerKind? ExeKind => !IsExeInstaller || _isReadingInstaller ? null
        : _detection?.Kind ?? (HasInstallerError ? InstallerCatalog.Unknown : null);

    public bool HasExeInsight => ExeKind != null;
    public bool HasMsiInsight => !_isReadingInstaller && _currentMsiInfo != null;

    /// <summary>Anything to show in the rail's Installer block besides the reading line.</summary>
    public bool HasInstallerInsight => HasExeInsight || HasMsiInsight || (HasInstallerError && !IsExeInstaller);

    public string InstallerKindName => ExeKind?.Name ?? "";
    public bool IsUnknownInstaller => ExeKind == InstallerCatalog.Unknown;
    public bool HasDetectedInstaller => HasExeInsight && !IsUnknownInstaller;

    /// <summary>High, Medium or Low; empty for Unknown.</summary>
    public string InstallerConfidence => _detection?.Confidence?.ToString() ?? "";
    public string InstallerEvidence => _detection?.Evidence ?? "";

    public IReadOnlyList<InstallerSwitch> InstallSwitches => Switches(uninstall: false);
    public IReadOnlyList<InstallerSwitch> UninstallSwitches => Switches(uninstall: true);

    private IReadOnlyList<InstallerSwitch> Switches(bool uninstall) =>
        ExeKind?.Switches.Where(s => s.Uninstall == uninstall)
            .Select(s => InstallerCatalog.WithLogFolder(s, _psadtLogFolder)).ToList() ?? [];

    private string _psadtLogFolder = PsadtConfig.DefaultLogFolder;

    /// <summary>The template's Toolkit.LogPath, so suggested /log switches write beside PSADT's own logs.</summary>
    public string PsadtLogFolder
    {
        get => _psadtLogFolder;
        set => Set(ref _psadtLogFolder, value, [nameof(InstallSwitches), nameof(UninstallSwitches)]);
    }

    /// <summary>What the EXE's own headers say: the setup program's architecture and whether it is signed.</summary>
    public IReadOnlyList<InstallerFact> ExeFacts
    {
        get
        {
            if (ExeKind == null || _detection == null) return [];
            var facts = new List<InstallerFact>();
            if (_detection.Architecture.Length > 0) facts.Add(new("Setup program", _detection.Architecture));
            facts.Add(new("Signature", _detection.HasSignature ? "Signed (not verified)" : "Not signed"));
            return facts;
        }
    }

    public string InstallerLocation => ExeKind?.UninstallerLocation ?? "";
    public bool HasInstallerLocation => InstallerLocation.Length > 0;
    public string InstallerNote => ExeKind?.Note ?? "";
    public bool HasInstallerNote => InstallerNote.Length > 0;
    /// <summary>No documented switches: a type without a silent mode, or a type Packman doesn't recognise.</summary>
    public bool HasNoSwitches => HasExeInsight && ExeKind!.Switches.Length == 0;
    public bool HasNoKnownSwitches => HasDetectedInstaller && ExeKind!.Switches.Length == 0;

    // The identity block above the rail already shows these.
    private static readonly HashSet<string> HeaderProperties =
        ["ProductName", "ProductVersion", "Manufacturer", "ProductCode", "UpgradeCode"];

    /// <summary>Key properties not already shown in the package header.</summary>
    public IReadOnlyList<MsiInfoService.MsiProperty> MsiKeyProperties =>
        _currentMsiInfo?.KeyProperties.Where(p => !HeaderProperties.Contains(p.Name)).ToList() ?? [];
    public bool HasMsiKeyProperties => MsiKeyProperties.Count > 0;

    /// <summary>Where the MSI disagrees with the chosen architecture or install context.</summary>
    public IReadOnlyList<string> MsiWarnings => _currentMsiInfo?.Warnings(_userInstall, _architecture) ?? [];
    public bool HasMsiWarnings => HasMsiInsight && MsiWarnings.Count > 0;

    public string UpgradeCode => _currentMsiInfo?.IsValid == true ? _currentMsiInfo.UpgradeCode : "";
    public bool HasUpgradeCode => UpgradeCode.Length > 0;

    /// <summary>"PSADT v4 · Win32 · MSI"; the installer kind is left off until one is picked.</summary>
    public string PackageType => string.IsNullOrWhiteSpace(_sourcesPath) ? "PSADT v4 · Win32" : $"PSADT v4 · Win32 · {InstallerType}";
    public IReadOnlyList<MsiInfoService.MsiFeature> MsiFeatures => _currentMsiInfo?.Features ?? [];
    public bool HasMsiFeatures => MsiFeatures.Count > 0;
    public IReadOnlyList<MsiInfoService.MsiOption> MsiOptions => _currentMsiInfo?.Options ?? [];
    public bool HasMsiOptions => MsiOptions.Count > 0;
    public IReadOnlyList<string> MsiTransforms => _currentMsiInfo?.Transforms ?? [];
    public bool HasMsiTransforms => MsiTransforms.Count > 0;
    public string MsiTransformNames => string.Join(Environment.NewLine, MsiTransforms);

    public string MsiSearch
    {
        get => _msiSearch;
        set { if (Set(ref _msiSearch, value)) RaiseInstallerState(); }
    }

    /// <summary>The public properties, which a command line can set; a search looks through the whole Property table.</summary>
    public IReadOnlyList<MsiInfoService.MsiProperty> MsiProperties =>
        _currentMsiInfo == null ? []
        : string.IsNullOrWhiteSpace(_msiSearch) ? _currentMsiInfo.Properties.Where(p => p.IsPublic).ToList()
        : _currentMsiInfo.Search(_msiSearch);

    public bool HasMsiMatches => MsiProperties.Count > 0;
    public bool HasNoMsiMatches => HasMsiInsight && !HasMsiMatches;
    public string MsiCountText
    {
        get
        {
            var total = _currentMsiInfo?.Properties.Count ?? 0;
            return MsiProperties.Count == total ? $"{total} properties" : $"{MsiProperties.Count} of {total} properties";
        }
    }
    public string MsiNoMatchText => $"No properties match \"{_msiSearch.Trim()}\".";

    public RelayCommand<string> AddInstallSwitchCommand { get; }
    public RelayCommand<string> AddUninstallSwitchCommand { get; }
    public RelayCommand<string> AddMsiPropertyCommand { get; }
    /// <summary>Adds the feature to ADDLOCAL, creating ADDLOCAL when the line has none.</summary>
    public RelayCommand<string> AddMsiFeatureCommand { get; }

    /// <summary><paramref name="line"/> with <paramref name="feature"/> in its ADDLOCAL list.</summary>
    public static string AddFeature(string line, string feature)
    {
        var pieces = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var at = pieces.FindIndex(p => p.StartsWith("ADDLOCAL=", StringComparison.OrdinalIgnoreCase));
        if (at < 0) return ArgumentLine.Append(line, $"ADDLOCAL={feature}");
        var names = pieces[at]["ADDLOCAL=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (names.Contains(feature, StringComparer.Ordinal)) return line.Trim();
        names.Add(feature);
        pieces[at] = "ADDLOCAL=" + string.Join(',', names);
        return string.Join(' ', pieces);
    }

    private bool CanAddArguments => _currentPackagePath == "" && !_isGenerating;

    private void RaiseAddCanExecute()
    {
        AddInstallSwitchCommand.RaiseCanExecuteChanged();
        AddUninstallSwitchCommand.RaiseCanExecuteChanged();
        AddMsiPropertyCommand.RaiseCanExecuteChanged();
        AddMsiFeatureCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// A certain detection fills in the type's silent switches, so a plain NSIS or Inno setup needs no clicks.
    /// Switches the user already typed are kept; a less certain detection leaves the placeholders.
    /// </summary>
    private void FillRecommendedSwitches(InstallerDetection detection)
    {
        if (detection.Confidence != Confidence.High) return;
        string Recommended(bool uninstall) => string.Join(' ', detection.Kind.Switches
            .Where(s => s.Recommended && s.Uninstall == uninstall)
            .Select(s => InstallerCatalog.WithLogFolder(s, _psadtLogFolder).Text));
        if (string.IsNullOrWhiteSpace(InstallArguments)) InstallArguments = Recommended(uninstall: false);
        if (string.IsNullOrWhiteSpace(UninstallArguments)) UninstallArguments = Recommended(uninstall: true);
    }

    private void AddSwitch(string text, bool uninstall)
    {
        var last = ExeKind?.Switches.FirstOrDefault(s => s.MustBeLast && s.Uninstall == uninstall)?.Text;
        if (uninstall) UninstallArguments = ArgumentLine.Append(UninstallArguments, text, last);
        else InstallArguments = ArgumentLine.Append(InstallArguments, text, last);
    }

    private void RaiseInstallerState() => RaiseAll(
        nameof(HasInstallerError), nameof(HasExeInsight), nameof(HasMsiInsight), nameof(HasInstallerInsight),
        nameof(InstallerKindName), nameof(IsUnknownInstaller), nameof(HasDetectedInstaller),
        nameof(InstallerConfidence), nameof(InstallerEvidence), nameof(InstallSwitches), nameof(UninstallSwitches),
        nameof(InstallerLocation), nameof(HasInstallerLocation), nameof(InstallerNote), nameof(HasInstallerNote),
        nameof(HasNoSwitches), nameof(HasNoKnownSwitches), nameof(ExeFacts), nameof(MsiWarnings), nameof(HasMsiWarnings), nameof(MsiFeatures),
        nameof(HasMsiFeatures), nameof(MsiOptions), nameof(HasMsiOptions), nameof(MsiKeyProperties), nameof(HasMsiKeyProperties),
        nameof(UpgradeCode), nameof(HasUpgradeCode),nameof(MsiTransforms), nameof(HasMsiTransforms),
        nameof(MsiTransformNames), nameof(MsiProperties), nameof(HasMsiMatches), nameof(HasNoMsiMatches),
        nameof(MsiCountText), nameof(MsiNoMatchText));

    /// <summary>The source last read by <see cref="LoadSource"/>; empty after a reset.</summary>
    public string LoadedSourcePath { get; private set; } = "";

    /// <summary>Takes an installer file, a folder or a zip, and reads the installer it names or holds.</summary>
    public void LoadSource(string path)
    {
        SourcesPath = path;
        LoadedSourcePath = path;
        Set(ref _isFolderSource, Directory.Exists(path), nameof(IsFolderSource));
        var problem = "";
        try
        {
            _sourceInstallers = !HasInstallerChoice ? []
                : IsZipSource ? ZipSource.Installers(path) : Helpers.SourceInstallers.InFolder(path);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _sourceInstallers = [];
            problem = $"Couldn't look inside this source: {ex.Message}";
        }
        // The list is swapped with nothing chosen and the choice follows: a ComboBox drops a selection
        // that arrives while its items change. A pick made for this source survives an Unpack toggle.
        _selectedInstaller = "";
        RaiseAll(nameof(IsZipSource), nameof(HasInstallerChoice), nameof(SourceInstallers), nameof(SelectedInstaller),
            nameof(HasNoSourceInstallers));
        _selectedInstaller = _sourceInstallers.Contains(_pickedInstaller) ? _pickedInstaller : _sourceInstallers.FirstOrDefault() ?? "";
        RaiseAll(nameof(SelectedInstaller));
        ReadSelectedInstaller();
        if (problem.Length > 0) InstallerError = problem;
    }

    private void ClearSource()
    {
        SourcesPath = "";
        LoadedSourcePath = "";
        ClearAutoFilled();
        ExtractedIconPath = "";
    }

    private void ReadSelectedInstaller()
    {
        ResetInstaller();
        ClearAutoFilled();
        ExtractedIconPath = "";
        InstallerRead = Task.CompletedTask;
        var source = CleanSourcePath;
        if (!HasInstallerChoice)
            InstallerRead = ReadInstaller(source);
        else if (_selectedInstaller.Length == 0)
            Fill(ref _appName, MetadataExtractor.ExtractNameFromFilename(source), nameof(AppName), nameof(PreviewTitle));
        else if (IsZipSource)
            InstallerRead = ReadZipInstallerAsync(source, _selectedInstaller);
        else
            InstallerRead = ReadInstaller(Path.Combine(source, _selectedInstaller));
    }

    // An installer inside a zip is read from a temp copy, which is removed once its details are in.
    private async Task ReadZipInstallerAsync(string zipPath, string entry)
    {
        var sequence = _readSequence;
        IsReadingInstaller = true;
        string? copy = null;
        try
        {
            copy = await Task.Run(() => ZipSource.ExtractToTemp(zipPath, entry));
            if (sequence == _readSequence) await ReadInstaller(copy);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (sequence != _readSequence) return;
            InstallerError = $"Couldn't read the installer inside this zip: {ex.Message}";
            IsReadingInstaller = false;
        }
        finally
        {
            try { if (copy != null) Directory.Delete(Path.GetDirectoryName(copy)!, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Debug.WriteLine($"Temp copy not removed: {ex.Message}"); }
        }
    }

    /// <summary>Fills the details from the file now; the returned task completes when its installer insight is in.</summary>
    private Task ReadInstaller(string filePath)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();

        if (ext == ".exe")
        {
            var (name, company, ver) = MetadataExtractor.ExtractExeMetadata(filePath);
            Fill(ref _appName, name, nameof(AppName), nameof(PreviewTitle));
            Fill(ref _manufacturer, company, nameof(Manufacturer));
            Fill(ref _version, ver, nameof(Version), nameof(PreviewMeta));
        }

        var read = ext is ".msi" or ".exe" ? ReadInstallerAsync(filePath, msi: ext == ".msi") : Task.CompletedTask;

        if (ext != ".msi")
            Fill(ref _appName, MetadataExtractor.ExtractNameFromFilename(filePath), nameof(AppName), nameof(PreviewTitle));

        ExtractedIconPath = IconExtractor.ExtractIconToTemp(filePath) ?? "";
        return read;
    }

    /// <summary>Completes once the last picked file's installer insight is applied; completed when idle.</summary>
    public Task InstallerRead { get; private set; } = Task.CompletedTask;

    private async Task ReadInstallerAsync(string path, bool msi)
    {
        var sequence = _readSequence;
        IsReadingInstaller = true;
        try
        {
            if (msi)
            {
                var info = await MsiInfoService.ExtractMsiInfoAsync(path);
                if (sequence != _readSequence) return;
                if (info.IsValid)
                {
                    CurrentMsiInfo = info;
                    Fill(ref _appName, MetadataExtractor.StripVersion(info.ProductName, info.ProductVersion),
                        nameof(AppName), nameof(PreviewTitle));
                    Fill(ref _manufacturer, MetadataExtractor.CleanCompanyName(info.Manufacturer), nameof(Manufacturer));
                    Fill(ref _version, info.ProductVersion, nameof(Version), nameof(PreviewMeta));
                }
                else
                {
                    InstallerError = "Couldn't read this MSI's Property table. It may be damaged or locked.";
                }
                Fill(ref _appName, MetadataExtractor.ExtractNameFromFilename(path), nameof(AppName), nameof(PreviewTitle));
            }
            else
            {
                var detection = await Task.Run(() => InstallerDetector.Detect(path));
                if (sequence != _readSequence) return;
                _detection = detection;
                FillRecommendedSwitches(detection);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (sequence != _readSequence) return;
            InstallerError = $"Couldn't read this file as a Windows installer: {ex.Message}";
        }
        finally
        {
            if (sequence == _readSequence) IsReadingInstaller = false;
        }
    }

    // ── Catalog recipe ─────────────────────────────────────────────────────
    private CatalogRecipe? _recipe;
    private CatalogInstaller? _recipeInstaller;
    private string _recipeSource = "";

    /// <summary>The Catalog recipe behind the current source; gone as soon as another source is chosen.</summary>
    public CatalogRecipe? Recipe => IsRecipeSource ? _recipe : null;
    public CatalogInstaller? RecipeInstaller => IsRecipeSource ? _recipeInstaller : null;
    private bool IsRecipeSource => _recipe != null && _recipeSource.Equals(CleanSourcePath, StringComparison.OrdinalIgnoreCase);

    public bool HasRecipe => Recipe != null;
    public string RecipeSummary => Recipe is not { } recipe ? "" :
        $"From the Catalog: {recipe.Name} {recipe.Version} ({CatalogTier.Label(recipe.Tier).ToLowerInvariant()}). " +
        (recipe.CloseProcesses.Count > 0 ? $"Asks users to close {string.Join(", ", recipe.CloseProcesses.Select(p => p.Name))}. " : "") +
        "Its values are documented, not tested: run a remote test before you publish.";

    private void RaiseRecipe() => RaiseAll(nameof(Recipe), nameof(RecipeInstaller), nameof(HasRecipe), nameof(RecipeSummary));

    /// <summary>
    /// Loads a Catalog download as the source and fills in what its recipe knows. The installer's own
    /// details are read first; the recipe fills the blanks and supplies the switches.
    /// </summary>
    public async Task ApplyRecipeAsync(CatalogRecipe recipe, CatalogInstaller installer, string file)
    {
        Architecture = installer.Architecture;
        UserInstall = installer.IsUserScope;
        LoadSource(file);
        if (installer.FileInArchive.Length > 0)
        {
            var inner = installer.FileInArchive.Replace('/', '\\');
            var match = SourceInstallers.FirstOrDefault(s => s.Replace('/', '\\').Equals(inner, StringComparison.OrdinalIgnoreCase));
            if (match != null) SelectedInstaller = match;
        }
        await InstallerRead;

        Fill(ref _appName, recipe.Name, nameof(AppName), nameof(PreviewTitle));
        Fill(ref _manufacturer, recipe.Publisher, nameof(Manufacturer));
        Fill(ref _version, recipe.Version, nameof(Version), nameof(PreviewMeta));
        if (!string.IsNullOrWhiteSpace(installer.Install.Arguments)) InstallArguments = installer.Install.Arguments.Trim();
        if (installer.Uninstall.Method == "uninstallString") UninstallArguments = installer.Uninstall.Arguments.Trim();

        _recipe = recipe;
        _recipeInstaller = installer;
        _recipeSource = CleanSourcePath;
        RaiseRecipe();
    }

    public ApplicationInfo BuildApplicationInfo()
    {
        var installContext = UserInstall ? "User" : "System";
        var info = new ApplicationInfo
        {
            Name = AppName.Trim(),
            Manufacturer = string.IsNullOrWhiteSpace(Manufacturer) ? "Unknown" : Manufacturer.Trim(),
            Version = string.IsNullOrWhiteSpace(Version) ? "1.0.0" : Version.Trim(),
            // Explorer's "Copy as path" wraps the path in quotes.
            SourcesPath = CleanSourcePath,
            UnpackSource = IsZipSource && UnpackSource,
            InstallerFile = HasInstallerChoice ? _selectedInstaller : "",
            ExtraSources = ExtraSources.ToList(),
            InstallContext = installContext,
            Architecture = string.IsNullOrWhiteSpace(Architecture) ? "x64" : Architecture.Trim(),
            Author = ScriptAuthor.Trim(),
            InstallArguments = InstallArguments.Trim(),
            UninstallArguments = UninstallArguments.Trim()
        };

        if (Recipe is { } recipe)
        {
            info.CloseProcesses = recipe.CloseProcesses.Where(p => !string.IsNullOrWhiteSpace(p.Name)).ToList();
            if (RecipeInstaller is { Uninstall.Method: "uninstallString" } installer) info.UninstallKey = installer.Uninstall.Key.Trim();
        }

        if (CurrentMsiInfo?.IsValid == true)
        {
            info.MsiProductCode = CurrentMsiInfo.ProductCode;
            info.MsiProductVersion = CurrentMsiInfo.ProductVersion;
            info.MsiUpgradeCode = CurrentMsiInfo.UpgradeCode;
        }

        return info;
    }

    public bool Validate()
    {
        if (string.IsNullOrWhiteSpace(AppName))
        {
            StatusText = "Application Name is required.";
            return false;
        }
        return true;
    }

    /// <summary>
    /// Path of an existing package for this app and version, or null. Lets the caller
    /// offer to replace it rather than fail.
    /// </summary>
    public string? FindExistingPackage(AppSettings settings)
    {
        var outputPath = settings.NetworkPaths.IntuneApplications;
        var templatePath = settings.NetworkPaths.PSADTTemplateInUse;
        if (string.IsNullOrWhiteSpace(outputPath))
            return null;
        if (string.IsNullOrWhiteSpace(AppName))
            return null;

        var check = new PSADTGenerator(outputPath, templatePath, settings.PackageLayout).ValidatePackageCreation(BuildApplicationInfo());
        return check.PackageExists ? check.ExistingPath : null;
    }

    private IReadOnlyList<string> _packageWarnings = [];

    /// <summary>What the build could not write into the script or the package; shown on the Package step until the next build.</summary>
    public IReadOnlyList<string> PackageWarnings
    {
        get => _packageWarnings;
        private set => Set(ref _packageWarnings, value, [nameof(HasPackageWarnings)]);
    }

    public bool HasPackageWarnings => _packageWarnings.Count > 0;

    public async Task<string?> GenerateAsync(AppSettings settings, bool overwriteExisting = false)
    {
        WasCancelled = false;
        if (!Validate()) return null;

        IsGenerating = true;
        PackageWarnings = [];
        StatusText = "Copying the PSADT template and source files…";
        ActivityLog.Shared.Section($"Creating package {AppName} {Version}");
        _cts = new CancellationTokenSource();

        try
        {
            var outputPath = settings.NetworkPaths.IntuneApplications;
            var templatePath = settings.NetworkPaths.PSADTTemplateInUse;

            if (string.IsNullOrWhiteSpace(outputPath))
            {
                StatusText = "Set the Intune applications path in Settings first.";
                ActivityLog.Shared.Error(StatusText);
                return null;
            }

            // Asked up front: a denied copy halfway through only says "Access to the path is denied".
            if (Directory.Exists(outputPath) && await Task.Run(() => SetupChecks.WriteProblem(outputPath)) is { } denied)
            {
                StatusText = $"Packman cannot create folders and files in {outputPath}: {denied} " +
                             "Ask for Modify rights on that folder, or set another packages folder in Settings.";
                ActivityLog.Shared.Error(StatusText);
                return null;
            }

            var appInfo = BuildApplicationInfo();

            var generator = new PSADTGenerator(outputPath, templatePath, settings.PackageLayout);
            var result = await generator.CreatePackageAsync(appInfo, overwriteExisting, _cts.Token);
            var packagePath = result.PackagePath;

            var warnings = result.Warnings.ToList();
            if (IconExtractor.CopyIconToPackage(ExtractedIconPath, packagePath, appInfo.Name) is { } iconProblem)
            {
                warnings.Add(iconProblem);
                ActivityLog.Shared.Warning(iconProblem);
            }

            CurrentPackagePath = packagePath;
            PackageWarnings = warnings;
            StatusText = warnings.Count == 0
                ? $"Package created · {DateTime.Now:HH:mm:ss}"
                : $"Package created · {DateTime.Now:HH:mm:ss} · needs attention";
            ActivityLog.Shared.Success($"Package created: {packagePath}");
            Debug.WriteLine($"Package created: {packagePath}");
            return packagePath;
        }
        catch (OperationCanceledException)
        {
            WasCancelled = true;
            StatusText = "Generation cancelled. No half-built package was left on the share.";
            ActivityLog.Shared.Warning(StatusText);
            return null;
        }
        catch (Exception ex)
        {
            StatusText = ex is UnauthorizedAccessException
                ? $"Error: {ex.Message} Check that you have Modify rights on the packages folder and on this application's folder in it."
                : $"Error: {ex.Message}";
            ActivityLog.Shared.Error(StatusText);
            Debug.WriteLine($"Package generation failed: {ex}");
            return null;
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            IsGenerating = false;
        }
    }

    public void Reset()
    {
        SourcesPath = "";
        LoadedSourcePath = "";
        ExtraSources.Clear();
        Set(ref _unpackSource, true, nameof(UnpackSource));
        Set(ref _isFolderSource, false, nameof(IsFolderSource));
        AppName = "";
        Manufacturer = "";
        Version = "";
        ExtractedIconPath = "";
        UserInstall = false;
        Architecture = "x64";
        ScriptAuthor = "";
        CurrentMsiInfo = null;
        CurrentPackagePath = "";
        PackageWarnings = [];
        StatusText = "";
        InstallArguments = "";
        UninstallArguments = "";
        _autoFilled.Clear();
        _recipe = null;
        _recipeInstaller = null;
        _recipeSource = "";
        RaiseRecipe();
    }
}
