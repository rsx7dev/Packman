using Packman.Helpers;
using Packman.Models;
using System.IO;

namespace Packman.Services;

public interface IUploadProgress
{
    void UpdateProgress(int percentage, string message);
}

/// <summary>Intune reported a terminal upload state. Never retried.</summary>
public sealed class UploadStateException : Exception
{
    public string State { get; }
    public UploadStateException(string stage, string state)
        : base($"Intune reported '{state}' while waiting for {stage}. Check the app in the Intune admin center.")
        => State = state;
}

/// <summary>
/// Uploads a Win32 (PSADT) package to Intune via Graph: sign, build the .intunewin,
/// register the app, push the encrypted payload to Azure Storage, commit, publish, assign.
/// The same build and publish steps also replace the content of an app that already exists.
/// </summary>
public partial class IntuneUploadService
{
    private readonly GraphClient _graph;
    private readonly string _tenantId;
    private readonly IFileSigner? _signer;
    private readonly string _converterPath;

    /// <summary>Whether the half-built app was removed after a failure or cancel. Null when nothing had been created.</summary>
    public bool? RollbackSucceeded { get; private set; }
    private readonly List<string> _followUpWarnings = [];

    /// <summary>Notifications and timing applied to every assignment of the current upload.</summary>
    private AssignmentOptions _assignmentOptions = new();

    /// <summary>Why packman.id could not be written after a successful upload; null when it was.</summary>
    public string? LinkWarning { get; private set; }

    /// <summary>
    /// How long a new upload waits for Intune to report the app as published before it gives up
    /// on supersedence and assignments. Settings ▸ Intune defaults sets it.
    /// </summary>
    public TimeSpan PublishWait { get; init; } = TimeSpan.FromMinutes(AppSettings.IntuneDefaultsConfig.DefaultPublishWaitMinutes);

    public IntuneUploadService(Func<Task<string>> tokenProvider, string tenantId, IFileSigner? signer, string converterPath)
    {
        _graph = new GraphClient(tokenProvider);
        _tenantId = tenantId;
        _signer = signer;
        _converterPath = converterPath;
    }

