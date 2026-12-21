# <img src="docs/images/logo.svg" alt="" width="32" height="32" align="top"> PACKMAN

[![Latest Release](https://img.shields.io/github/v/release/rsx7dev/Packman?display_name=tag)](https://github.com/rsx7dev/Packman/releases/latest)
[![Build](https://github.com/rsx7dev/Packman/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/rsx7dev/Packman/actions/workflows/build.yml)
[![License: Apache-2.0](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](LICENSE)
[![Platform: Windows x64 | .NET 10](https://img.shields.io/badge/Windows_x64-.NET_10-512BD4)](https://dotnet.microsoft.com/download/dotnet/10.0)

A Windows desktop app that packages Win32 applications with the **PowerShell App Deployment
Toolkit (PSADT) v4** and publishes them to **Microsoft Intune**.

Point it at an MSI or EXE. Packman wraps it in a PSADT v4 package, lets you edit and test the
install locally or in Windows Sandbox, builds the `.intunewin` and publishes it to your tenant.

**Apache 2.0 · Works offline without tenant sign-in · No telemetry · SHA-256 verified** · [Website](https://rsx7dev.github.io/Packman/) · [Quick start](docs/HOWTO.md) · [Manual](docs/MANUAL.md)

[![Packman workflow demo — Create a PSADT v4 package from an installer](https://rsx7dev.github.io/Packman/assets/shots/create-dark.webp)](https://rsx7dev.github.io/Packman/#tour)

*Click the preview above to watch the 30-second workflow recording on the [website](https://rsx7dev.github.io/Packman/#tour). Sample data shown; no live tenant.*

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

## Install

### WinGet (manifest pending)

```powershell
winget install rsx7dev.Packman
```

> **Note:** The `microsoft/winget-pkgs` manifest for `rsx7dev.Packman` is prepared and pending
> submission/merge. Until it is live in WinGet, install with the MSI or portable ZIP below.

### Direct download (MSI or Portable ZIP)

- **Daily driver (Per-user MSI):** Download [`Packman-win-x64.msi`](https://github.com/rsx7dev/Packman/releases/latest/download/Packman-win-x64.msi)
  (or the versioned MSI from [GitHub Releases](https://github.com/rsx7dev/Packman/releases/latest)) and run it.
  Choose **Just for me** (no administrator needed, installs to `%LocalAppData%\Programs\Packman`) or **For all users** (`C:\Program Files\Packman`).
- **Quick evaluation (Portable ZIP):** Download `Packman-<version>-win-x64.zip` from
  [GitHub Releases](https://github.com/rsx7dev/Packman/releases/latest), extract it, and run `Packman.exe`
  offline in Windows Sandbox or any folder — no installer and no admin rights required.

Silent MSI install:

```powershell
msiexec /i Packman-win-x64.msi /qn              # just for me
msiexec /i Packman-win-x64.msi /qn ALLUSERS=1   # for all users
```

On first launch Packman asks one question: where your package folders live.
Then follow the [quick start](docs/HOWTO.md). Upgrading, uninstalling and all-users details are in
the [manual](docs/MANUAL.md#installing).

### Why SmartScreen warns & verify with `Get-FileHash`

Releases are not Authenticode code-signed yet, so Windows Defender SmartScreen may show an
**"Unknown publisher"** warning when you first run the MSI or `Packman.exe`. Every release asset
includes a matching `.sha256` checksum file built directly in GitHub Actions. Verify your download
in PowerShell before running it:

```powershell
# Compare the downloaded file's SHA-256 hash against the published .sha256 file
(Get-FileHash -Algorithm SHA256 .\Packman-1.3.0-win-x64.msi).Hash.ToLower()
Get-Content .\Packman-1.3.0-win-x64.msi.sha256
```

If the two 64-character hashes match, the file is identical to the GitHub Actions release build.

## Requirements

- 64-bit Windows 10, Windows 11 or Windows Server 2016 or later
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64)
- [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) for the script
  editor (included in Windows 11)
- An Intune license and Microsoft Graph permissions, only to publish and manage apps. Packaging
  works completely offline without signing in.

The PSADT v4 template is included. Microsoft's `IntuneWinAppUtil.exe` is downloaded from Microsoft
on your first publish (and its SHA-256 is verified). The full list, with network endpoints and what
remote testing and WinGet search need, is in the [manual](docs/MANUAL.md#before-you-start).

## Microsoft Graph permissions

Packaging, script editing, and local/Sandbox testing require **no sign-in and no Graph permissions**.
When you connect to Microsoft Intune, Packman uses progressive consent for interactive sign-in
(requesting read-only access first, and write/directory scopes only when you use a feature that
needs them), or an Entra app registration with a certificate.

### Interactive sign-in (delegated, requested on demand)

| When requested | Microsoft Graph scope | Purpose |
|---|---|---|
| Sign-in | `User.Read`, `DeviceManagementApps.Read.All` | Identify the signed-in user and list Win32 apps in Intune (read-only) |
| First publish or app edit | `DeviceManagementApps.ReadWrite.All` | Create/update Win32 apps, upload `.intunewin` content, edit detection rules and assignments |
| Opening Advanced / directory tools | `Group.Read.All`, `GroupMember.ReadWrite.All`, `Device.Read.All`, `User.ReadBasic.All` | Inspect device group memberships, bulk add PCs to groups, and manage assigned group members |
| Per-package group creation (optional) | `Group.ReadWrite.All` | Create a new Entra group per package at publish time (only requested if enabled in Settings) |

### App registration (application permissions, granted up front)

| Microsoft Graph permission | Purpose |
|---|---|
| `DeviceManagementApps.ReadWrite.All` | List, publish, update and manage Intune Win32 apps and assignments |
| `Group.Create` | Create per-package Entra groups (narrower than `Group.ReadWrite.All`; manages only groups it created) |
| `Group.Read.All`, `GroupMember.ReadWrite.All` | Resolve groups and manage group membership |
| `Device.Read.All`, `User.ReadBasic.All` | Resolve devices and users in directory tools and deployment reports |

See [Authentication in the manual](docs/MANUAL.md#authentication) for setup steps and least-privilege notes.

## How Packman compares

An objective look at how Packman fits alongside other PSADT / Intune packaging tools:

| Tool | License / Price | PSADT v4 native | Intune Win32 upload | Offline / Sandbox mode | Interface | Open source |
|---|---|---|---|---|---|---|
| **Packman** | Apache 2.0 (Free) | Yes (bundled 4.1.8) | Yes (direct via Graph) | Yes (offline packaging + Windows Sandbox test) | Windows desktop GUI (WPF) | Yes |
| **Master Packager (Free / Pro)** | Freemium (Free Community / Paid Pro) | Yes (via Master Wrapper) | Via Master Packager Toolbox | Yes (desktop app) | Windows desktop GUI (MSI editor + wrapper) | No |
| **Packwright** | Commercial | Yes (PSADT workflow) | Yes (Intune deployment) | Workspace / repository managed | Web / platform workspace | No |
| **EZADT** | LGPL-3.0 (Free) | Yes (bundles PSADT) | No (generates `.intunewin` & commands to paste) | Yes (runs locally in browser, no tenant sign-in) | Browser web wizard (GUI) | Yes |

*Choose Master Packager if you also need a full MSI/MST table editor or repackager; Packwright if you want a managed commercial package repository; EZADT if you want a zero-install browser wizard without Intune sign-in; Packman if you want a free, open-source Windows desktop app focused on PSADT v4 packaging, testing, and direct Intune publishing.*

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
