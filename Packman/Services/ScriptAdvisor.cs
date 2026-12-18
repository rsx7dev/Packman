using System.Management.Automation.Language;
using Packman.Helpers;

namespace Packman.Services;

/// <summary>Something in a script that will work against the packager. A warning, never a blocker.</summary>
public sealed record ScriptAdvice(int Line, int Column, int EndLine, int EndColumn, string Message,
    string? FixTitle = null, string? FixText = null);

/// <summary>What the toolkit in the package offers, so the checks match what the script can call.</summary>
public sealed record ScriptContext(string? PsadtVersion, IReadOnlyCollection<string>? ExportedFunctions,
    IReadOnlyCollection<string> ExtensionFunctions, PsadtCatalog? Catalog)
{
    public static ScriptContext Unknown { get; } = new(null, null, [], null);

    public static ScriptContext ForPackage(string applicationFolder) => new(
        PsadtManifest.ReadModuleVersion(applicationFolder),
        PsadtManifest.ReadExportedFunctions(applicationFolder),
        PsadtManifest.ReadExtensionFunctions(applicationFolder),
        PsadtCatalog.Default);
}

/// <summary>What the script found and whether it lets users defer, which Intune's return codes have to match.</summary>
public sealed record ScriptReview(IReadOnlyList<ScriptAdvice> Advice, bool AllowsDeferral);

/// <summary>
/// Reads a deployment script for the mistakes PSADT users report most: PSADT 3 names, misspelt
/// functions and parameters, MSI arguments that replace the defaults, and deferrals that Intune
/// retries at once. Parses only; nothing in the script is executed.
/// </summary>
public static class ScriptAdvisor
{
    public const string DeferInterval = "[timespan]::FromHours(24)";

