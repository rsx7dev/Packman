using System;
using System.IO;
using Packman.Helpers;
using Xunit;

namespace Packman.Tests;

public sealed class PackageIconTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("packman-icon-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void AChosenIconReplacesTheOneThere()
    {
        var icons = PsadtLayout.IconFolder(_root);
        Directory.CreateDirectory(icons);
        File.WriteAllText(Path.Combine(icons, "7-Zip_icon.png"), "old");
        var chosen = Path.Combine(_root, "new.jpg");
        File.WriteAllText(chosen, "new");

        var placed = PsadtLayout.ReplaceIcon(_root, chosen);

        Assert.Equal(placed, PsadtLayout.FindIcon(_root));
        Assert.Single(Directory.GetFiles(icons));
        Assert.Equal("new", File.ReadAllText(placed));
    }

    [Fact]
    public void AnIconThatIsNotPngOrJpegIsRefused()
    {
        var chosen = Path.Combine(_root, "app.ico");
        File.WriteAllText(chosen, "x");

        Assert.Throws<ArgumentException>(() => { PsadtLayout.ReplaceIcon(_root, chosen); });
    }
}
