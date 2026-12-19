# <img src="docs/images/logo.svg" alt="" width="32" height="32" align="top"> PACKMAN

A Windows desktop app that packages Win32 applications with the **PowerShell App Deployment
Toolkit (PSADT) v4** and publishes them to **Microsoft Intune**.

Point it at an MSI or EXE. Packman wraps it in a PSADT v4 package, lets you edit and test the
install, builds the `.intunewin` and publishes it to your tenant.

**Free and open source · Apache 2.0 · Windows / .NET 10** · [Website](https://rsx7dev.github.io/Packman/) · [Quick start](docs/HOWTO.md) · [Manual](docs/MANUAL.md)

![Create package page with the sample installer Contoso Reader 4.2.0 selected](docs/images/create-package-light.png)

The screenshot shows sample data.

## Features

- **Package**: create a PSADT v4 package from an MSI, EXE, folder or zip, or search WinGet. Name,
  vendor, version and icon are read from the installer.
- **Edit**: a built-in script editor with PSADT v4 and PowerShell IntelliSense, a searchable
  function list, ready-made `psadt-` steps and warnings as you type.
- **Test**: run the package on a real machine, on this computer or in Windows Sandbox, with the
  same command line Intune uses and the PSADT log streamed live.
- **Publish**: build the `.intunewin`, optionally sign the scripts, and upload to Intune with
  detection rules, requirements, return codes, assignments and supersedence.
- **Upgrade**: carry an existing package forward to a new version, script edits included.
- **Manage**: browse the apps in your tenant, see deployment status per device, and edit
  detection rules, assignments and group members.

The [manual](docs/MANUAL.md) explains every screen, and lists
[what Packman cannot do](docs/MANUAL.md#what-packman-cannot-do).

## Requirements

- 64-bit Windows 10, Windows 11 or Windows Server 2016 or later
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64)
- [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) for the script
  editor (included in Windows 11)
- An Intune license and Microsoft Graph permissions, only to publish and manage apps. Packaging
  works without signing in.

The PSADT v4 template is included. Microsoft's `IntuneWinAppUtil.exe` is downloaded from Microsoft
on your first publish. The full list, with the network endpoints and what remote testing and
WinGet search need, is in the [manual](docs/MANUAL.md#before-you-start).

## Install

Download `Packman-<version>-win-x64.msi` from the
[releases page](https://github.com/rsx7dev/Packman/releases) and run it. Choose **Just for me**
(no administrator needed) or **For all users**. Silent install:

```powershell
msiexec /i Packman-<version>-win-x64.msi /qn              # just for me
msiexec /i Packman-<version>-win-x64.msi /qn ALLUSERS=1   # for all users
```

A zip that runs without installing is on the same page, and each download has a `.sha256`
checksum beside it. Releases are not code-signed yet, so Windows SmartScreen may warn when you run
the installer. On first launch Packman asks one question: where your package folders live.
Then follow the [quick start](docs/HOWTO.md). Upgrading, uninstalling and the all-users details
are in the [manual](docs/MANUAL.md#installing).

## Build from source

On Windows, with Git and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

```powershell
git clone https://github.com/rsx7dev/Packman.git
cd Packman
dotnet run --project src/Packman/Packman.csproj
```

[CONTRIBUTING.md](.github/CONTRIBUTING.md) covers the project layout, the installer and releases.

## Documentation

- [Quick start](docs/HOWTO.md): five steps from installer to published app
- [Manual](docs/MANUAL.md): every screen and setting, authentication and troubleshooting
- [Changelog](CHANGELOG.md)
- [Contributing](.github/CONTRIBUTING.md), [Code of conduct](.github/CODE_OF_CONDUCT.md) and
  [Security](.github/SECURITY.md) (report a vulnerability privately)

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by
[SignPath Foundation](https://signpath.org/). Packman has applied to this program; until the
application is approved, releases are unsigned and ship with SHA-256 checksums.

- **Committers and reviewers:** [rsx7dev](https://github.com/rsx7dev)
- **Approvers:** [rsx7dev](https://github.com/rsx7dev)

Release files are built from a version tag in this repository by the
[GitHub Actions workflow](.github/workflows/build.yml), and every release is approved by hand before it is signed.

**Privacy policy:** This program will not transfer any information to other networked systems
unless specifically requested by the user or the person installing or operating it. Packman
connects to Microsoft sign-in, Microsoft Graph and Azure Blob Storage for the tenant you sign in
to, and downloads Microsoft's content prep tool from GitHub on your first publish; a WinGet search
or download runs the winget client on your computer. There is no telemetry.

## License

[Apache License 2.0](LICENSE). Copyright 2026 [rsx7dev](https://github.com/rsx7dev), who created
and maintains Packman. Bundled components keep their own terms; see the
[third-party notices](THIRD-PARTY-NOTICES.md).
