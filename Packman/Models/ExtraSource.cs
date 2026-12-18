using System.IO;

namespace Packman.Models;

/// <summary>A file, folder or zip copied into the package's Files folder beside the main source.</summary>
public class ExtraSource
{
    public ExtraSource(string path)
    {
        Path = path;
        IsFolder = Directory.Exists(path);
        IsZip = !IsFolder && Helpers.ZipSource.IsZip(path);
    }

    public string Path { get; }
    public bool IsFolder { get; }
    public bool IsZip { get; }

    /// <summary>A zip only: extract it instead of copying the archive itself.</summary>
    public bool Unpack { get; set; }
}
