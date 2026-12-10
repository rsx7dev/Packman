using System.IO;
using Packman.Helpers;

namespace Packman.Services;

/// <summary>Shared signing stage for desktop publishing and future integration hosts.</summary>
public static class PackageSigningService
{
    /// <param name="signed">Called with each file once it carries its signature.</param>
    /// <returns>The signed script path, or null when signing was explicitly disabled.</returns>
    public static async Task<string?> SignAsync(string packagePath, IFileSigner? signer, CancellationToken ct = default, Action<string>? signed = null)
    {
        ct.ThrowIfCancellationRequested();
        if (signer is null) return null;

        var scriptPath = PsadtScript.Find(packagePath)
            ?? throw new FileNotFoundException("The deployment script could not be found for signing.");

        foreach (var file in FilesToSign(scriptPath, signer.CertificateThumbprint))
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
    /// The deployment script, then every other PowerShell file beside it that carries no
    /// signature yet (the template's Extensions module, which the script imports on every run).
    /// Files PSADT already signed keep their signature, and the installer payload in Files\ is
    /// the vendor's and is left alone.
    ///
    /// A signature block is kept only when Windows verifies it: intact and trusted, or intact
    /// and made with <paramref name="ownThumbprint"/> (a self-signed or private-CA certificate
    /// this computer need not trust). Anything else means the file changed after it was signed,
    /// or only looks signed, and the whole publish stops before a file is touched: re-signing
    /// it would put your signature on content nobody reviewed, and leaving it would ship a
    /// script AllSigned devices refuse.
    /// </summary>
    /// <param name="verify">WinVerifyTrust by default; tests may stand in for it.</param>
    public static IReadOnlyList<string> FilesToSign(string scriptPath, string? ownThumbprint = null, Func<string, int>? verify = null)
    {
        verify ??= Authenticode.Verify;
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
            if (file.StartsWith(payload, StringComparison.OrdinalIgnoreCase)) continue;
            if (File.ReadAllText(file).Contains(PsadtScript.SignatureBegin, StringComparison.Ordinal))
            {
                if (SignatureProblem(file, ownThumbprint, verify) is { } problem)
                    broken.Add($"{Path.GetRelativePath(folder, file)}: {problem}");
                continue;
            }
            files.Add(file);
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
