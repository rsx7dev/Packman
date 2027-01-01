using System.IO;
using Packman.Helpers;

namespace Packman.Services;

/// <summary>Removes old files Packman left on this computer. Runs once at startup, off the UI thread.</summary>
public static class Housekeeping
{
    /// <summary>Upload, update and crash logs are kept this long.</summary>
    public static readonly TimeSpan LogAge = TimeSpan.FromDays(90);

    /// <summary>WinGet and Catalog downloads and temporary icons are only needed until their package is built.</summary>
    public static readonly TimeSpan ScratchAge = TimeSpan.FromDays(7);

    public static void Run()
    {
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packman");
        var temp = Path.Combine(Path.GetTempPath(), "Packman");

        // Only the local logs folder: one set in Settings may be a team's audit trail on a share.
        RemoveOldLogs(UploadLogger.DefaultFolder, LogAge);
        RemoveOldEntries(Path.Combine(local, "WinGet"), ScratchAge);
        RemoveOldEntries(Path.Combine(CatalogService.CacheFolder, "Downloads"), ScratchAge);
        RemoveOldEntries(Path.Combine(temp, "Icons"), ScratchAge);
        RemoveOldEntries(temp, ScratchAge);
    }

    internal static void RemoveOldLogs(string folder, TimeSpan age)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var log in new DirectoryInfo(folder).EnumerateFiles("*.log", SearchOption.AllDirectories).Where(f => IsOld(f, age)).ToList())
                TryDelete(log);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Deletes the files and whole subfolders directly in <paramref name="folder"/> that are older than <paramref name="age"/>.</summary>
    internal static void RemoveOldEntries(string folder, TimeSpan age)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos().Where(e => IsOld(e, age)).ToList())
                TryDelete(entry);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // Created or changed, whichever is later: a folder's change time moves when something is added to it.
    private static bool IsOld(FileSystemInfo entry, TimeSpan age)
    {
        var touched = entry.CreationTimeUtc > entry.LastWriteTimeUtc ? entry.CreationTimeUtc : entry.LastWriteTimeUtc;
        return DateTime.UtcNow - touched > age;
    }

    private static void TryDelete(FileSystemInfo entry)
    {
        try
        {
            if (entry is DirectoryInfo directory)
            {
                DirectoryCopy.ClearReadOnlyRecursive(directory.FullName);
                directory.Delete(recursive: true);
            }
            else
            {
                entry.Attributes = FileAttributes.Normal;
                entry.Delete();
            }
        }
        // In use by this or another Packman window: it goes on a later start.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
