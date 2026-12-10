using System.IO;
using System.Text;
using System.Text.Json;
using Packman.Models;
using Packman.Services;
using Xunit;

namespace Packman.Tests;

/// <summary>
/// The wizard's newer publish choices: registry value and script detection, app information
/// and categories, and assignment notifications and timing, down to what Graph receives.
/// </summary>
public sealed class PublishOptionsTests : GraphStaticsFixture
{
    private const string AppName = "PackmanTestsPublishOptions";
    private readonly string _root = Directory.CreateTempSubdirectory("packman-tests-options-").FullName;
    private readonly FakeIntune _intune = new();

    public PublishOptionsTests() => UseHandler(_intune);

    public override void Dispose()
    {
        base.Dispose();
        Directory.Delete(_root, recursive: true);
        var logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packman", "Logs", "Upload");
        if (Directory.Exists(logs))
            foreach (var log in Directory.GetFiles(logs, $"{AppName}-*.log"))
                File.Delete(log);
    }

    // ── Detection ─────────────────────────────────────────────────────

    [Fact]
    public void RegistryValueComparisonSerializesTypeOperatorAndValue()
    {
        var rule = DetectionRuleFactory.RegistryValueCompare(RegistryHiveNames.LocalMachine,
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Notepad++", "DisplayVersion", "version", "greaterThanOrEqual", " 8.7.1 ");
        var graph = DetectionRuleGraph.Serialize(rule);

        Assert.Equal("#microsoft.graph.win32LobAppRegistryDetection", graph["@odata.type"]);
        Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Notepad++", graph["keyPath"]);
        Assert.Equal("DisplayVersion", graph["valueName"]);
        Assert.Equal("version", graph["detectionType"]);
        Assert.Equal("greaterThanOrEqual", graph["operator"]);
        Assert.Equal("8.7.1", graph["detectionValue"]);
    }

    [Fact]
    public void TextComparisonOffersEqualityOnly()
    {
        Assert.Equal(["equal", "notEqual"], DetectionOperator.ForText.Select(o => o.GraphValue));
        Assert.Contains(DetectionOperator.All, o => o.GraphValue == "greaterThanOrEqual");
    }

    [Fact]
    public void ScriptDetectionSendsTheFileBase64Encoded()
    {
        var script = Encoding.UTF8.GetBytes("if (Test-Path 'C:\\App\\app.exe') { 'found' }\r\n");
        var graph = DetectionRuleGraph.Serialize(DetectionRuleFactory.Script(script, runAs32Bit: true, enforceSignatureCheck: false));

        Assert.Equal("#microsoft.graph.win32LobAppPowerShellScriptDetection", graph["@odata.type"]);
        Assert.Equal(script, Convert.FromBase64String((string)graph["scriptContent"]!));
        Assert.Equal(true, graph["runAs32Bit"]);
        Assert.Equal(false, graph["enforceSignatureCheck"]);
        Assert.Throws<ArgumentException>(() => DetectionRuleFactory.Script([]));
    }

    [Theory]
    [InlineData("42", true)]
    [InlineData("-1", true)]
    [InlineData("4.2", false)]
    [InlineData("", false)]
    public void IntegerComparisonNeedsAWholeNumber(string value, bool ok) => Assert.Equal(ok, DetectionInput.IsInteger(value));

    [Fact]
    public void TheWizardOffersTheNewMethodsAndTheUploadPageKeepsItsFour()
    {
        Assert.Contains(DetectionMethod.RegistryValue, DetectionMethod.Wizard);
        Assert.Contains(DetectionMethod.Script, DetectionMethod.Wizard);
        Assert.Equal(4, DetectionMethod.All.Count);
    }

    // ── Assignment options ────────────────────────────────────────────

    [Fact]
    public void DefaultOptionsSendNoSettingsBlock()
    {
        var options = new AssignmentOptions();
        Assert.True(options.IsDefault);
        Assert.Null(options.ToGraph("required"));
        Assert.Null(options.ToGraph("available"));
    }

    [Fact]
    public void TimesFollowTheIntent()
    {
        Assert.True(AssignmentOptions.TryParseTime("2026-12-20 08:00", out var start));
        Assert.True(AssignmentOptions.TryParseTime("2026-12-22 18:30", out var deadline));
        var options = new AssignmentOptions { Notifications = "showReboot", AvailableFrom = start, Deadline = deadline, UseDeviceLocalTime = true };

        var required = options.ToGraph("required")!;
        Assert.Equal("#microsoft.graph.win32LobAppAssignmentSettings", required["@odata.type"]);
        Assert.Equal("showReboot", required["notifications"]);
        var times = (Dictionary<string, object?>)required["installTimeSettings"]!;
        Assert.Equal(true, times["useLocalTime"]);
        Assert.Equal("2026-12-20T08:00:00Z", times["startDateTime"]);
        Assert.Equal("2026-12-22T18:30:00Z", times["deadlineDateTime"]);

        // Available has no deadline; uninstall takes the notifications only.
        var available = (Dictionary<string, object?>)options.ToGraph("available")!["installTimeSettings"]!;
        Assert.Null(available["deadlineDateTime"]);
        Assert.Null(options.ToGraph("uninstall")!["installTimeSettings"]);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("2026-12-31 08:00", true)]
    [InlineData("2026-12-31", true)]
    [InlineData("31/12/2026", false)]
    [InlineData("tomorrow", false)]
    public void TypedTimesAreReadInOneFormat(string text, bool ok) => Assert.Equal(ok, AssignmentOptions.TryParseTime(text, out _));

    // ── What the upload sends ─────────────────────────────────────────

    [Fact]
    public async Task MetadataCategoriesAndAssignmentSettingsReachGraph()
    {
        var package = Fakes.Package(Path.Combine(_root, "Contoso_Options", "1.0"));
        var appInfo = new ApplicationInfo { Manufacturer = "Contoso", Name = AppName, Version = "1.0", DisplayName = AppName };
        var rules = new List<DetectionRule> { DetectionRuleFactory.FileExists(@"C:\Program Files\Contoso", "app.exe") };
        var service = new IntuneUploadService(() => Task.FromResult("test-token"), "11111111-1111-1111-1111-111111111111", null,
            Fakes.IntuneWinAppUtil(Path.Combine(_root, ".tools")));
        var metadata = new PublishMetadata
        {
            Description = "Archiver for the whole company.", Owner = "Workplace team", Developer = "Igor Pavlov",
            Notes = "Ticket 1234", CategoryIds = ["cat-1", "cat-2"],
        };
        var options = new AssignmentOptions { Notifications = "hideAll" };
        var groups = new[] { new AssignedGroup { GroupId = "group-1", GroupName = "All devices", AssignmentType = "required" } };

        await Task.Run(() => service.UploadWin32ApplicationAsync(appInfo, package, rules, "i", "u", AppName, "system",
            pickedGroups: groups, metadata: metadata, assignmentOptions: options));

        var created = JsonDocument.Parse(_intune.Bodies.First(b => b.Path.EndsWith("/mobileApps")).Body).RootElement;
        Assert.Equal("Archiver for the whole company.", created.GetProperty("description").GetString());
        Assert.Equal("Workplace team", created.GetProperty("owner").GetString());
        Assert.Equal("Igor Pavlov", created.GetProperty("developer").GetString());
        Assert.Equal("Ticket 1234", created.GetProperty("notes").GetString());

        var refs = _intune.Bodies.Where(b => b.Path.Contains("/categories/")).Select(b => JsonDocument.Parse(b.Body).RootElement.GetProperty("@odata.id").GetString()).ToList();
        Assert.Equal(2, refs.Count);
        Assert.All(refs, r => Assert.StartsWith(GraphClient.MobileAppCategories + "/cat-", r));

        var assignment = JsonDocument.Parse(_intune.Bodies.Single(b => b.Path.EndsWith("/assignments")).Body).RootElement;
        Assert.Equal("required", assignment.GetProperty("intent").GetString());
        Assert.Equal("hideAll", assignment.GetProperty("settings").GetProperty("notifications").GetString());
    }

    [Fact]
    public async Task WithoutMetadataTheDescriptionIsTheOneGivenAndNoCategoryIsAdded()
    {
        var package = Fakes.Package(Path.Combine(_root, "Contoso_Plain", "1.0"));
        var appInfo = new ApplicationInfo { Manufacturer = "Contoso", Name = AppName, Version = "1.0", DisplayName = AppName };
        var rules = new List<DetectionRule> { DetectionRuleFactory.FileExists(@"C:\Program Files\Contoso", "app.exe") };
        var service = new IntuneUploadService(() => Task.FromResult("test-token"), "11111111-1111-1111-1111-111111111111", null,
            Fakes.IntuneWinAppUtil(Path.Combine(_root, ".tools")));

        await Task.Run(() => service.UploadWin32ApplicationAsync(appInfo, package, rules, "i", "u", "fallback description", "system"));

        var created = JsonDocument.Parse(_intune.Bodies.First(b => b.Path.EndsWith("/mobileApps")).Body).RootElement;
        Assert.Equal("fallback description", created.GetProperty("description").GetString());
        Assert.False(created.TryGetProperty("owner", out _));
        Assert.DoesNotContain(_intune.Requests, r => r.Path.Contains("/categories/"));
    }
}
