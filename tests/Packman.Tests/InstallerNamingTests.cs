using Packman.Helpers;
using Packman.Models;
using Packman.Services;
using Xunit;

namespace Packman.Tests;

/// <summary>
/// What Packman fills in from an installer: names without the version they repeat, vendors
/// without e-mail addresses, and versions written the way the vendor publishes them.
/// </summary>
public sealed class InstallerNamingTests
{
    [Theory]
    [InlineData("7-Zip 24.09 (x64 edition)", "24.09.00.0", "7-Zip (x64 edition)")]
    [InlineData("Notepad++ v8.7.1", "8.7.1", "Notepad++")]
    [InlineData("PuTTY release 0.83 (64-bit)", "0.83.0.0", "PuTTY release (64-bit)")]
    [InlineData("Microsoft Office 2019", "16.0.1", "Microsoft Office 2019")]
    [InlineData("Tool 2.0", "3.1", "Tool 2.0")]
    [InlineData("24.09", "24.09", "24.09")]
    [InlineData("Plain Name", "", "Plain Name")]
    public void NameLosesOnlyTheVersionItRepeats(string name, string version, string expected) =>
        Assert.Equal(expected, MetadataExtractor.StripVersion(name, version));

    [Theory]
    [InlineData("Don HO don.h@free.fr", "Don HO")]
    [InlineData("Contoso Ltd. <support@contoso.com>", "Contoso Ltd.")]
    [InlineData("Fabrikam (https://fabrikam.example)", "Fabrikam")]
    [InlineData("Igor Pavlov", "Igor Pavlov")]
    [InlineData("info@vendor.com", "info@vendor.com")]
    public void VendorLosesContactDetails(string company, string expected) =>
        Assert.Equal(expected, MetadataExtractor.CleanCompanyName(company));

    [Theory]
    [InlineData("8.71", "npp.8.7.1.Installer.x64.exe", "8.7.1")]
    [InlineData("8.7.1", "npp.8.7.1.Installer.x64.exe", "8.7.1")]
    [InlineData("24.09", "7z2409-x64.exe", "24.09")]
    [InlineData("1.2.3", "app-4.5.6.exe", "1.2.3")]
    [InlineData("", "app-4.5.6.exe", "4.5.6")]
    public void VersionPrefersTheDottedFormOfTheSameNumber(string productVersion, string file, string expected) =>
        Assert.Equal(expected, MetadataExtractor.PickVersion(productVersion, file));

    [Fact]
    public void CertainDetectionsCarryASilentSetForInstallAndUninstall()
    {
        foreach (var name in new[] { "Inno Setup", "NSIS (Nullsoft)", "WiX Burn" })
        {
            var kind = Assert.Single(InstallerCatalog.Kinds, k => k.Name == name);
            Assert.Contains(kind.Switches, s => s.Recommended && !s.Uninstall);
            Assert.Contains(kind.Switches, s => s.Recommended && s.Uninstall);
            Assert.DoesNotContain(kind.Switches, s => s.Recommended && s.MustBeLast);
        }
    }

    [Fact]
    public void UpdatedTextComparesUtcWithUtc()
    {
        var app = new IntuneApplication { LastModified = DateTime.UtcNow.AddMinutes(-2) };
        Assert.Equal("2 min ago", app.UpdatedText);
        // A local time of the same instant reads the same.
        Assert.Equal("2 min ago", new IntuneApplication { LastModified = app.LastModified.ToLocalTime() }.UpdatedText);
        Assert.Equal(DateTimeKind.Local, app.LastModifiedLocal.Kind);
    }
}
