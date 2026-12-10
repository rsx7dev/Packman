using System.IO;
using Packman.Helpers;

namespace Packman.Services;

/// <summary>
/// A private copy of a package for one publish, under %LocalAppData%\Packman\Build. The package
/// folder usually sits on a share other people can write to; signing and packaging the share in
/// place would let a file change between being signed (or checked) and being packed into the
/// .intunewin, and an upload that read the .intunewin back from the share could send one someone
/// swapped in. Here only this Windows user can change anything between copy and upload.
/// </summary>
internal sealed class LocalBuild : IDisposable
{
    /// <summary>Where build folders are kept; one per publish, removed when it ends.</summary>
    public static string Root { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packman", "Build");

    // A folder this old is from a run that crashed; anything newer may belong to a publish
    // running in another Packman window.
    private static readonly TimeSpan Abandoned = TimeSpan.FromDays(1);

    /// <summary>The copy's package root: it holds Application\ and, once built, Intune\.</summary>
    public string PackagePath { get; }

    private LocalBuild(string path) => PackagePath = path;

    public static LocalBuild Create()
    {
        var root = Directory.CreateDirectory(Root).FullName;
        foreach (var old in Directory.GetDirectories(root))
        {
            try
            {
                if (DateTime.UtcNow - Directory.GetCreationTimeUtc(old) < Abandoned) continue;
                DirectoryCopy.ClearReadOnlyRecursive(old);
                Directory.Delete(old, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return new LocalBuild(Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName);
    }

    /// <summary>Copies the package's Application folder in; links in it are skipped, as everywhere else.</summary>
    public Task CopyFromAsync(string sharePackagePath, CancellationToken ct) => Task.Run(() =>
        DirectoryCopy.Copy(PsadtLayout.ApplicationFolder(sharePackagePath), PsadtLayout.ApplicationFolder(PackagePath), ct), ct);

    /// <summary>The share path of a file in this copy.</summary>
    public string OnShare(string sharePackagePath, string localFile) =>
        Path.Combine(sharePackagePath, Path.GetRelativePath(PackagePath, localFile));

    public void Dispose()
    {
        try
        {
            DirectoryCopy.ClearReadOnlyRecursive(PackagePath);
            Directory.Delete(PackagePath, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
