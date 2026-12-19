using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Packman.Services;

/// <summary>One row of "winget search".</summary>
public sealed record WingetPackage(string Name, string Id, string Version)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{Name}, {Id}, {Version}";
}

/// <summary>
/// Finds packages in the WinGet community repository and downloads their installers with the
/// winget client that ships with Windows. winget checks each download against the hash in the
/// package manifest; nothing is installed on this computer.
/// </summary>
public static partial class WingetService
{
    private const string Source = "winget";

    /// <summary>winget's exit code when a search matches nothing (APPINSTALLER_CLI_ERROR_NO_APPLICATIONS_FOUND).</summary>
    private const int NoPackagesFound = unchecked((int)0x8A150014);

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.+_-]*$")]
    private static partial Regex PackageId();

    /// <summary>The winget client, or null on a computer without App Installer.</summary>
    public static string? FindClient()
    {
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "winget.exe");
        return File.Exists(alias) ? alias : null;
    }

    public static async Task<IReadOnlyList<WingetPackage>> SearchAsync(string query, CancellationToken ct)
    {
        var (exitCode, output) = await RunAsync(ct, "search", "--query", query, "--source", Source, "--count", "25",
            "--accept-source-agreements", "--disable-interactivity");
        var packages = ParseSearch(output);
        if (packages.Count == 0 && exitCode != 0 && exitCode != NoPackagesFound)
            throw new InvalidOperationException($"winget search failed (exit code {exitCode}): {LastLine(output)}");
        return packages;
    }

    /// <summary>
    /// Reads winget's result table. The column titles are translated, so columns are found by
    /// where the titles start: name, ID and version are always the first three.
    /// </summary>
    internal static IReadOnlyList<WingetPackage> ParseSearch(string output)
    {
        // The progress spinner rewrites its line with carriage returns; the text after the last one is what stays.
        var lines = output.Split('\n').Select(l => l.TrimEnd('\r')).Select(l => l[(l.LastIndexOf('\r') + 1)..]).ToList();
        var rule = lines.FindIndex(l => l.Length > 10 && l.All(c => c == '-'));
        if (rule < 1) return [];

        var header = lines[rule - 1];
        var starts = new List<int>();
        for (var i = 0; i < header.Length; i++)
            if (header[i] != ' ' && (i == 0 || header[i - 1] == ' ')) starts.Add(i);
        if (starts.Count < 3) return [];

        var packages = new List<WingetPackage>();
        foreach (var line in lines.Skip(rule + 1))
        {
            var id = Cell(line, starts[1], starts[2]);
            var version = Cell(line, starts[2], starts.Count > 3 ? starts[3] : int.MaxValue);
            // A name cut short by winget ends in an ellipsis and its ID no longer lines up.
            if (PackageId().IsMatch(id) && version.Length > 0)
                packages.Add(new WingetPackage(Cell(line, 0, starts[1]), id, version));
        }
        return packages;
    }

    // winget lines columns up by screen width, and an East Asian character takes two cells.
    private static string Cell(string line, int from, int to)
    {
        var text = new StringBuilder();
        var column = 0;
        foreach (var c in line)
        {
            if (column >= to) break;
            if (column >= from) text.Append(c);
            column += IsWide(c) ? 2 : 1;
        }
        return text.ToString().Trim();
    }

    private static bool IsWide(char c) =>
        c is >= '\u1100' and <= '\u115F' or >= '\u2E80' and <= '\uA4CF' or >= '\uAC00' and <= '\uD7A3'
            or >= '\uF900' and <= '\uFAFF' or >= '\uFE30' and <= '\uFE4F' or >= '\uFF00' and <= '\uFF60' or >= '\uFFE0' and <= '\uFFE6';

    /// <summary>
    /// Downloads the package's installer into <paramref name="folder"/> and returns the MSI or EXE.
    /// Downloading accepts the package's license terms, as "winget install" would.
    /// </summary>
    public static async Task<string> DownloadAsync(WingetPackage package, string architecture, string folder, CancellationToken ct)
    {
        if (!PackageId().IsMatch(package.Id)) throw new InvalidOperationException($"'{package.Id}' is not a WinGet package ID.");

        // A fresh folder, so the installer found afterwards is the one just downloaded.
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);

        try
        {
            var (exitCode, output) = await RunAsync(ct, "download", "--id", package.Id, "--exact", "--source", Source,
                "--architecture", architecture, "--download-directory", folder,
                "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity");

            var installer = Directory.EnumerateFiles(folder)
                .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".msi" or ".exe")
                .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
            if (installer != null) return installer;

            var other = Directory.EnumerateFiles(folder).FirstOrDefault(f => !f.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase));
            throw new InvalidOperationException(other != null
                ? $"{package.Id} is published as {Path.GetExtension(other)}, and Packman packages MSI and EXE installers."
                : $"winget could not download {package.Id} for {architecture} (exit code {exitCode}): {LastLine(output)}");
        }
        catch
        {
            // A cancelled, failed or unusable download leaves nothing behind.
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(CancellationToken ct, params string[] arguments)
    {
        var client = FindClient() ?? throw new InvalidOperationException(
            "winget was not found. Install App Installer from the Microsoft Store, then try again.");
        var start = new ProcessStartInfo(client)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("winget could not be started.");
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(ct);
            var error = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            return (process.ExitCode, await output + await error);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
    }

    private static string LastLine(string output) =>
        output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0 && l.Any(char.IsLetter)) ?? "no output";
}
