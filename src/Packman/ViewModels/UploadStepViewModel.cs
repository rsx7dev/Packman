using Packman.Helpers;
using Packman.Models;
using Packman.Services;
using System.Collections.ObjectModel;
using System.IO;

namespace Packman.ViewModels;

/// <summary>
/// The wizard's Upload and Review steps: detection, requirements, return codes and groups
/// for the package Create/Upgrade produced, then the publish itself.
/// </summary>
public class UploadStepViewModel : PublishFormViewModel
{
    private readonly CreatePackageViewModel _create;

    private string _appSummaryName = "";
    private string _appSummaryDetail = "";
    private string _detectionSummary = "";
    private string _statusText = "";

    private string _selectedDetectionMethod = DetectionMethod.FileExists;
    private string _detectionPath = "";
    private string _detectionName = "";
    private string _detectionValue = "";
    private string _selectedRegistryHive = RegistryHiveNames.LocalMachine;
    private string _registryKeyPath = "";
    private string _registryValueName = "";
    private string _detectionProductCode = "";

    private string _defaultsAppliedFor = "";
    private string _groupsSeededFor = "";

    /// <summary>In-flight group seeding. Awaited before publishing.</summary>
    private Task? _seeding;

    private string _reviewName = "";
    private string _reviewVendor = "";
    private string _reviewVersion = "";
    private string _reviewAuthor = "";
    private string _reviewArchitecture = "";
    private string _reviewContext = "";
    private string _reviewPackageType = "";
    private string _reviewSize = "";

    private static readonly string[] DetectionDependents =
    [
        nameof(IsFileDetection), nameof(IsFileVersionDetection), nameof(IsRegistryDetection),
        nameof(IsRegistryValueDetection), nameof(IsScriptDetection), nameof(RegistryValueLabel),
        nameof(IsMsiDetection), nameof(HasNoMsiProductCode),
        nameof(DetectionKind), nameof(SelectedFileCheck), nameof(SelectedRegistryCheck),
        nameof(IsFileDateDetection), nameof(IsFileCompareDetection), nameof(CanCheckLocally), nameof(CanUseLocalFound),
    ];