    public async Task<string> UploadWin32ApplicationAsync(
        ApplicationInfo appInfo,
        string packagePath,
        List<DetectionRule> detectionRules,
        string installCommand,
        string uninstallCommand,
        string description,
        string installContext,
        string? iconPath = null,
        IUploadProgress? progress = null,
        IReadOnlyList<SupersedenceLink>? supersedence = null,
        AppSettings.GroupAssignmentConfig? groupAssignment = null,
        RequirementInfo? requirements = null,
        List<ReturnCodeInfo>? returnCodes = null,
        string? privacyUrl = null,
        string? informationUrl = null,
        IEnumerable<AssignedGroup>? pickedGroups = null,
        string? restartBehavior = null,
        int? maxRunTimeMinutes = null,
        PublishMetadata? metadata = null,
        AssignmentOptions? assignmentOptions = null,
        CancellationToken ct = default)
    {
        using var log = new UploadLogger(appInfo.Name);
        LocalBuild? build = null;
        _assignmentOptions = assignmentOptions ?? new AssignmentOptions();
        metadata ??= new PublishMetadata();
        string? createdAppId = null;
        string? committedAppId = null;
        RollbackSucceeded = null;
        LinkWarning = null;
        _followUpWarnings.Clear();

        try
        {
            log.Section("UPLOAD METADATA");
            log.LogMetadata("Application Name", appInfo.Name);
            log.LogMetadata("Manufacturer", appInfo.Manufacturer);
            log.LogMetadata("Version", appInfo.Version);
            log.LogMetadata("Package Path", packagePath);
            log.LogMetadata("Install Command", installCommand);
            log.LogMetadata("Uninstall Command", uninstallCommand);
            log.LogMetadata("Install Context", installContext);
            log.LogMetadata("Architectures", AllowedArchitectures(appInfo.Architecture));
            log.LogMetadata("Restart Behavior", RestartBehavior(restartBehavior));
            log.LogMetadata("Max Run Time", $"{maxRunTimeMinutes ?? AppSettings.IntuneDefaultsConfig.DefaultMaxRunTimeMinutes} min");
            log.LogMetadata("Detection Rules", $"{detectionRules.Count} rule(s)");
            if (metadata.CategoryIds.Count > 0) log.LogMetadata("Categories", $"{metadata.CategoryIds.Count}");
            if (!_assignmentOptions.IsDefault)
                log.LogMetadata("Assignment Options", $"notifications {_assignmentOptions.Notifications}, " +
                    $"available {_assignmentOptions.AvailableFrom?.ToString("yyyy-MM-dd HH:mm") ?? "now"}, " +
                    $"deadline {_assignmentOptions.Deadline?.ToString("yyyy-MM-dd HH:mm") ?? "none"}" +
                    (_assignmentOptions.UseDeviceLocalTime ? " (device time)" : " (UTC)"));
            log.Info($"Upload log file: {log.LogFilePath}");

            log.Section("UPLOAD PROCESS");

            Report(progress, log, 5, "Authenticating with Microsoft Graph...");
            _ = await _graph.GetTokenAsync();
            log.Success("Authentication successful");

            build = LocalBuild.Create();
            var intuneWin = await BuildIntuneWinAsync(packagePath, build, progress, log, ct);

            ct.ThrowIfCancellationRequested();

            Report(progress, log, 35, "Registering application in Intune...");
            var appId = await CreateWin32LobAppAsync(appInfo, installCommand, uninstallCommand,
                string.IsNullOrWhiteSpace(metadata.Description) ? description : metadata.Description, detectionRules,
                installContext, intuneWin, iconPath, requirements, returnCodes, privacyUrl, informationUrl,
                restartBehavior, maxRunTimeMinutes, metadata, ct);
            createdAppId = appId;
            log.Success($"Application registered with ID: {appId}");

            await PublishContentAsync(appId, intuneWin, progress, log, ct);

            // Published: a later supersedence or assignment failure must not roll it back.
            createdAppId = null;
            committedAppId = appId;

            WriteLink(packagePath, appId, appInfo.DisplayName, appInfo.Version, intuneWin, log);
            var picked = pickedGroups?.Where(g => !string.IsNullOrWhiteSpace(g.GroupId)).ToList() ?? new List<AssignedGroup>();
            Report(progress, log, 97, "Waiting for Intune to finish publishing...");
            try
            {
                await WaitForApplicationPublishedAsync(appId, ct);
            }
            catch (TimeoutException)
            {
                // Intune only accepts relationships and assignments on a published app, so the
                // rest of the run cannot happen. Say exactly what is still to do.
                var message = NotPublishedInTime(PublishWait, SkippedFollowUp(appInfo, supersedence, groupAssignment, picked, metadata.CategoryIds.Count));
                log.Warning(message);
                throw new IntuneFollowUpException(appId, message);
            }

            if (supersedence is { Count: > 0 })
                await WriteSupersedenceAsync(appId, supersedence, log, ct);

            if (metadata.CategoryIds.Count > 0)
                await AddCategoriesAsync(appId, metadata.CategoryIds, log, ct);

            if (picked.Count > 0 || (groupAssignment?.HasAnyAssignment() ?? false))
            {
                Report(progress, log, 98, "Assigning groups...");
                log.Section("GROUP ASSIGNMENT");
                await AssignGroupsAsync(appId, appInfo, groupAssignment ?? new AppSettings.GroupAssignmentConfig(), picked, log, ct);
            }

            if (_followUpWarnings.Count > 0)
                throw new IntuneFollowUpException(appId, string.Join(Environment.NewLine, _followUpWarnings));

            Report(progress, log, 100, "Upload complete!");
            log.Section("UPLOAD COMPLETE");
            log.Success($"Application '{appInfo.Name}' uploaded successfully! ID: {appId}");
            return appId;
        }
        catch (IntuneFollowUpException) { throw; }
        catch (Exception ex) when (committedAppId != null)
        {
            var message = ex is OperationCanceledException
                ? "Follow-up was cancelled after Intune accepted the content. Publishing, assignments or supersedence may still need attention."
                : $"Intune accepted the content, but follow-up did not finish: {ex.Message}";
            log.Warning(message);
            throw new IntuneFollowUpException(committedAppId, message, ex);
        }
        catch (OperationCanceledException)
        {
            log.Section("UPLOAD CANCELLED");
            await RollbackCreatedAppAsync(createdAppId, log);
            throw;
        }
        catch (Exception ex)
        {
            log.Section("UPLOAD FAILED");
            log.Error("Upload process failed", ex);
            await RollbackCreatedAppAsync(createdAppId, log);
            throw;
        }
        finally
        {
            build?.Dispose();
        }
    }

