using System.IO;
using System.IO.Enumeration;
using Packman.Helpers;
using Packman.Models;

namespace Packman.Services;

/// <summary>Which PowerShell files a publish signs. The deploy script is always one of them.</summary>
public sealed record SigningScope(SigningScopeMode Mode, IReadOnlyList<string> Paths)
{
    public static readonly SigningScope AllScripts = new(SigningScopeMode.AllScripts, []);

    public static SigningScope From(AppSettings.CodeSigningConfig config) => new(config.Scope, ParsePaths(config.SelectedPaths));

    /// <summary>One entry per line or semicolon, relative to the Application folder.</summary>
    public static IReadOnlyList<string> ParsePaths(string? text) =>
        (text ?? "").Split(['\r', '\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => entry.Replace('/', '\\').Trim('\\'))
            .Where(entry => entry.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>True when an entry names the file, a folder above it, or a wildcard its path or name fits.</summary>
    public bool Selects(string relativePath)
    {
        relativePath = relativePath.Replace('/', '\\');
        var inPayload = relativePath.StartsWith(PsadtLayout.FilesFolderName + '\\', StringComparison.OrdinalIgnoreCase);
        foreach (var entry in Paths)
        {
            // Vendor files are only touched by an entry that names Files itself, never by a bare *.ps1.
            if (inPayload && !entry.StartsWith(PsadtLayout.FilesFolderName, StringComparison.OrdinalIgnoreCase)) continue;
            if (entry.AsSpan().IndexOfAny('*', '?') >= 0)
            {
                // The matcher reads a backslash as an escape, so compare with forward slashes.
                var pattern = entry.Replace('\\', '/');
                var path = relativePath.Replace('\\', '/');
                if (FileSystemName.MatchesSimpleExpression(pattern, path) ||
                    FileSystemName.MatchesSimpleExpression(pattern, path[(path.LastIndexOf('/') + 1)..]))
                    return true;
            }
            else if (relativePath.Equals(entry, StringComparison.OrdinalIgnoreCase) ||
                     relativePath.StartsWith(entry + '\\', StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}

/// <summary>Shared signing stage for desktop publishing and future integration hosts.</summary>
public static class PackageSigningService
{
    /// <param name="signed">Called with each file once it carries its signature.</param>
    /// <returns>The signed script path, or null when signing was explicitly disabled.</returns>
    public static async Task<string?> SignAsync(string packagePath, IFileSigner? signer, CancellationToken ct = default, Action<string>? signed = null, SigningScope? scope = null)
    {
        ct.ThrowIfCancellationRequested();
        if (signer is null) return null;

        var scriptPath = PsadtScript.Find(packagePath)
            ?? throw new FileNotFoundException("The deployment script could not be found for signing.");

        foreach (var file in FilesToSign(scriptPath, signer.CertificateThumbprint, scope: scope))
        {
            var result = await signer.SignFileAsync(file, ct);
            ct.ThrowIfCancellationRequested();
            if (!result.Success)
            {
                var reason = string.IsNullOrWhiteSpace(result.ErrorMessage) ? "The signing provider reported a failure." : result.ErrorMessage;
                throw new InvalidOperationException($"Code signing failed. Publishing stopped: {reason}");
            }
            signed?.Invoke(file);
        }

        return scriptPath;
    }

    private static readonly string[] PowerShellExtensions = [".ps1", ".psm1", ".psd1"];

    /// <summary>
    /// The deployment script plus the unsigned PowerShell files <paramref name="scope"/> asks for. Files\ is left
    /// alone unless a selected path points into it. A signature Windows can't verify stops the publish in every scope.
    /// </summary>
    public static IReadOnlyList<string> FilesToSign(string scriptPath, string? ownThumbprint = null, Func<string, int>? verify = null, SigningScope? scope = null)
    {
        verify ??= Authenticode.Verify;
        scope ??= SigningScope.AllScripts;
        var broken = new List<string>();
        var files = new List<string> { scriptPath };
        var folder = Path.GetDirectoryName(scriptPath);
        if (folder == null) return files;

        var payload = Path.Combine(folder, PsadtLayout.FilesFolderName) + Path.DirectorySeparatorChar;
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in Directory.EnumerateFiles(folder, "*", options).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            if (!PowerShellExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) continue;
            if (file.Equals(scriptPath, StringComparison.OrdinalIgnoreCase)) continue;
            var selected = scope.Mode == SigningScopeMode.Selected && scope.Selects(Path.GetRelativePath(folder, file));
            if (file.StartsWith(payload, StringComparison.OrdinalIgnoreCase) && !selected) continue;
            if (File.ReadAllText(file).Contains(PsadtScript.SignatureBegin, StringComparison.Ordinal))
            {
                if (SignatureProblem(file, ownThumbprint, verify) is { } problem)
                    broken.Add($"{Path.GetRelativePath(folder, file)}: {problem}");
                continue;
            }
            if (scope.Mode == SigningScopeMode.AllScripts || selected) files.Add(file);
        }

        if (broken.Count > 0)
            throw new InvalidOperationException(
                "Code signing stopped before anything was signed. These PowerShell files carry a signature that does not verify, " +
                "so they were changed after signing or are not signed by anyone this computer trusts:\n  " +
                string.Join("\n  ", broken) +
                "\nRestore them from the PSADT template. If you have reviewed a file and want it signed with your certificate, " +
                "delete its signature block (from \"# SIG # Begin signature block\" to the end) and publish again.");
        return files;
    }

    /// <summary>Why the signature on <paramref name="file"/> can't be kept, or null when it can.</summary>
    private static string? SignatureProblem(string file, string? ownThumbprint, Func<string, int> verify)
    {
        var result = verify(file);
        if (result == 0) return null;

        // Intact, but its root is not trusted on this computer: fine when the signer is the
        // certificate Packman signs with, as on a re-publish with a self-signed certificate.
        if (result is Authenticode.UntrustedRoot or Authenticode.Chaining && !string.IsNullOrEmpty(ownThumbprint))
        {
            using var signer = Authenticode.PowerShellSigner(file);
            if (signer != null && string.Equals(signer.Thumbprint, ownThumbprint, StringComparison.OrdinalIgnoreCase))
                return null;
        }
        return Authenticode.Describe(result);
    }
}
