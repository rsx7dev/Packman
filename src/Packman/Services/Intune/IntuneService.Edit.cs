using Packman.Helpers;
using Packman.Models;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Packman.Services;

/// <summary>The app fields the detail page can change.</summary>
public sealed record AppInformationEdit(string DisplayName, string Description, string Publisher, string Owner, string Developer, string Notes);

public partial class IntuneService
{
    // ── Detection rules ─────────────────────────────────
    // No per-rule endpoint: the whole detectionRules array is PATCHed.
    public async Task UpdateDetectionRulesAsync(string appId, IEnumerable<DetectionRule> rules, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["@odata.type"] = "#microsoft.graph.win32LobApp",
            ["detectionRules"] = rules.Select(DetectionRuleGraph.Serialize).ToList(),
        };
        await _graph.PatchAsync($"{Base}/{appId}", payload, "Update detection rules", ct);
    }

    // ── App information and icon ────────────────────────
    /// <summary>Writes the fields shown in Intune and Company Portal. Name, description and publisher are required by Intune.</summary>
    public async Task UpdateAppInformationAsync(string appId, AppInformationEdit edit, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["@odata.type"] = "#microsoft.graph.win32LobApp",
            ["displayName"] = edit.DisplayName.Trim(),
            ["description"] = edit.Description.Trim(),
            ["publisher"] = edit.Publisher.Trim(),
            ["owner"] = edit.Owner.Trim(),
            ["developer"] = edit.Developer.Trim(),
            ["notes"] = edit.Notes.Trim(),
        };
        await _graph.PatchAsync($"{Base}/{appId}", payload, "Update app information", ct);
    }

    /// <summary>Replaces the app's icon with a PNG or JPEG file.</summary>
    public async Task UpdateAppIconAsync(string appId, string imagePath, CancellationToken ct = default)
    {
        var type = Path.GetExtension(imagePath).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            _ => throw new ArgumentException("An Intune app icon must be a PNG or JPEG image.", nameof(imagePath)),
        };
        var payload = new Dictionary<string, object?>
        {
            ["@odata.type"] = "#microsoft.graph.win32LobApp",
            ["largeIcon"] = new Dictionary<string, object>
            {
                ["@odata.type"] = "#microsoft.graph.mimeContent",
                ["type"] = type,
                ["value"] = Convert.ToBase64String(await File.ReadAllBytesAsync(imagePath, ct)),
            },
        };
        await _graph.PatchAsync($"{Base}/{appId}", payload, "Update app icon", ct);
    }

    private readonly ConcurrentDictionary<string, Task<string?>> _icons = new();

    /// <summary>
    /// The app's icon as a local file, or null when it has none. Kept per app and last change, so a
    /// list asks Intune once for each app until the app is edited.
    /// </summary>
    public async Task<string?> GetAppIconAsync(IntuneApplication app)
    {
        var name = $"{app.Id}_{app.LastModified.Ticks}";
        var task = _icons.GetOrAdd(name, _ => FindOrDownloadIconAsync(app.Id, name));
        try
        {
            return await task;
        }
        catch
        {
            // Not kept, so the next look tries again.
            _icons.TryRemove(new KeyValuePair<string, Task<string?>>(name, task));
            throw;
        }
    }

    private async Task<string?> FindOrDownloadIconAsync(string appId, string name)
    {
        var folder = Path.Combine(Path.GetTempPath(), "Packman", "Icons");
        if (Directory.Exists(folder) && Directory.EnumerateFiles(folder, name + ".*").FirstOrDefault() is { } saved)
            return saved;
        return await DownloadAppIconAsync(appId, name);
    }

    /// <summary>Saves the app's icon from Intune to a temp file and returns its path; null when the app has none.</summary>
    public async Task<string?> DownloadAppIconAsync(string appId, string? fileName = null, CancellationToken ct = default)
    {
        var app = (await _graph.GetAsync($"{Base}/{appId}?$select=id,largeIcon", "Get app icon", ct)).Json;
        if (!app.TryGetProperty("largeIcon", out var icon) || icon.ValueKind != JsonValueKind.Object) return null;
        var value = icon.GetSafeString("value");
        if (string.IsNullOrEmpty(value)) return null;

        var extension = icon.GetSafeString("type").ToLowerInvariant() switch
        {
            "image/jpeg" or "image/jpg" => ".jpg",
            "image/x-icon" or "image/vnd.microsoft.icon" => ".ico",
            _ => ".png",
        };
        var folder = Path.Combine(Path.GetTempPath(), "Packman", "Icons");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{fileName ?? Guid.NewGuid().ToString("N")}{extension}");
        await File.WriteAllBytesAsync(path, Convert.FromBase64String(value), ct);
        return path;
    }

    // ── Categories ──────────────────────────────────────
    /// <summary>The tenant categories an app is filed under.</summary>
    public async Task<List<AppCategory>> GetCategoriesOfAppAsync(string appId, CancellationToken ct = default)
    {
        var categories = new List<AppCategory>();
        await foreach (var c in _graph.GetAllPagesAsync($"{Base}/{appId}/categories?$select=id,displayName", "Read the app's categories", ct))
            categories.Add(new AppCategory { Id = c.GetSafeString("id"), Name = c.GetSafeString("displayName") });
        return categories.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Files the app under <paramref name="wanted"/>: adds the missing categories and removes the rest.</summary>
    public async Task SetAppCategoriesAsync(string appId, IReadOnlyCollection<string> current, IReadOnlyCollection<string> wanted, CancellationToken ct = default)
    {
        foreach (var id in wanted.Except(current, StringComparer.OrdinalIgnoreCase))
        {
            var payload = new Dictionary<string, string> { ["@odata.id"] = $"{GraphClient.MobileAppCategories}/{Uri.EscapeDataString(id)}" };
            await _graph.PostAsync($"{Base}/{appId}/categories/$ref", payload, "Add category", ct);
        }
        foreach (var id in current.Except(wanted, StringComparer.OrdinalIgnoreCase))
            await _graph.DeleteAsync($"{Base}/{appId}/categories/{Uri.EscapeDataString(id)}/$ref", "Remove category", ct);
    }

    // ── Assignments ─────────────────────────────────────
    public async Task AddAssignmentAsync(string appId, string groupId, string intent, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object>
        {
            ["@odata.type"] = "#microsoft.graph.mobileAppAssignment",
            ["intent"] = intent,
            ["target"] = new Dictionary<string, object>
            {
                ["@odata.type"] = "#microsoft.graph.groupAssignmentTarget",
                ["groupId"] = groupId,
            },
        };
        await _graph.PostAsync($"{Base}/{appId}/assignments", payload, "Add assignment", ct);
    }

    public Task RemoveAssignmentAsync(string appId, string assignmentId, CancellationToken ct = default)
        => _graph.DeleteAsync($"{Base}/{appId}/assignments/{assignmentId}", "Remove assignment", ct);

    // ── Group members ───────────────────────────────────
    /// <summary>Every direct member of a group, all pages.</summary>
    public async Task<List<GroupMember>> GetGroupMembersAsync(string groupId, CancellationToken ct = default)
    {
        var members = new List<GroupMember>();
        var url = $"{GraphClient.Groups}/{groupId}/members?$select=id,displayName,userPrincipalName&$top=999";
        await foreach (var m in _graph.GetAllPagesAsync(url, "Load members", ct))
        {
            members.Add(new GroupMember
            {
                Id = m.GetSafeString("id"),
                DisplayName = m.GetSafeString("displayName"),
                Detail = m.GetSafeString("userPrincipalName"),
                Kind = m.GetSafeString("@odata.type") switch
                {
                    "#microsoft.graph.device" => "Device",
                    "#microsoft.graph.user" => "User",
                    "#microsoft.graph.group" => "Group",
                    var t => t.Replace("#microsoft.graph.", ""),
                },
            });
        }
        return members;
    }

    /// <summary>
    /// Adds a device or user to a group. Returns false when it was already a member,
    /// which Graph reports as a 400 "already exist". Needs GroupMember.ReadWrite.All.
    /// </summary>
    public async Task<bool> AddGroupMemberAsync(string groupId, string directoryObjectId, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, string>
        {
            ["@odata.id"] = $"https://graph.microsoft.com/v1.0/directoryObjects/{directoryObjectId}",
        };
        var response = await _graph.PostAsync($"{GraphClient.Groups}/{groupId}/members/$ref", payload, "Add member", ct, throwOnError: false);
        if (response.IsSuccess) return true;
        if (response.StatusCode == 400 && response.Body.Contains("already exist", StringComparison.OrdinalIgnoreCase)) return false;
        throw response.ToException("Add member");
    }

    public Task RemoveGroupMemberAsync(string groupId, string memberId, CancellationToken ct = default)
        => _graph.DeleteAsync($"{GraphClient.Groups}/{groupId}/members/{memberId}/$ref", "Remove member", ct);

    /// <summary>
    /// Searches one kind of directory object for the add-member picker. Users match on the
    /// start of their name, sign-in name, email or surname; devices on the start of their name.
    /// </summary>
    public async Task<List<GroupMember>> SearchMembersAsync(string query, MemberKind kind, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];

        var literal = OData.Literal(query.Trim());
        return kind == MemberKind.Users
            ? await SearchDirectoryAsync(
                $"{GraphClient.Users}?$filter={Uri.EscapeDataString(GroupMember.UserFilter(literal))}&$select=id,displayName,userPrincipalName&$top={MemberSearchLimit}",
                GroupMember.User, "userPrincipalName", ct)
            : await SearchDirectoryAsync(
                $"{GraphClient.Devices}?$filter={Uri.EscapeDataString(GroupMember.DeviceFilter(literal))}&$select=id,displayName,operatingSystem&$top={MemberSearchLimit}",
                GroupMember.Device, "operatingSystem", ct);
    }

    /// <summary>How many search results the add-member picker asks for.</summary>
    public const int MemberSearchLimit = 20;

    private async Task<List<GroupMember>> SearchDirectoryAsync(string url, string kind, string detailProperty, CancellationToken ct)
    {
        var results = new List<GroupMember>();
        var response = await _graph.GetAsync(url, $"Search {kind.ToLowerInvariant()}s", ct, throwOnError: false);
        if (!response.IsSuccess)
        {
            // Typically a missing directory scope.
            Debug.WriteLine($"{kind} search failed: HTTP {response.StatusCode} {GraphException.ExtractMessage(response.Body)}");
            return results;
        }

        if (response.Json.TryGetProperty("value", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var m in arr.EnumerateArray())
                results.Add(new GroupMember
                {
                    Id = m.GetSafeString("id"),
                    DisplayName = m.GetSafeString("displayName"),
                    Detail = m.GetSafeString(detailProperty),
                    Kind = kind,
                });
        return results;
    }
}
