using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Packman.Models;

namespace Packman.Services;

/// <summary>
/// Reads the Packman Catalog (github.com/rsx7dev/packman-catalog) and downloads the installers its
/// recipes name. The list is kept on disk, so the page opens offline with the last copy.
/// </summary>
public static partial class CatalogService
{
    public const string BaseUrl = "https://raw.githubusercontent.com/rsx7dev/packman-catalog/catalog/";

    /// <summary>The recipe format this build understands.</summary>
    private const int Schema = 1;

    /// <summary>The Catalog is rebuilt once a day, so a copy this fresh is not fetched again.</summary>
    private static readonly TimeSpan FreshFor = TimeSpan.FromHours(6);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static HttpClient Http { get; set; } = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Packman", null));
        return http;
    }

    public static string CacheFolder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packman", "Catalog");

    private static string IndexFile => Path.Combine(CacheFolder, "index.json");

    /// <summary>The list and when this computer last fetched it. <paramref name="Problem"/> says why a stored copy is shown.</summary>
    public sealed record IndexResult(CatalogIndex Index, DateTime FetchedUtc, string Problem);

    /// <summary>
    /// The Catalog list: the stored copy while it is fresh, else a new one. When the download
    /// fails the stored copy is returned with the reason; with no copy at all the failure is thrown.
    /// </summary>
    public static async Task<IndexResult> LoadIndexAsync(bool refresh, CancellationToken ct)
    {
        var stored = ReadStoredIndex();
        if (stored != null && !refresh && DateTime.UtcNow - stored.FetchedUtc < FreshFor) return stored;

        try
        {
            var text = await GetTextAsync("index.json", ct);
            var index = ParseIndex(text);
            Directory.CreateDirectory(CacheFolder);
            await File.WriteAllTextAsync(IndexFile, text, ct);
            return new IndexResult(index, DateTime.UtcNow, "");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            if (stored == null) throw new InvalidOperationException(ex.Message, ex);
            return stored with { Problem = ex.Message };
        }
    }

    private static IndexResult? ReadStoredIndex()
    {
        try
        {
            if (!File.Exists(IndexFile)) return null;
            return new IndexResult(ParseIndex(File.ReadAllText(IndexFile)), File.GetLastWriteTimeUtc(IndexFile), "");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static CatalogIndex ParseIndex(string text)
    {
        var index = Parse<CatalogIndex>(text, "The Catalog list");
        if (index.Schema != Schema) throw new InvalidOperationException(NewerFormat);
        // Apps with nothing Packman can package (ARM64 only) are left out of the list.
        index.Apps.RemoveAll(a => a.Id is null || a.Name is null || a.Architectures is null || a.Packageable.Count == 0);
        return index;
    }

    public static async Task<CatalogRecipe> GetRecipeAsync(string id, CancellationToken ct)
    {
        if (!PackageId().IsMatch(id)) throw new InvalidOperationException($"'{id}' is not a Catalog ID.");
        return ParseRecipe(await GetTextAsync($"apps/{Uri.EscapeDataString(id)}.json", ct), id);
    }

    internal static CatalogRecipe ParseRecipe(string text, string id)
    {
        var recipe = Parse<CatalogRecipe>(text, $"The recipe for {id}");
        if (recipe.Schema != Schema) throw new InvalidOperationException(NewerFormat);
        if (!string.Equals(recipe.Id, id, StringComparison.Ordinal) || recipe.Installers is not { Count: > 0 }
            || recipe.Installers.Any(i => i?.Install == null || i.Uninstall == null || i.Detection == null || i.Url == null || i.Sha256 == null))
            throw new InvalidOperationException($"The recipe for {id} is incomplete.");
        return recipe;
    }

    private const string NewerFormat = "The Catalog uses a newer format than this version of Packman reads. Update Packman.";

    private static T Parse<T>(string text, string what)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(text, Json) ?? throw new JsonException("empty");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"{what} could not be read: {ex.Message}", ex);
        }
    }

    private static async Task<string> GetTextAsync(string relative, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await Http.GetAsync(BaseUrl + relative, timeout.Token);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                throw new InvalidOperationException($"The Catalog has no {relative}.");
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new InvalidOperationException($"The Catalog could not be reached: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Downloads the installer into a fresh <paramref name="folder"/> and returns the file. A file
    /// whose SHA-256 is not the one in the recipe is deleted and refused.
    /// </summary>
    public static async Task<string> DownloadAsync(CatalogInstaller installer, string folder, IProgress<string>? progress, CancellationToken ct)
    {
        if (!Uri.TryCreate(installer.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("The recipe's download address is not an https address.");
        if (!Sha256Hex().IsMatch(installer.Sha256))
            throw new InvalidOperationException("The recipe has no SHA-256 to check the download against.");

        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, FileName(uri, installer));
        try
        {
            using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var source = await response.Content.ReadAsStreamAsync(ct))
            await using (var target = File.Create(file))
            {
                var buffer = new byte[128 * 1024];
                long done = 0, reported = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct)) > 0)
                {
                    sha.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    if (done - reported < 2 * 1024 * 1024) continue;
                    reported = done;
                    progress?.Report(total > 0 ? $"{done / 1048576} of {total / 1048576} MB" : $"{done / 1048576} MB");
                }
            }

            var hash = Convert.ToHexString(sha.GetHashAndReset());
            if (!hash.Equals(installer.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"The download from {uri.Host} was refused: its SHA-256 is {hash}, not the {installer.Sha256} in the recipe. " +
                    "The publisher may have replaced the file since the Catalog was built.");
            return file;
        }
        catch (Exception ex)
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            if (ex is HttpRequestException)
                throw new InvalidOperationException($"The installer could not be downloaded from {uri.Host}: {ex.Message}", ex);
            throw;
        }
    }

    /// <summary>The name from the address when it is a plain installer name, else one made from the type.</summary>
    internal static string FileName(Uri uri, CatalogInstaller installer)
    {
        var wanted = installer.FileInArchive.Length > 0 ? ".zip" : installer.IsMsi ? ".msi" : ".exe";
        var name = Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath));
        var usable = name.Length is > 4 and <= 120 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
            && name.EndsWith(wanted, StringComparison.OrdinalIgnoreCase);
        return usable ? name : "setup" + wanted;
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.+_-]*$")]
    private static partial Regex PackageId();

    [GeneratedRegex(@"^[0-9A-Fa-f]{64}$")]
    private static partial Regex Sha256Hex();
}