    /// <summary>PSADT 3 function names and what PSADT 4 calls them.</summary>
    private static readonly Dictionary<string, string> V3Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Execute-Process"] = "Start-ADTProcess",
        ["Execute-MSI"] = "Start-ADTMsiProcess",
        ["Execute-MSP"] = "Start-ADTMspProcess",
        ["Execute-ProcessAsUser"] = "Start-ADTProcessAsUser",
        ["Show-InstallationWelcome"] = "Show-ADTInstallationWelcome",
        ["Show-InstallationProgress"] = "Show-ADTInstallationProgress",
        ["Show-InstallationPrompt"] = "Show-ADTInstallationPrompt",
        ["Show-InstallationRestartPrompt"] = "Show-ADTInstallationRestartPrompt",
        ["Close-InstallationProgress"] = "Close-ADTInstallationProgress",
        ["Show-BalloonTip"] = "Show-ADTBalloonTip",
        ["Show-DialogBox"] = "Show-ADTDialogBox",
        ["Write-Log"] = "Write-ADTLogEntry",
        ["Copy-File"] = "Copy-ADTFile",
        ["Remove-File"] = "Remove-ADTFile",
        ["Remove-Folder"] = "Remove-ADTFolder",
        ["New-Folder"] = "New-ADTFolder",
        ["Set-RegistryKey"] = "Set-ADTRegistryKey",
        ["Get-RegistryKey"] = "Get-ADTRegistryKey",
        ["Remove-RegistryKey"] = "Remove-ADTRegistryKey",
        ["Remove-MSIApplications"] = "Uninstall-ADTApplication",
        ["Get-InstalledApplication"] = "Get-ADTApplication",
        ["New-Shortcut"] = "New-ADTShortcut",
        ["Exit-Script"] = "Close-ADTSession",
        ["Invoke-HKCURegistrySettingsForAllUsers"] = "Invoke-ADTAllUsersRegistryAction",
        ["Set-ActiveSetup"] = "Set-ADTActiveSetup",
        ["Block-AppExecution"] = "Block-ADTAppExecution",
        ["Stop-ServiceAndDependencies"] = "Stop-ADTServiceAndDependencies",
        ["Start-ServiceAndDependencies"] = "Start-ADTServiceAndDependencies",
        ["Test-Battery"] = "Test-ADTBattery",
        ["Get-FileVersion"] = "Get-ADTFileVersion",
        ["Update-Desktop"] = "Update-ADTDesktop",
        ["Install-MSUpdates"] = "Install-ADTMSUpdates",
        ["Get-LoggedOnUser"] = "Get-ADTLoggedOnUser",
    };

    private static readonly HashSet<string> CommonParameters = new(StringComparer.OrdinalIgnoreCase)
    {
        "Verbose", "Debug", "ErrorAction", "WarningAction", "InformationAction", "ProgressAction", "ErrorVariable",
        "WarningVariable", "InformationVariable", "OutVariable", "OutBuffer", "PipelineVariable", "WhatIf", "Confirm",
    };

    public static ScriptReview Review(string script, ScriptContext context)
    {
        var ast = Parser.ParseInput(script, out _, out _);
        var advice = new List<ScriptAdvice>();
        var defined = ast.FindAll(n => n is FunctionDefinitionAst, true).Cast<FunctionDefinitionAst>()
            .Select(f => f.Name).Concat(context.ExtensionFunctions).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var exported = context.ExportedFunctions?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Parameter lists are for the catalog's release line; another line may have added or renamed some.
        var checkParameters = context.Catalog != null && SameLine(context.PsadtVersion, context.Catalog.Release);

        foreach (var command in ast.FindAll(n => n is CommandAst, true).Cast<CommandAst>())
        {
            var name = command.GetCommandName();
            if (string.IsNullOrEmpty(name) || defined.Contains(name)) continue;
            var nameExtent = command.CommandElements[0].Extent;

            if (V3Names.TryGetValue(name, out var v4) && exported?.Contains(name) != true)
            {
                advice.Add(At(nameExtent, $"{name} is a PSADT 3 function. PSADT 4 calls it {v4}, and its parameters may differ.", $"Change to {v4}", v4));
                continue;
            }

            if (IsToolkitName(name) && exported != null && !exported.Contains(name))
            {
                advice.Add(At(nameExtent, $"{name} is not a function of this package's PSADT{VersionSuffix(context)}."));
                continue;
            }

            var parameters = command.CommandElements.OfType<CommandParameterAst>().ToList();
            if (checkParameters && context.Catalog!.ParametersOf(name) is { } known)
                foreach (var parameter in parameters.Where(p => !Accepts(known, p.ParameterName)))
                    advice.Add(At(parameter.Extent, $"{name} has no parameter -{parameter.ParameterName} in PSADT {context.Catalog.Release}."));

            if (name.Equals("Start-ADTMsiProcess", StringComparison.OrdinalIgnoreCase)
                && parameters.FirstOrDefault(p => p.ParameterName.Equals("ArgumentList", StringComparison.OrdinalIgnoreCase)) is { } argumentList)
                advice.Add(At(argumentList.Extent,
                    "-ArgumentList replaces PSADT's default MSI arguments, including the silent switch and the log file. Use -AdditionalArgumentList to add properties to them.",
                    argumentList.Argument == null ? "Change to -AdditionalArgumentList" : null, "-AdditionalArgumentList"));

            if (name.Equals("Start-ADTProcess", StringComparison.OrdinalIgnoreCase) && RunsMsiExec(command))
                advice.Add(At(nameExtent, "This runs msiexec through Start-ADTProcess. Start-ADTMsiProcess adds the silent switch and a log file, and waits for other installations to finish."));

            if (name.Equals("Start-Process", StringComparison.OrdinalIgnoreCase)
                && !parameters.Any(p => p.ParameterName.Equals("Wait", StringComparison.OrdinalIgnoreCase)))
                advice.Add(At(nameExtent, "Start-Process without -Wait returns before the program has finished, and its exit code never reaches Intune. Start-ADTProcess waits, logs the run and passes the exit code on."));
        }

        var deferral = Deferral(ast);
        if (deferral.Allow != null && !deferral.HasInterval && SupportsDeferInterval(context))
            advice.Add(deferral.Allow);

        return new ScriptReview(advice.OrderBy(a => a.Line).ThenBy(a => a.Column).ToList(), deferral.Allow != null);
    }

    /// <summary>
    /// Where the script turns deferral on, as a parameter or as a key of a splatted hashtable,
    /// and whether a run interval is set anywhere.
    /// </summary>
    private static (ScriptAdvice? Allow, bool HasInterval) Deferral(Ast ast)
    {
        const string message = "Users can defer, but no DeferRunInterval is set. Intune retries a deferred install within minutes, so the user is asked again straight away.";
        ScriptAdvice? allow = null;
        var hasInterval = false;

        foreach (var parameter in ast.FindAll(n => n is CommandParameterAst, true).Cast<CommandParameterAst>())
        {
            if (parameter.ParameterName.Equals("DeferRunInterval", StringComparison.OrdinalIgnoreCase)) hasInterval = true;
            else if (parameter.ParameterName.Equals("AllowDefer", StringComparison.OrdinalIgnoreCase) && !IsFalse(parameter.Argument))
                allow ??= At(parameter.Extent, message,
                    parameter.Argument == null ? "Ask again after 24 hours" : null, $"-AllowDefer -DeferRunInterval ({DeferInterval})");
        }

        foreach (var table in ast.FindAll(n => n is HashtableAst, true).Cast<HashtableAst>())
            foreach (var (key, value) in table.KeyValuePairs)
            {
                var keyName = (key as StringConstantExpressionAst)?.Value;
                if (string.Equals(keyName, "DeferRunInterval", StringComparison.OrdinalIgnoreCase)) hasInterval = true;
                else if (string.Equals(keyName, "AllowDefer", StringComparison.OrdinalIgnoreCase) && !IsFalse(value))
                {
                    var indent = new string(' ', key.Extent.StartColumnNumber - 1);
                    var pair = $"{key.Extent.Text} = {value.Extent.Text}";
                    allow ??= new ScriptAdvice(key.Extent.StartLineNumber, key.Extent.StartColumnNumber,
                        value.Extent.EndLineNumber, value.Extent.EndColumnNumber, message,
                        "Ask again after 24 hours", $"{pair}\r\n{indent}DeferRunInterval = {DeferInterval}");
                }
            }

        return (allow, hasInterval);
    }

    private static bool IsFalse(Ast? value) =>
        value != null && value.Extent.Text.Trim().Equals("$false", StringComparison.OrdinalIgnoreCase);

    /// <summary>-DeferRunInterval arrived with PSADT 4.1.</summary>
    private static bool SupportsDeferInterval(ScriptContext context) =>
        !Version.TryParse(context.PsadtVersion, out var version) || version >= new Version(4, 1);

    private static bool RunsMsiExec(CommandAst command)
    {
        var elements = command.CommandElements;
        for (var i = 1; i < elements.Count - 1; i++)
            if (elements[i] is CommandParameterAst { ParameterName: var p } && p.Equals("FilePath", StringComparison.OrdinalIgnoreCase)
                && elements[i + 1] is StringConstantExpressionAst path)
                return path.Value.EndsWith("msiexec.exe", StringComparison.OrdinalIgnoreCase)
                    || path.Value.EndsWith("msiexec", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    /// <summary>PowerShell accepts any prefix that names one parameter, so a prefix of a known name passes.</summary>
    private static bool Accepts(IReadOnlySet<string> known, string parameter) =>
        CommonParameters.Contains(parameter)
        || known.Any(k => k.StartsWith(parameter, StringComparison.OrdinalIgnoreCase))
        || CommonParameters.Any(k => k.StartsWith(parameter, StringComparison.OrdinalIgnoreCase));

    private static bool IsToolkitName(string name)
    {
        var dash = name.IndexOf('-');
        return dash > 0 && name.AsSpan(dash + 1).StartsWith("ADT", StringComparison.OrdinalIgnoreCase);
    }

    private static bool SameLine(string? packageVersion, string catalogRelease) =>
        Version.TryParse(packageVersion, out var package) && Version.TryParse(catalogRelease, out var catalog)
        && package.Major == catalog.Major && package.Minor == catalog.Minor;

    private static string VersionSuffix(ScriptContext context) => context.PsadtVersion is { } v ? " " + v : "";

    private static ScriptAdvice At(IScriptExtent extent, string message, string? fixTitle = null, string? fixText = null) =>
        new(extent.StartLineNumber, extent.StartColumnNumber, extent.EndLineNumber,
            Math.Max(extent.EndColumnNumber, extent.StartColumnNumber + 1), message, fixTitle, fixTitle == null ? null : fixText);
}