    public UploadStepViewModel(CreatePackageViewModel create, SettingsService settingsService, IntuneAuthService auth)
        : base(settingsService, auth)
    {
        _create = create;

        GroupPicker.SelectedGroups.CollectionChanged += (_, _) =>
            RaiseAll(nameof(AssignmentCount), nameof(HasAssignment), nameof(AssignmentState), nameof(AssignmentDetail), nameof(AssignmentKind));
        Auth.StateChanged += RaiseReadiness;
        // A message from the last Publish click goes once the field it was about changes.
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ConfigurationProblem) && _statusFromCheck && StatusText != ConfigurationProblem)
            {
                _statusFromCheck = false;
                StatusText = "";
            }
        };
        Auth.StateChanged += OnSignInChanged;
        Supersedence = new SupersedencePickerViewModel(OwnAppId);
        Supersedence.Changed += () =>
        {
            RaiseAll(nameof(HasSupersedence), nameof(SupersedenceRailText), nameof(SupersedenceSummary));
            // Something to supersede (a suggestion taken, an upgrade) is worth seeing.
            if (HasSupersedence) ShowSupersedence = true;
        };

        // The overlay's status line doubles as this step's status line.
        Publish.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PublishRunViewModel.StatusText))
                StatusText = Publish.StatusText;
        };
    }

    public string AppSummaryName { get => _appSummaryName; private set => Set(ref _appSummaryName, value); }
    public string AppSummaryDetail { get => _appSummaryDetail; private set => Set(ref _appSummaryDetail, value); }
    public string DetectionSummary { get => _detectionSummary; private set => Set(ref _detectionSummary, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    /// <summary>StatusText holds a Configure problem found when Publish was clicked.</summary>
    private bool _statusFromCheck;

    private void ShowCheckProblem(string problem)
    {
        StatusText = problem;
        _statusFromCheck = true;
    }

    // ── Readiness, for the rail beside Configure and Review ─────────────
    public bool DetectionReady => DescribeDetectionProblem() == null;
    public string DetectionState => DetectionReady ? "Ready" : "Incomplete";
    public string DetectionIssue => DescribeDetectionProblem() ?? "";

    /// <summary>What the Detection line says about the chosen method, e.g. "MSI product code".</summary>
    public string DetectionMethodLabel => SelectedDetectionMethod;

    public int AssignmentCount => GroupPicker.SelectedGroups.Count;
    public bool HasAssignment => AssignmentCount > 0 || Settings.GroupAssignment.CreateGroupPerPackage;
    public string AssignmentState => AssignmentCount switch
    {
        0 when Settings.GroupAssignment.CreateGroupPerPackage => "Per-package group",
        0 => "Unassigned",
        1 => "1 group",
        var n => $"{n} groups",
    };
    public string AssignmentDetail => AssignmentOptionsProblem is { Length: > 0 } timing ? timing
        : HasAssignment ? "" : "Publishes without an assignment. Add a group to deploy it.";

    /// <summary>ok, info (no group) or warn (the typed times can't be used).</summary>
    public string AssignmentKind => AssignmentOptionsProblem.Length > 0 ? "warn" : HasAssignment ? "ok" : "info";

    /// <summary>
    /// The first thing on Configure that stops a publish, or null. Review shows it beside a disabled
    /// Publish, so a bad rule or date is caught before the click, not after.
    /// </summary>
    public string? ConfigurationProblem =>
        DescribeDetectionProblem()
        ?? (AssignmentOptionsProblem is { Length: > 0 } timing ? timing : null)
        ?? (ReturnCodes.FirstOrDefault(r => r.ToInfo() == null) is { } code ? $"Return code '{code.Code}' is not a number." : null);

    /// <summary>The Supersedes field: the existing apps this one supersedes, chosen by the owner.</summary>
    public SupersedencePickerViewModel Supersedence { get; }
    public bool HasSupersedence => Supersedence.HasSelection;
    public string SupersedenceRailText => string.Join(Environment.NewLine, Supersedence.Selected.Select(s => s.Summary));

    /// <summary>The Intune app this package is already linked to, which it can't supersede.</summary>
    private string OwnAppId() =>
        string.IsNullOrEmpty(_create.CurrentPackagePath) ? "" : PackageMarker.Read(_create.CurrentPackagePath)?.AppId ?? "";

    // ── Detection method ───────────────────────────────────────────────
    public List<string> DetectionMethods { get; } = DetectionMethod.Wizard;
    public IReadOnlyList<string> RegistryHives { get; } = RegistryHiveNames.All;

    public string SelectedDetectionMethod
    {
        get => _selectedDetectionMethod;
        set
        {
            if (!Set(ref _selectedDetectionMethod, value)) return;
            if (DetectionMethod.KindOf(value) == DetectionMethod.KindFile) _lastFileMethod = value;
            if (DetectionMethod.KindOf(value) == DetectionMethod.KindRegistry) _lastRegistryMethod = value;
            ClearLocalCheck();
            if (IsMsiDetection && string.IsNullOrWhiteSpace(_detectionProductCode))
            {
                // Read the product code off the staged MSI.
                _detectionProductCode = FindMsiProductCode();
                OnPropertyChanged(nameof(DetectionProductCode));
            }
            RaiseAll(DetectionDependents);
            RefreshDetectionSummary();
        }
    }

    public bool IsFileDetection => DetectionMethod.KindOf(_selectedDetectionMethod) == DetectionMethod.KindFile;
    public bool IsFileVersionDetection => _selectedDetectionMethod == DetectionMethod.FileVersion;
    public bool IsRegistryDetection => _selectedDetectionMethod is DetectionMethod.RegistryKey or DetectionMethod.RegistryValue;
    public bool IsRegistryValueDetection => _selectedDetectionMethod == DetectionMethod.RegistryValue;
    public bool IsScriptDetection => _selectedDetectionMethod == DetectionMethod.Script;

    /// <summary>The value name is optional for "key exists" and required for a comparison.</summary>
    public string RegistryValueLabel => IsRegistryValueDetection ? "Value name" : "Value name (optional)";

    // ── Registry value comparison ──
    public IReadOnlyList<RegistryComparison> RegistryComparisons => RegistryComparison.All;

    private RegistryComparison _registryComparison = RegistryComparison.All[0];
    public RegistryComparison SelectedRegistryComparison
    {
        get => _registryComparison;
        set
        {
            if (value == null || !Set(ref _registryComparison, value)) return;
            OnPropertyChanged(nameof(RegistryOperators));
            // Text compares for equality only; keep the operator one of those.
            if (!RegistryOperators.Contains(_registryOperator))
                SelectedRegistryOperator = RegistryOperators[0];
            RefreshDetectionSummary();
        }
    }

    public IReadOnlyList<DetectionOperator> RegistryOperators =>
        _registryComparison.GraphType == "string" ? DetectionOperator.ForText : DetectionOperator.All;

    private DetectionOperator _registryOperator = DetectionOperator.All[2];
    public DetectionOperator SelectedRegistryOperator
    {
        get => _registryOperator;
        set { if (value != null && Set(ref _registryOperator, value)) RefreshDetectionSummary(); }
    }

    private string _registryCompareValue = "";
    public string RegistryCompareValue
    {
        get => _registryCompareValue;
        set { if (Set(ref _registryCompareValue, value)) RefreshDetectionSummary(); }
    }

    // ── Method families: File, Registry, MSI and Script, each with its own checks ──
    public sealed record DetectionChoice(string Label, string Method)
    {
        public override string ToString() => Label;
    }

    public IReadOnlyList<DetectionChoice> FileChecks { get; } =
    [
        new("Exists", DetectionMethod.FileExists),
        new("Version", DetectionMethod.FileVersion),
        new("Date modified", DetectionMethod.FileModified),
        new("Date created", DetectionMethod.FileCreated),
    ];

    public IReadOnlyList<DetectionChoice> RegistryChecks { get; } =
    [
        new("Key or value exists", DetectionMethod.RegistryKey),
        new("Compare a value", DetectionMethod.RegistryValue),
    ];

    private string _lastFileMethod = DetectionMethod.FileVersion;
    private string _lastRegistryMethod = DetectionMethod.RegistryValue;

    /// <summary>File, Registry, MSI or Script: the tab above the rule. Switching back returns to the last check used there.</summary>
    public string DetectionKind
    {
        get => DetectionMethod.KindOf(_selectedDetectionMethod);
        set
        {
            if (value == null || value == DetectionKind) return;
            SelectedDetectionMethod = value switch
            {
                DetectionMethod.KindFile => _lastFileMethod,
                DetectionMethod.KindRegistry => _lastRegistryMethod,
                DetectionMethod.KindMsi => DetectionMethod.MsiProductCode,
                _ => DetectionMethod.Script,
            };
        }
    }

    public DetectionChoice? SelectedFileCheck
    {
        get => FileChecks.FirstOrDefault(c => c.Method == _selectedDetectionMethod);
        set { if (value != null) SelectedDetectionMethod = value.Method; }
    }

    public DetectionChoice? SelectedRegistryCheck
    {
        get => RegistryChecks.FirstOrDefault(c => c.Method == _selectedDetectionMethod);
        set { if (value != null) SelectedDetectionMethod = value.Method; }
    }

    // ── File version and date comparisons ──
    public IReadOnlyList<DetectionOperator> FileOperators => DetectionOperator.All;

    private DetectionOperator _fileOperator = DetectionOperator.All[2];
    /// <summary>How the file's version or date compares; at least / on or after by default.</summary>
    public DetectionOperator SelectedFileOperator
    {
        get => _fileOperator;
        set { if (value != null && Set(ref _fileOperator, value)) RefreshDetectionSummary(); }
    }

    public bool IsFileDateDetection => _selectedDetectionMethod is DetectionMethod.FileModified or DetectionMethod.FileCreated;
    public bool IsFileCompareDetection => IsFileVersionDetection || IsFileDateDetection;

    private string _detectionDate = "";
    /// <summary>The date and time a modified or created date is compared with, yyyy-MM-dd HH:mm, in the chosen time zone.</summary>
    public string DetectionDate
    {
        get => _detectionDate;
        set { if (Set(ref _detectionDate, value)) RefreshDetectionSummary(); }
    }

    public IReadOnlyList<DetectionTimeZone> DetectionTimeZones => DetectionTimeZone.All;

    private DetectionTimeZone _detectionTimeZone = DetectionTimeZone.Local;
    /// <summary>The zone the date is typed in. The rule itself is sent as UTC.</summary>
    public DetectionTimeZone SelectedDetectionTimeZone
    {
        get => _detectionTimeZone;
        set
        {
            if (value == null || !Set(ref _detectionTimeZone, value)) return;
            ClearLocalCheck();
            RefreshDetectionSummary();
        }
    }

    // The typed date as UTC; null while it is blank, unreadable, or a time the zone skips.
    private DateTime? DetectionDateUtc() =>
        AssignmentOptions.TryParseTime(DetectionDate, out var at) && at != null && _detectionTimeZone.TryToUtc(at.Value, out var utc) ? utc : null;

    private string DetectionDateText()
    {
        AssignmentOptions.TryParseTime(DetectionDate, out var at);
        return _detectionTimeZone.Describe(at!.Value);
    }

    /// <summary>
    /// The rule as a sentence: "Installed when …\notepad++.exe has version at least 8.7.1."
    /// Empty while the fields can't make a rule; the problem says why instead.
    /// </summary>
    public string DetectionSentence
    {
        get
        {
            if (DescribeDetectionProblem() != null) return "";
            string File() => System.IO.Path.Combine(DetectionPath.Trim(), DetectionName.Trim());
            string Key() => RegistryHiveNames.Combine(SelectedRegistryHive, RegistryKeyPath);
            return _selectedDetectionMethod switch
            {
                DetectionMethod.FileExists => $"Installed when {File()} exists.",
                DetectionMethod.FileVersion => $"Installed when {File()} has version {_fileOperator.Phrase} {DetectionValue.Trim()}.",
                DetectionMethod.FileModified => $"Installed when {File()} was last modified {_fileOperator.DatePhrase} {DetectionDateText()}.",
                DetectionMethod.FileCreated => $"Installed when {File()} was created {_fileOperator.DatePhrase} {DetectionDateText()}.",
                DetectionMethod.RegistryKey => Blank(RegistryValueName)
                    ? $"Installed when the key {Key()} exists."
                    : $"Installed when {Key()} has a value named {RegistryValueName.Trim()}.",
                DetectionMethod.RegistryValue => _registryComparison.GraphType == "string"
                    ? $"Installed when {RegistryValueName.Trim()} under {Key()} is {(_registryOperator.GraphValue == "notEqual" ? "not " : "")}\"{RegistryCompareValue.Trim()}\" (any case)."
                    : $"Installed when {RegistryValueName.Trim()} under {Key()}, read as a {_registryComparison.Label.ToLowerInvariant()}, is {_registryOperator.Phrase} {RegistryCompareValue.Trim()}.",
                DetectionMethod.MsiProductCode => $"Installed when Windows Installer lists product {DetectionInput.NormalizeProductCode(DetectionProductCode)}.",
                DetectionMethod.Script => "Installed when the script exits 0 and writes something to standard output.",
                _ => "",
            };
        }
    }

    // ── Check the rule on this computer ──
    private string _localCheckText = "";
    private string _localCheckKind = "";
    private string _localFound = "";

    /// <summary>What running the rule here found, e.g. "Matches on this computer. Its version here is 8.7.1.0."</summary>
    public string LocalCheckText { get => _localCheckText; private set => Set(ref _localCheckText, value); }

    /// <summary>ok (matches), warn (does not), info (could not tell); empty before a check.</summary>
    public string LocalCheckKind { get => _localCheckKind; private set => Set(ref _localCheckKind, value); }

    public bool CanCheckLocally => !IsScriptDetection;

    /// <summary>The value read here, offered as the value to compare with.</summary>
    public string LocalFound { get => _localFound; private set => Set(ref _localFound, value, [nameof(CanUseLocalFound), nameof(UseLocalFoundLabel)]); }
    public bool CanUseLocalFound => LocalFound.Length > 0 && (IsFileCompareDetection || IsRegistryValueDetection);
    public string UseLocalFoundLabel => $"Use {LocalFound}";

    public RelayCommand CheckLocallyCommand => _checkLocally ??= new RelayCommand(CheckLocally);
    private RelayCommand? _checkLocally;
    public RelayCommand UseLocalFoundCommand => _useLocalFound ??= new RelayCommand(UseLocalFound);
    private RelayCommand? _useLocalFound;

    private void CheckLocally()
    {
        LocalFound = "";
        var rule = BuildSelectedDetectionRule();
        if (rule == null)
        {
            // A missing value is fine for a look: read what is there to fill it in.
            rule = BuildProbeRule();
            if (rule == null)
            {
                LocalCheckKind = "info";
                LocalCheckText = DescribeDetectionProblem() ?? "Fill in the rule first.";
                return;
            }
        }
        var result = DetectionLocalCheck.Evaluate(rule);
        // The file's date comes back as UTC; offer it in the zone the date is typed in.
        LocalFound = IsFileDateDetection && AssignmentOptions.TryParseTime(result.Found, out var found) && found != null
            ? _detectionTimeZone.FromUtc(found.Value).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)
            : result.Found;
        LocalCheckKind = result.Matches switch { true => "ok", false => "warn", _ => "info" };
        LocalCheckText = result.Matches switch
        {
            true => $"Matches on this computer. {result.Message}",
            false => $"Does not match on this computer. {result.Message}",
            _ => result.Message,
        };
    }

    /// <summary>The rule without its compare value, to read the current value off this computer.</summary>
    private DetectionRule? BuildProbeRule()
    {
        var is32 = string.Equals(_create.Architecture, "x86", StringComparison.OrdinalIgnoreCase);
        if (IsFileCompareDetection && !Blank(DetectionPath) && !Blank(DetectionName))
            return new DetectionRule
            {
                Type = DetectionRuleType.File, Path = DetectionPath.Trim(), FileOrFolderName = DetectionName.Trim(),
                DetectionType = IsFileVersionDetection ? "version" : _selectedDetectionMethod == DetectionMethod.FileCreated ? "createdDate" : "modifiedDate",
                Operator = _fileOperator.GraphValue, DetectionValue = "", Check32BitOn64System = is32,
            };
        if (IsRegistryValueDetection && !Blank(RegistryKeyPath) && !Blank(RegistryValueName))
            return new DetectionRule
            {
                Type = DetectionRuleType.Registry, Path = RegistryHiveNames.Combine(SelectedRegistryHive, RegistryKeyPath),
                FileOrFolderName = RegistryValueName.Trim(), DetectionType = _registryComparison.GraphType,
                Operator = _registryOperator.GraphValue, DetectionValue = "", Check32BitOn64System = is32,
            };
        return null;
    }

    private void UseLocalFound()
    {
        if (!CanUseLocalFound) return;
        if (IsFileVersionDetection) DetectionValue = LocalFound;
        else if (IsFileDateDetection) DetectionDate = LocalFound;
        else if (IsRegistryValueDetection) RegistryCompareValue = LocalFound;
        CheckLocally();
    }

    private void ClearLocalCheck()
    {
        LocalCheckText = "";
        LocalCheckKind = "";
        LocalFound = "";
    }

    // ── PowerShell detection script ──
    private string _scriptPath = "";
    private byte[]? _scriptBytes;
    private string _scriptReadError = "";

    /// <summary>The .ps1 Intune runs to detect the app. Read when chosen, so typing elsewhere never touches the share.</summary>
    public string ScriptPath
    {
        get => _scriptPath;
        set
        {
            if (!Set(ref _scriptPath, value)) return;
            ReadScript();
            RefreshDetectionSummary();
        }
    }

    private bool _scriptRunAs32Bit;
    public bool ScriptRunAs32Bit { get => _scriptRunAs32Bit; set { if (Set(ref _scriptRunAs32Bit, value)) RefreshDetectionSummary(); } }

    private bool _scriptEnforceSignature;
    public bool ScriptEnforceSignature { get => _scriptEnforceSignature; set { if (Set(ref _scriptEnforceSignature, value)) RefreshDetectionSummary(); } }

    /// <summary>Intune refuses detection scripts much over this size.</summary>
    internal const int MaxScriptBytes = 200 * 1024;

    private void ReadScript()
    {
        _scriptBytes = null;
        _scriptReadError = "";
        var path = _scriptPath.Trim().Trim('"');
        if (path.Length == 0) return;
        try
        {
            if (!path.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) { _scriptReadError = "Choose a PowerShell script (.ps1)."; return; }
            if (!File.Exists(path)) { _scriptReadError = "The detection script was not found."; return; }
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0) _scriptReadError = "The detection script is empty.";
            else if (bytes.Length > MaxScriptBytes) _scriptReadError = "The detection script is larger than Intune accepts (200 KB).";
            else _scriptBytes = bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _scriptReadError = $"The detection script could not be read: {ex.Message}";
        }
    }
    public bool IsMsiDetection => _selectedDetectionMethod == DetectionMethod.MsiProductCode;

    /// <summary>MSI detection selected but no product code was found.</summary>
    public bool HasNoMsiProductCode => IsMsiDetection && string.IsNullOrWhiteSpace(_detectionProductCode);

    public string DetectionPath
    {
        get => _detectionPath;
        set { if (Set(ref _detectionPath, value)) RefreshDetectionSummary(); }
    }

    public string DetectionName
    {
        get => _detectionName;
        set { if (Set(ref _detectionName, value)) RefreshDetectionSummary(); }
    }

    public string DetectionValue
    {
        get => _detectionValue;
        set { if (Set(ref _detectionValue, value)) RefreshDetectionSummary(); }
    }

    public string SelectedRegistryHive
    {
        get => _selectedRegistryHive;
        set { if (Set(ref _selectedRegistryHive, value)) RefreshDetectionSummary(); }
    }

    public string RegistryKeyPath
    {
        get => _registryKeyPath;
        set { if (Set(ref _registryKeyPath, value)) RefreshDetectionSummary(); }
    }

    public string RegistryValueName
    {
        get => _registryValueName;
        set { if (Set(ref _registryValueName, value)) RefreshDetectionSummary(); }
    }

    public string DetectionProductCode
    {
        get => _detectionProductCode;
        set
        {
            if (!Set(ref _detectionProductCode, value)) return;
            OnPropertyChanged(nameof(HasNoMsiProductCode));
            RefreshDetectionSummary();
        }
    }

    /// <summary>
    /// The wizard has a different package, even if it sits at the same path: the next visit
    /// to Configure seeds defaults, detection and groups again, and the last result goes.
    /// </summary>
    public void ForgetPackage()
    {
        _defaultsAppliedFor = "";
        _groupsSeededFor = "";
        StatusText = "";
    }

    /// <summary>Settings were saved: locked requirements and return codes follow them.</summary>
    public void SettingsChanged()
    {
        if (!OverrideRequirements) ApplyIntuneDefaults();
        RaiseAll(nameof(InstallSummaryText));
    }

    // ── Assignment groups ──────────────────────────────────────────────
    /// <summary>Seeded from Settings, then editable for this package.</summary>
    public GroupPickerViewModel GroupPicker { get; } = new();

    // ── App information (description, owner, developer, notes, categories) ──
    private string _description = "";
    /// <summary>Shown to users in Company Portal. Left blank, the name in Intune is used, as before.</summary>
    public string ReviewDescription => NotSet(_description);
    public string Description { get => _description; set => Set(ref _description, value, [nameof(ReviewDescription), nameof(AppInformationSummary)]); }

    private string _owner = "";
    public string ReviewOwner => NotSet(_owner);
    public string Owner { get => _owner; set => Set(ref _owner, value, [nameof(ReviewOwner), nameof(AppInformationSummary)]); }

    private string _developer = "";
    public string ReviewDeveloper => NotSet(_developer);
    public string Developer { get => _developer; set => Set(ref _developer, value, [nameof(ReviewDeveloper), nameof(AppInformationSummary)]); }

    private string _notes = "";
    public string ReviewNotes => NotSet(_notes);
    public string Notes { get => _notes; set => Set(ref _notes, value, [nameof(ReviewNotes), nameof(AppInformationSummary)]); }

    private bool _showAppInformation;
    /// <summary>The App information section is unfolded. Folded for each new package.</summary>
    public bool ShowAppInformation { get => _showAppInformation; set => Set(ref _showAppInformation, value); }

    /// <summary>One line for the folded App information section.</summary>
    public string AppInformationSummary
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Owner)) parts.Add($"Owner {Owner.Trim()}");
            if (!string.IsNullOrWhiteSpace(Developer)) parts.Add($"Developer {Developer.Trim()}");
            if (!string.IsNullOrWhiteSpace(Description)) parts.Add("description");
            if (!string.IsNullOrWhiteSpace(Notes)) parts.Add("notes");
            var n = Categories.Count(c => c.IsSelected);
            if (n > 0) parts.Add(n == 1 ? "1 category" : $"{n} categories");
            return parts.Count == 0 ? "Optional. Nothing set." : string.Join(" · ", parts);
        }
    }

    private static string NotSet(string value) => string.IsNullOrWhiteSpace(value) ? "Not set" : value.Trim();

    /// <summary>The tenant's app categories, loaded once signed in; ticked ones are added at publish.</summary>
    public ObservableCollection<AppCategory> Categories { get; } = new();
    public bool HasCategories => Categories.Count > 0;

    public bool HasSelectedCategories => Categories.Any(c => c.IsSelected);

    /// <summary>"2 of 9 selected" beside the chips.</summary>
    public string CategoriesSummary
    {
        get
        {
            var n = Categories.Count(c => c.IsSelected);
            return n == 0 ? $"None selected · {Categories.Count} available" : $"{n} of {Categories.Count} selected";
        }
    }

    /// <summary>The ticked categories by name, for Review; "None" when nothing is ticked.</summary>
    public string SelectedCategoryNames
    {
        get
        {
            var names = Categories.Where(c => c.IsSelected).Select(c => c.Name).ToList();
            return names.Count == 0 ? "None" : string.Join(", ", names);
        }
    }

    public RelayCommand ClearCategoriesCommand => _clearCategories ??= new RelayCommand(() => { foreach (var c in Categories) c.IsSelected = false; });
    private RelayCommand? _clearCategories;

    private string _categoriesHint = "";
    public string CategoriesHint { get => _categoriesHint; private set => Set(ref _categoriesHint, value); }

    private bool _categoriesLoaded;
    private Task? _loadingCategories;

    /// <summary>Loads the tenant's categories once per sign-in; ticks survive a reload by id.</summary>
    public Task LoadCategoriesAsync()
    {
        if (_categoriesLoaded || !Auth.IsSignedIn) return Task.CompletedTask;
        return _loadingCategories ??= LoadCategoriesCoreAsync();
    }

    private async Task LoadCategoriesCoreAsync()
    {
        try
        {
            var ticked = Categories.Where(c => c.IsSelected).Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var found = await AppServices.Apps.GetAppCategoriesAsync();
            Categories.Clear();
            foreach (var c in found)
            {
                c.IsSelected = ticked.Contains(c.Id);
                c.PropertyChanged += (_, _) => RaiseAll(nameof(CategoriesSummary), nameof(HasSelectedCategories), nameof(SelectedCategoryNames), nameof(AppInformationSummary));
                Categories.Add(c);
            }
            _categoriesLoaded = true;
            CategoriesHint = found.Count == 0 ? "This tenant has no app categories. Add them in the Intune admin center." : "";
        }
        catch (Exception ex)
        {
            CategoriesHint = $"Categories could not be loaded: {ex.Message}";
        }
        finally
        {
            _loadingCategories = null;
            RaiseAll(nameof(HasCategories), nameof(CategoriesSummary), nameof(HasSelectedCategories), nameof(SelectedCategoryNames), nameof(AppInformationSummary));
        }
    }

    private void OnSignInChanged()
    {
        // Categories belong to the tenant; a different sign-in gets its own list.
        _categoriesLoaded = false;
        Categories.Clear();
        CategoriesHint = "";
        RaiseAll(nameof(HasCategories), nameof(AppInformationSummary));
        if (Auth.IsSignedIn && !string.IsNullOrEmpty(_create.CurrentPackagePath))
            ErrorReporter.FireAndForget(LoadCategoriesAsync);
    }

    public PublishMetadata BuildMetadata() => new()
    {
        Description = Description.Trim(),
        Owner = Owner.Trim(),
        Developer = Developer.Trim(),
        Notes = Notes.Trim(),
        CategoryIds = Categories.Where(c => c.IsSelected).Select(c => c.Id).ToList(),
    };

    // ── Assignment options (notifications, availability, deadline) ──
    public IReadOnlyList<string> NotificationChoices { get; } =
        AssignmentOptions.NotificationChoices.Select(c => c.Label).ToList();

    private string _selectedNotification = AssignmentOptions.NotificationChoices[0].Label;
    public string SelectedNotification { get => _selectedNotification; set => Set(ref _selectedNotification, value, [nameof(ScheduleSummary)]); }

    private string _availableFrom = "";
    /// <summary>yyyy-MM-dd HH:mm; blank is as soon as possible.</summary>
    public string AvailableFrom { get => _availableFrom; set => Set(ref _availableFrom, value, [nameof(ReviewTiming), nameof(ScheduleSummary), nameof(AssignmentOptionsProblem), nameof(AssignmentDetail), nameof(AssignmentKind), nameof(ConfigurationProblem)]); }

    private string _deadline = "";
    /// <summary>Required assignments only; blank is as soon as possible.</summary>
    public string Deadline { get => _deadline; set => Set(ref _deadline, value, [nameof(ReviewTiming), nameof(ScheduleSummary), nameof(AssignmentOptionsProblem), nameof(AssignmentDetail), nameof(AssignmentKind), nameof(ConfigurationProblem)]); }

    private bool _useDeviceLocalTime;
    public bool UseDeviceLocalTime { get => _useDeviceLocalTime; set => Set(ref _useDeviceLocalTime, value, [nameof(ReviewTiming), nameof(ScheduleSummary)]); }

    private bool _showSchedule;
    /// <summary>Notifications and timing are unfolded. Folded for each new package.</summary>
    public bool ShowSchedule { get => _showSchedule; set => Set(ref _showSchedule, value); }

    /// <summary>One line for the folded notifications and timing.</summary>
    public string ScheduleSummary => $"{SelectedNotification} · {ReviewTiming}";

    private bool _showSupersedence;
    /// <summary>Supersedence is unfolded: by the user, or because something is superseded.</summary>
    public bool ShowSupersedence { get => _showSupersedence; set => Set(ref _showSupersedence, value); }

    public string SupersedenceSummary => Supersedence.Selected.Count switch
    {
        0 => "Optional. Nothing is superseded.",
        1 => "Supersedes 1 app",
        var n => $"Supersedes {n} apps",
    };

    /// <summary>Review's line for timing: "Available as soon as possible · deadline 2026-12-12 17:00 UTC".</summary>
    public string ReviewTiming
    {
        get
        {
            var zone = UseDeviceLocalTime ? "device time" : "UTC";
            string When(string v) => string.IsNullOrWhiteSpace(v) ? "as soon as possible" : $"{v.Trim()} {zone}";
            return $"Available {When(AvailableFrom)} · deadline {When(Deadline)} (Required only)";
        }
    }

    /// <summary>Why the typed times can't be used, or empty.</summary>
    public string AssignmentOptionsProblem
    {
        get
        {
            if (!AssignmentOptions.TryParseTime(AvailableFrom, out var start))
                return "Availability must be a date and time like 2026-12-31 08:00, or blank for as soon as possible.";
            if (!AssignmentOptions.TryParseTime(Deadline, out var deadline))
                return "The deadline must be a date and time like 2026-12-31 18:00, or blank for as soon as possible.";
            if (start != null && deadline != null && deadline < start)
                return "The deadline is before the app becomes available.";
            return "";
        }
    }

    public AssignmentOptions BuildAssignmentOptions()
    {
        AssignmentOptions.TryParseTime(AvailableFrom, out var start);
        AssignmentOptions.TryParseTime(Deadline, out var deadline);
        return new AssignmentOptions
        {
            Notifications = AssignmentOptions.NotificationChoices.FirstOrDefault(c => c.Label == SelectedNotification).Value
                            ?? AssignmentOptions.DefaultNotifications,
            AvailableFrom = start,
            Deadline = deadline,
            UseDeviceLocalTime = UseDeviceLocalTime,
        };
    }

    // ── Review ─────────────────────────────────────────────────────────
    public string ReviewName { get => _reviewName; private set => Set(ref _reviewName, value); }
    public string ReviewVendor { get => _reviewVendor; private set => Set(ref _reviewVendor, value); }
    public string ReviewVersion { get => _reviewVersion; private set => Set(ref _reviewVersion, value); }
    public string ReviewAuthor { get => _reviewAuthor; private set => Set(ref _reviewAuthor, value); }
    public string ReviewArchitecture { get => _reviewArchitecture; private set => Set(ref _reviewArchitecture, value); }
    public string ReviewContext { get => _reviewContext; private set => Set(ref _reviewContext, value); }
    public string ReviewPackageType { get => _reviewPackageType; private set => Set(ref _reviewPackageType, value); }
    public string ReviewSize { get => _reviewSize; private set => Set(ref _reviewSize, value); }

    private string _intuneDisplayName = "";
    /// <summary>Title in Intune. Seeded from the package metadata, editable before upload.</summary>
    public string IntuneDisplayName { get => _intuneDisplayName; set => Set(ref _intuneDisplayName, value); }

    /// <summary>Refreshes the summary from the package produced earlier in the wizard.</summary>
    public void RefreshFromPackage()
    {
        RaiseReadiness();

        if (string.IsNullOrEmpty(_create.CurrentPackagePath))
        {
            AppSummaryName = "No package generated yet";
            AppSummaryDetail = "Complete the Generate step first.";
            DetectionSummary = "";
            return;
        }

        var isNewPackage = _defaultsAppliedFor != _create.CurrentPackagePath;
        if (isNewPackage)
        {
            ResetToSettings();
            SelectedDeployMode = DeployModeDefault;
            ResetAppInformation();
            _defaultsAppliedFor = _create.CurrentPackagePath;
        }
        ErrorReporter.FireAndForget(LoadCategoriesAsync);

        // Seeding needs a sign-in; when the user arrives signed out and signs in later,
        // the defaults are still owed to this package.
        if (_groupsSeededFor != _create.CurrentPackagePath && (isNewPackage || Auth.IsSignedIn))
            _seeding = SeedGroupsAsync(_create.CurrentPackagePath);

        var appInfo = _create.BuildApplicationInfo();
        if (isNewPackage)
            IntuneDisplayName = GroupAssignmentNamer.BuildDisplayName(
                Settings.IntuneDefaults.DisplayNameTemplate,
                appInfo.Manufacturer, appInfo.Name, appInfo.Version);
        AppSummaryName = GroupAssignmentNamer.VendorAndName(appInfo.Manufacturer, appInfo.Name);
        AppSummaryDetail = $"v{appInfo.Version} · {appInfo.InstallContext} context · Win32";

        // New package only: re-seeding would discard edits made before stepping back.
        if (isNewPackage)
            SeedDetectionFromPackage(appInfo);

        RefreshDetectionSummary();

        // Review panel.
        ReviewName = appInfo.Name;
        ReviewVendor = appInfo.Manufacturer;
        ReviewVersion = appInfo.Version;
        ReviewAuthor = Settings.PackageLayout.AuthorFor(appInfo.Author);
        ReviewArchitecture = appInfo.Architecture;
        ReviewContext = appInfo.InstallContext;
        ReviewPackageType = appInfo.PackageType;
        RaiseAll(nameof(InstallCommandPreview), nameof(UninstallCommandPreview), nameof(PerPackageGroupsSummary));

        // The share can be slow; the size arrives when it arrives.
        ReviewSize = "…";
        var packagePath = _create.CurrentPackagePath;
        ErrorReporter.FireAndForget(async () =>
        {
            var size = await Task.Run(() => GetSourceSizeBytes(packagePath));
            if (_create.CurrentPackagePath == packagePath) ReviewSize = ByteSize.Format(size);
        });
    }

    /// <summary>A new package starts with blank app information and the default assignment options.</summary>
    private void ResetAppInformation()
    {
        var defaults = Settings.IntuneDefaults;
        Description = "";
        Owner = defaults.Owner;
        Developer = defaults.Developer;
        Notes = "";
        foreach (var c in Categories) c.IsSelected = false;
        SelectedNotification = AssignmentOptions.NotificationLabel(defaults.Notifications);
        AvailableFrom = "";
        Deadline = "";
        UseDeviceLocalTime = false;
        // Optional sections start folded; their summary lines say what is in them.
        ShowAppInformation = false;
        ShowSchedule = false;
        ShowSupersedence = HasSupersedence;
    }

    private async Task SeedGroupsAsync(string packagePath)
    {
        if (await GroupPicker.SeedFromSettingsAsync(Settings.GroupAssignment))
            _groupsSeededFor = packagePath;
    }

    public string PerPackageGroupsSummary
    {
        get
        {
            var config = Settings.GroupAssignment;
            var app = _create.BuildApplicationInfo();
            var groups = new List<string>();
            if (config.CreateGroupPerPackage)
                groups.Add($"{GroupAssignmentNamer.Build(config.GroupNameTemplate, app.Manufacturer, app.Name, app.Version)} · {config.NewGroupIntent}");
            if (config.CreateUninstallGroupPerPackage)
                groups.Add($"{GroupAssignmentNamer.Build(config.UninstallGroupNameTemplate, app.Manufacturer, app.Name, app.Version)} · Uninstall");
            return groups.Count == 0 ? "No per-package groups will be created." : "Create or reuse on publish:\n" + string.Join("\n", groups);
        }
    }

    public string RequirementsSummary =>
        $"Disk: {Constraint(MinFreeDiskSpaceMB, "MB")} · Memory: {Constraint(MinMemoryMB, "MB")} · " +
        $"Processors: {Constraint(MinProcessors, "")} · CPU: {Constraint(MinCpuSpeedMHz, "MHz")}";

    /// <summary>Read-only facts the Configure step shows beside the editable fields.</summary>
    public string InstallContextText => _create.UserInstall ? "User" : "System";
    public string ArchitectureText => _create.Architecture;
    protected override string PackageContext => InstallContextText;
    protected override string PackageArchitecture => ArchitectureText;
    public string RestartBehaviorText => RestartBehaviorLabel;
    public string MaxRunTimeText => $"{Settings.IntuneDefaults.MaxRunTimeMinutes} minutes";

    private static string Constraint(string value, string unit) =>
        string.IsNullOrWhiteSpace(value) ? "No minimum" : $"{value} {unit}".Trim();

    /// <summary>Refreshes the Review step without touching the edited fields.</summary>
    public void RefreshReview()
    {
        RaiseReadiness();
        RaiseAll(nameof(InstallCommandPreview), nameof(UninstallCommandPreview), nameof(PerPackageGroupsSummary), nameof(RequirementsSummary));
        RefreshDetectionSummary();
    }

    private void RefreshDetectionSummary()
    {
        RaiseAll(nameof(DetectionReady), nameof(DetectionState), nameof(DetectionIssue), nameof(DetectionMethodLabel), nameof(ConfigurationProblem), nameof(DetectionSentence));
        if (string.IsNullOrEmpty(_create.CurrentPackagePath)) return;
        DetectionSummary = DescribeDetectionProblem() ?? (BuildSelectedDetectionRule()?.Title ?? "No detection rule");
    }

    /// <summary>Settings or sign-in changed underneath the wizard.</summary>
    public void RaiseReadiness() => RaiseAll(
        nameof(IsSignedIn), nameof(IsNotSignedIn), nameof(SignedInUser), nameof(TenantName),
        nameof(CanAttemptPublish), nameof(ShowSignInCallout), nameof(CommandsReady), nameof(CommandsState),
        nameof(AssignmentCount), nameof(HasAssignment), nameof(AssignmentState), nameof(AssignmentDetail),
        nameof(HasSupersedence), nameof(SupersedenceRailText), nameof(InstallContextText), nameof(ArchitectureText),
        nameof(RestartBehaviorText), nameof(MaxRunTimeText), nameof(InstallCommandPreview), nameof(UninstallCommandPreview),
        nameof(InstallSummaryText), nameof(InheritedRequirementsText));

    /// <summary>
    /// Why the detection settings can't produce a usable rule, or null when they can.
    /// Intune accepts an incomplete rule and then never detects the app.
    /// </summary>
    public string? DescribeDetectionProblem() => SelectedDetectionMethod switch
    {
        DetectionMethod.FileExists when Blank(DetectionPath) || Blank(DetectionName)
            => "Detection needs a path and a file or folder name.",
        DetectionMethod.FileVersion when Blank(DetectionPath) || Blank(DetectionName)
            => "Detection needs a path and a file name.",
        DetectionMethod.FileVersion when Blank(DetectionValue)
            => "Detection needs the version to compare against.",
        DetectionMethod.FileVersion when !DetectionInput.IsVersion(DetectionValue)
            => DetectionInput.VersionProblem,
        DetectionMethod.FileModified or DetectionMethod.FileCreated when Blank(DetectionPath) || Blank(DetectionName)
            => "Detection needs a path and a file name.",
        DetectionMethod.FileModified or DetectionMethod.FileCreated when Blank(DetectionDate)
            => "Detection needs the date and time to compare with.",
        DetectionMethod.FileModified or DetectionMethod.FileCreated when !AssignmentOptions.TryParseTime(DetectionDate, out _)
            => "The date must be a date and time like 2026-12-31 18:00.",
        DetectionMethod.FileModified or DetectionMethod.FileCreated when DetectionDateUtc() == null
            => "That time is skipped in the chosen time zone, when its clocks go forward. Pick another time.",
        DetectionMethod.RegistryKey when Blank(RegistryKeyPath)
            => "Detection needs a registry key path.",
        DetectionMethod.RegistryKey when Blank(SelectedRegistryHive)
            => "Detection needs a registry hive.",
        DetectionMethod.RegistryValue when Blank(RegistryKeyPath) || Blank(SelectedRegistryHive)
            => "Detection needs a registry hive and key path.",
        DetectionMethod.RegistryValue when Blank(RegistryValueName)
            => "Detection needs the name of the registry value to compare.",
        DetectionMethod.RegistryValue when Blank(RegistryCompareValue)
            => "Detection needs the value to compare against.",
        DetectionMethod.RegistryValue when _registryComparison.GraphType == "version" && !DetectionInput.IsVersion(RegistryCompareValue)
            => DetectionInput.VersionProblem,
        DetectionMethod.RegistryValue when _registryComparison.GraphType == "integer" && !DetectionInput.IsInteger(RegistryCompareValue)
            => DetectionInput.IntegerProblem,
        DetectionMethod.Script when Blank(ScriptPath)
            => "Detection needs a PowerShell script. Choose the .ps1 file.",
        DetectionMethod.Script when _scriptBytes == null
            => _scriptReadError.Length > 0 ? _scriptReadError : "The detection script could not be read.",
        DetectionMethod.MsiProductCode when Blank(DetectionProductCode)
            => "Detection needs an MSI product code.",
        DetectionMethod.MsiProductCode when DetectionInput.NormalizeProductCode(DetectionProductCode) == null
            => DetectionInput.ProductCodeProblem,
        _ => null,
    };

    private static bool Blank(string? value) => string.IsNullOrWhiteSpace(value);

    // Null while the fields can't make a rule: the problem is reported, never thrown from a setter.
    internal DetectionRule? BuildSelectedDetectionRule() => DescribeDetectionProblem() != null ? null
        : SelectedDetectionMethod switch
        {
            DetectionMethod.RegistryValue => DetectionRuleFactory.RegistryValueCompare(
                SelectedRegistryHive, RegistryKeyPath, RegistryValueName,
                _registryComparison.GraphType, _registryOperator.GraphValue, RegistryCompareValue,
                is32BitApp: string.Equals(_create.Architecture, "x86", StringComparison.OrdinalIgnoreCase)),
            DetectionMethod.Script => DetectionRuleFactory.Script(_scriptBytes!, ScriptRunAs32Bit, ScriptEnforceSignature),
            DetectionMethod.FileVersion => DetectionRuleFactory.FileVersion(DetectionPath, DetectionName, DetectionValue, _fileOperator.GraphValue,
                is32BitApp: string.Equals(_create.Architecture, "x86", StringComparison.OrdinalIgnoreCase)),
            DetectionMethod.FileModified or DetectionMethod.FileCreated => BuildFileDateRule(),
            _ => BuildBasicRule(),
        };

    private DetectionRule? BuildFileDateRule()
    {
        var utc = DetectionDateUtc();
        return utc == null ? null : DetectionRuleFactory.FileDate(DetectionPath, DetectionName,
            created: _selectedDetectionMethod == DetectionMethod.FileCreated, _fileOperator.GraphValue, utc.Value,
            is32BitApp: string.Equals(_create.Architecture, "x86", StringComparison.OrdinalIgnoreCase));
    }

    private DetectionRule? BuildBasicRule() => DetectionRuleFactory.FromMethod(
            SelectedDetectionMethod,
            DetectionPath, DetectionName, DetectionValue, null,
            SelectedRegistryHive, RegistryKeyPath, RegistryValueName,
            DetectionProductCode,
            is32BitApp: string.Equals(_create.Architecture, "x86", StringComparison.OrdinalIgnoreCase));

    /// <summary>Product code of the first MSI staged in the package, if any.</summary>
    private string FindMsiProductCode()
    {
        if (_create.CurrentMsiInfo?.IsValid == true)
            return _create.CurrentMsiInfo.ProductCode;

        try
        {
            var filesFolder = PsadtLayout.FilesFolder(_create.CurrentPackagePath);
            if (!Directory.Exists(filesFolder)) return "";
            var msi = Directory.GetFiles(filesFolder, "*.msi", SearchOption.TopDirectoryOnly).FirstOrDefault();
            return msi == null ? "" : MsiInfoService.ExtractMsiInfo(msi).ProductCode;
        }
        catch { return ""; }
    }

    private static long GetSourceSizeBytes(string packagePath)
    {
        try { return DirectoryCopy.TotalSize(PsadtLayout.FilesFolder(packagePath)); }
        catch { return 0; }
    }

    public async Task UploadAsync()
    {
        var packagePath = _create.CurrentPackagePath;
        if (string.IsNullOrEmpty(packagePath) || !Directory.Exists(packagePath))
        {
            StatusText = "Generate a package first.";
            return;
        }

        var settings = Settings;
        var createsGroups = settings.GroupAssignment.CreateGroupPerPackage || settings.GroupAssignment.CreateUninstallGroupPerPackage;
        if (await ConnectForPublishAsync(createsGroups) is { } connectProblem)
        {
            StatusText = connectProblem;
            return;
        }

        var detectionProblem = DescribeDetectionProblem();
        if (detectionProblem != null)
        {
            ShowCheckProblem(detectionProblem);
            return;
        }

        if (!await PublishGuard.ConfirmNewAppAsync(packagePath, Auth,
                id => AppServices.Apps.ApplicationExistsAsync(id), AppServices.Dialogs))
            return;

        if (AssignmentOptionsProblem is { Length: > 0 } timing)
        {
            ShowCheckProblem(timing);
            return;
        }

        if (ReturnCodeProblem is { } returnCodeProblem)
        {
            ShowCheckProblem(returnCodeProblem);
            return;
        }

        // Wait for the background seeding so a fast click can't publish before the default
        // groups resolve. A failure there only means fewer groups, so it can't block.
        if (_seeding != null)
        {
            try { await _seeding; } catch { /* the picker already shows what resolved */ }
        }

        var appInfo = _create.BuildApplicationInfo();
        appInfo.DisplayName = IntuneDisplayName;

        // The picker already resolved the named groups, so drop them here. Both
        // per-package options still apply.
        var groupAssignment = settings.GroupAssignment.Clone();
        groupAssignment.ExistingGroups.Clear();

        // The icon in the package folder, which Create and Upgrade both write; the one read
        // from the installer only when the folder has none.
        var iconPath = PsadtLayout.FindIcon(_create.CurrentPackagePath)
            ?? (string.IsNullOrEmpty(_create.ExtractedIconPath) ? null : _create.ExtractedIconPath);

        await RunPublishAsync(
            $"Publishing {GroupAssignmentNamer.VendorAndName(appInfo.Manufacturer, appInfo.Name)}…",
            new PublishRequest(appInfo, packagePath, [BuildSelectedDetectionRule()!], InstallCommandPreview, UninstallCommandPreview,
                appInfo.DisplayName, appInfo.InstallContext)
            {
                IconPath = iconPath,
                Supersedence = Supersedence.Links,
                GroupAssignment = groupAssignment,
                PickedGroups = GroupPicker.AssignableGroups,
                Metadata = BuildMetadata(),
                AssignmentOptions = BuildAssignmentOptions(),
            });
    }

    private const string UninstallKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";

    /// <summary>
    /// Pre-fills detection from what the package actually carries. An MSI has a product
    /// code; anything else gets the version only, and the packager supplies the path.
    /// </summary>
    private void SeedDetectionFromPackage(ApplicationInfo appInfo)
    {
        // Everything from the previous package goes; otherwise an EXE that follows an MSI
        // would be published with the MSI's product code.
        _detectionPath = "";
        _detectionName = "";
        _detectionValue = "";
        _registryKeyPath = "";
        _registryValueName = "";
        _selectedRegistryHive = RegistryHiveNames.LocalMachine;
        _detectionProductCode = "";
        _registryCompareValue = "";
        _scriptPath = "";
        _scriptBytes = null;
        _scriptReadError = "";
        _detectionDate = "";
        _fileOperator = DetectionOperator.All[2];
        ClearLocalCheck();

        var productCode = FindMsiProductCode();
        if (!string.IsNullOrEmpty(productCode))
        {
            _detectionProductCode = productCode;
            _selectedDetectionMethod = DetectionMethod.MsiProductCode;
        }
        else if (_create.RecipeInstaller is { IsUserScope: false, Detection: { Type: "uninstallKey", Key.Length: > 0 } uninstallKey })
        {
            // The app's own Uninstall key, as the Catalog recipe names it. A per-user install writes
            // to HKCU, which an Intune rule cannot read, so that case keeps the file rule below.
            _registryKeyPath = UninstallKeyPath + uninstallKey.Key;
            if (DetectionInput.IsVersion(uninstallKey.Version))
            {
                _registryValueName = "DisplayVersion";
                _registryCompareValue = uninstallKey.Version;
                _registryComparison = RegistryComparison.All[0];
                _registryOperator = DetectionOperator.All[uninstallKey.Operator == "==" ? 0 : 2];
                _selectedDetectionMethod = DetectionMethod.RegistryValue;
            }
            else
            {
                _selectedDetectionMethod = DetectionMethod.RegistryKey;
            }
        }
        else if (_create.RecipeInstaller is { Detection: { Type: "file", Path.Length: > 0, File.Length: > 0 } file })
        {
            _detectionPath = file.Path;
            _detectionName = file.File;
            _detectionValue = file.Version;
            _fileOperator = DetectionOperator.All[file.Operator == "==" ? 0 : 2];
            _selectedDetectionMethod = DetectionInput.IsVersion(file.Version) ? DetectionMethod.FileVersion : DetectionMethod.FileExists;
        }
        else
        {
            // The version as typed: BuildApplicationInfo fills a blank one with a placeholder,
            // and a rule comparing against a number nobody chose would be wrong.
            var typedVersion = _create.Version?.Trim() ?? "";
            _detectionValue = typedVersion;
            _selectedDetectionMethod = DetectionInput.IsVersion(typedVersion)
                ? DetectionMethod.FileVersion
                : DetectionMethod.FileExists;
        }

        RaiseAll(nameof(SelectedDetectionMethod), nameof(DetectionPath), nameof(DetectionName), nameof(DetectionValue),
                 nameof(RegistryKeyPath), nameof(RegistryValueName), nameof(SelectedRegistryHive), nameof(DetectionProductCode),
                 nameof(RegistryCompareValue), nameof(ScriptPath), nameof(DetectionDate), nameof(SelectedFileOperator),
                 nameof(SelectedRegistryComparison), nameof(SelectedRegistryOperator), nameof(RegistryOperators));
        RaiseAll(DetectionDependents);
    }
}