    /// <summary>What a publish still had to do after the wait, one entry per thing the packager would have to do by hand.</summary>
    internal static List<string> SkippedFollowUp(ApplicationInfo appInfo, IReadOnlyList<SupersedenceLink>? supersedence,
        AppSettings.GroupAssignmentConfig? groupAssignment, IReadOnlyList<AssignedGroup> picked, int categoryCount = 0)
    {
        var skipped = new List<string>();
        if (supersedence is { Count: > 0 })
            skipped.Add(supersedence.Count == 1 ? "supersedence of 1 app" : $"supersedence of {supersedence.Count} apps");
        if (categoryCount > 0)
            skipped.Add(categoryCount == 1 ? "1 category" : $"{categoryCount} categories");

        var groups = picked.Select(g => string.IsNullOrWhiteSpace(g.GroupName) ? g.GroupId : g.GroupName).ToList();
        if (groupAssignment != null)
        {
            groups.AddRange(groupAssignment.ExistingGroups.Select(g => g.GroupName).Where(n => !string.IsNullOrWhiteSpace(n)));
            if (groupAssignment.CreateGroupPerPackage)
                groups.Add(GroupAssignmentNamer.Build(groupAssignment.GroupNameTemplate, appInfo.Manufacturer, appInfo.Name, appInfo.Version) + " (not created)");
            if (groupAssignment.CreateUninstallGroupPerPackage)
                groups.Add(GroupAssignmentNamer.Build(groupAssignment.UninstallGroupNameTemplate, appInfo.Manufacturer, appInfo.Name, appInfo.Version) + " (not created)");
        }
        groups = groups.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (groups.Count > 0)
            skipped.Add((groups.Count == 1 ? "assignment to the group " : "assignment to the groups ") + string.Join(", ", groups));
        return skipped;
    }

    internal static string NotPublishedInTime(TimeSpan waited, IReadOnlyList<string> skipped)
    {
        var minutes = waited.TotalMinutes >= 1 ? $"{waited.TotalMinutes:0} minute{(waited.TotalMinutes >= 1.5 ? "s" : "")}" : "the wait";
        var start = $"The app and its content are in Intune, but Intune did not report it as published within {minutes}.";
        return skipped.Count == 0
            ? $"{start} Nothing else was left to do; check its publishing state in Intune."
            : $"{start} Not done: {string.Join("; ", skipped)}. Once the app reads Published in Intune, add " +
              $"{(skipped.Count == 1 ? "it" : "them")} on the app's Deployment tab. To wait longer next time, raise " +
              "\"Wait for Intune processing\" under Settings → Intune defaults.";
    }

    private async Task WaitForApplicationPublishedAsync(string appId, CancellationToken ct)
    {
        var timeout = PublishWait;
        var deadline = DateTime.UtcNow + timeout;
        using var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadlineCts.CancelAfter(timeout);
        try
        {
            while (DateTime.UtcNow < deadline)
            {
                deadlineCts.Token.ThrowIfCancellationRequested();
                var response = await _graph.GetAsync($"{GraphClient.MobileApps}/{appId}?$select=publishingState", "Check publishing state", deadlineCts.Token);
                if (response.Json.GetSafeString("publishingState") == "published") return;
                await Task.Delay(TimeSpan.FromSeconds(5), deadlineCts.Token);
            }
        }
        catch (OperationCanceledException) when (deadlineCts.IsCancellationRequested && !ct.IsCancellationRequested) { }
        throw new TimeoutException("Intune has not confirmed the app is published.");
    }

    /// <summary>Links the package folder to the app through Intune\packman.id. A failed write never fails the upload.</summary>
    private void WriteLink(string packagePath, string appId, string displayName, string displayVersion, IntuneWinInfo intuneWin, UploadLogger log)
    {
        LinkWarning = PackageMarker.Save(packagePath, new PackageMarker.Link
        {
            AppId = appId,
            TenantId = _tenantId,
            UploadedAt = DateTime.UtcNow.ToString("o"),
            DisplayName = displayName,
            DisplayVersion = displayVersion,
            IntunewinFileName = Path.GetFileName(intuneWin.IntuneWinPath),
            UnencryptedSize = intuneWin.UnencryptedContentSize,
        });
        if (LinkWarning == null)
            log.Success($"Linked the package folder to app {appId} ({PackageMarker.PathFor(packagePath)})");
        else
            log.Warning(LinkWarning);
    }

    private void RecordFollowUpWarning(string message, UploadLogger log)
    {
        _followUpWarnings.Add(message);
        log.Warning(message);
    }

    private static void Report(IUploadProgress? progress, UploadLogger log, int pct, string message)
    {
        progress?.UpdateProgress(pct, message);
        log.Progress(pct, message);
    }

    /// <summary>Copies the package into <paramref name="build"/>, signs the copy, runs IntuneWinAppUtil on it and reads the result. Progress 5-30.</summary>
    private async Task<IntuneWinInfo> BuildIntuneWinAsync(string packagePath, LocalBuild build, IUploadProgress? progress, UploadLogger log, CancellationToken ct)
    {
        Report(progress, log, 5, "Checking PSADT runtime and deployment script...");
        PackagePreflight.EnsureReady(packagePath);
        // Before signing: a failed download should not leave the package half prepared.
        if (ContentPrepTool.IsManaged(_converterPath) && !ContentPrepTool.IsVerified(_converterPath))
        {
            Report(progress, log, 7, $"Downloading IntuneWinAppUtil.exe {ContentPrepTool.Version} from Microsoft...");
            await ContentPrepTool.EnsureAsync(_converterPath, ct);
            log.Success($"IntuneWinAppUtil.exe {ContentPrepTool.Version} downloaded and verified (SHA-256 {ContentPrepTool.Sha256})");
        }
        // Signed, packed and uploaded from a copy only this user can change: see LocalBuild.
        Report(progress, log, 8, "Copying the package to a private build folder...");
        await build.CopyFromAsync(packagePath, ct);
        log.Info($"Building from a private copy in {build.PackagePath}");

        Report(progress, log, 10, "Signing application files...");
        var signed = await SignApplicationFilesAsync(build.PackagePath, progress, log, ct);

        Report(progress, log, 20, "Packaging application files...");
        var intuneWinFile = await CreateIntuneWinFileAsync(build.PackagePath, ct);
        log.Success($"Package created: {Path.GetFileName(intuneWinFile)}");

        CopyBackToShare(packagePath, build, signed, intuneWinFile, log);

        Report(progress, log, 30, "Reading package metadata...");
        var intuneWin = ExtractIntuneWinInfo(intuneWinFile);
        log.Success($"Package metadata extracted - Size: {intuneWin.UnencryptedContentSize:N0} bytes");
        return intuneWin;
    }

    /// <summary>
    /// Puts the signed scripts and the built .intunewin back in the package folder, so it holds
    /// what was published (and a later remote test runs the signed script). The upload itself
    /// always reads the private copy. A share that can't be written only earns a warning.
    /// </summary>
    private static void CopyBackToShare(string packagePath, LocalBuild build, IReadOnlyList<string> signed, string intuneWinFile, UploadLogger log)
    {
        try
        {
            foreach (var file in signed)
            {
                var target = build.OnShare(packagePath, file);
                DirectoryCopy.ClearReadOnly(target);
                File.Copy(file, target, overwrite: true);
            }

            var intuneFolder = Directory.CreateDirectory(PsadtLayout.IntuneFolder(packagePath)).FullName;
            // A stale .intunewin from an earlier run must not sit beside this one.
            foreach (var stale in Directory.GetFiles(intuneFolder, "*.intunewin"))
                File.Delete(stale);
            File.Copy(intuneWinFile, Path.Combine(intuneFolder, Path.GetFileName(intuneWinFile)), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warning($"The package was built and signed, but the signed files could not be copied back to {packagePath}: {ex.Message} " +
                        "The upload goes ahead from the private copy.");
        }
    }

    /// <summary>
    /// Pushes a built .intunewin into an app as a new content version and switches the app
    /// to it: content version, file entry, Azure upload, commit, publish. Nothing else on
    /// the app is touched. Progress 45-95. Returns the committed content version id.
    /// </summary>
    private async Task<string> PublishContentAsync(string appId, IntuneWinInfo intuneWin, IUploadProgress? progress, UploadLogger log, CancellationToken ct)
    {
        Report(progress, log, 45, "Preparing content storage...");
        var contentVersionId = await CreateContentVersionAsync(appId, ct);
        log.Success($"Content version created: {contentVersionId}");

        Report(progress, log, 50, "Initializing file upload...");
        var fileId = await CreateFileEntryAsync(appId, contentVersionId, intuneWin, ct);
        var fileUrl = FileUrl(appId, contentVersionId, fileId);
        log.Success($"File entry created: {fileId}");

        Report(progress, log, 55, "Requesting Azure upload URL...");
        var storage = await WaitForUploadStateAsync(fileUrl, "azureStorageUriRequest", TimeSpan.FromMinutes(20), TimeSpan.FromSeconds(10), ct);
        var sasUri = storage.GetSafeString("azureStorageUri");
        if (string.IsNullOrEmpty(sasUri))
            throw new UploadStateException("the Azure Storage URI", "azureStorageUriRequestSuccess without a URI");
        log.Success("Azure Storage URI obtained");

        await UploadToAzureStorageAsync(sasUri, fileUrl, intuneWin, progress, log, ct);
        log.Success("Package uploaded to Azure Storage successfully");

        Report(progress, log, 85, "Finalizing package upload...");
        await CommitFileAsync(fileUrl, intuneWin.EncryptionInfo, ct);
        log.Success("File committed successfully");

        Report(progress, log, 90, "Processing uploaded package...");
        await WaitForUploadStateAsync(fileUrl, "commitFile", TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(5), ct);
        log.Success("File processing completed");

        // Switching the committed version is the only PATCH on the app: it carries just
        // committedContentVersion, so every other property keeps its tenant value.
        Report(progress, log, 95, "Publishing application...");
        await CommitAppAsync(appId, contentVersionId, ct);
        log.Success($"App now serves content version {contentVersionId}");
        return contentVersionId;
    }

    /// <summary>
    /// Drops the half-built app so a failed upload leaves no shell in the tenant. Best
    /// effort, and not cancellable: it runs after a cancel.
    /// </summary>
    private async Task RollbackCreatedAppAsync(string? appId, UploadLogger log)
    {
        if (string.IsNullOrEmpty(appId)) return;

        try
        {
            var response = await _graph.DeleteAsync($"{GraphClient.MobileApps}/{appId}", "Remove incomplete app", CancellationToken.None, throwOnError: false);
            RollbackSucceeded = response.IsSuccess;
            if (response.IsSuccess)
                log.Info($"Removed the incomplete app {appId} from Intune");
            else
                log.Warning($"Could not remove the incomplete app {appId} (HTTP {response.StatusCode}) - delete it in the Intune admin center");
        }
        catch (Exception ex)
        {
            RollbackSucceeded = false;
            log.Warning($"Could not remove the incomplete app {appId}: {ex.Message}");
        }
    }

    /// <summary>Files the app under tenant categories. A category Intune refuses is a follow-up warning, never a rollback.</summary>
    private async Task AddCategoriesAsync(string appId, IReadOnlyList<string> categoryIds, UploadLogger log, CancellationToken ct)
    {
        foreach (var id in categoryIds.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var payload = new Dictionary<string, string>
            {
                ["@odata.id"] = $"{GraphClient.MobileAppCategories}/{Uri.EscapeDataString(id)}",
            };
            try
            {
                var response = await _graph.PostAsync($"{GraphClient.MobileApps}/{appId}/categories/$ref", payload, "Add category", ct, throwOnError: false);
                if (response.IsSuccess)
                    log.Success($"Added category {id}");
                else
                    RecordFollowUpWarning($"Intune did not add category {id} (HTTP {response.StatusCode}): {GraphException.ExtractMessage(response.Body)}", log);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                RecordFollowUpWarning($"Could not add category {id}: {ex.Message}", log);
            }
        }
    }

    private async Task WriteSupersedenceAsync(string newAppId, IReadOnlyList<SupersedenceLink> supersedence, UploadLogger log, CancellationToken ct)
    {
        var payload = new
        {
            relationships = supersedence.Select(link => new Dictionary<string, string>
            {
                ["@odata.type"] = "#microsoft.graph.mobileAppSupersedence",
                ["targetId"] = link.AppId,
                ["targetType"] = "child",
                ["supersedenceType"] = link.Type,
            }).ToList(),
        };

        try
        {
            var response = await _graph.PostAsync($"{GraphClient.MobileApps}/{newAppId}/updateRelationships", payload, "Write supersedence", ct, throwOnError: false);
            if (response.IsSuccess)
                foreach (var link in supersedence)
                    log.Success($"Marked app {link.AppId} as superseded ({link.Type})");
            else
                RecordFollowUpWarning($"Intune rejected the supersedence (HTTP {response.StatusCode}): {GraphException.ExtractMessage(response.Body)}", log);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            RecordFollowUpWarning($"Could not write supersedence: {ex.Message}", log);
        }
    }
}

/// <summary>What the upload needs to know about a built .intunewin.</summary>
public sealed class IntuneWinInfo
{
    public string IntuneWinPath { get; init; } = "";
    public string FileName { get; init; } = "";
    public long UnencryptedContentSize { get; init; }
    /// <summary>Name of the encrypted payload entry inside the archive.</summary>
    public string ContentEntryName { get; init; } = "";
    public long EncryptedContentSize { get; init; }
    public EncryptionInfo EncryptionInfo { get; init; } = new();
}

public sealed class EncryptionInfo
{
    public string EncryptionKey { get; init; } = "";
    public string MacKey { get; init; } = "";
    public string InitializationVector { get; init; } = "";
    public string Mac { get; init; } = "";
    public string ProfileIdentifier { get; init; } = "ProfileVersion1";
    public string FileDigest { get; init; } = "";
    public string FileDigestAlgorithm { get; init; } = "SHA256";
}
