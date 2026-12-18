# PACKMAN

A Windows desktop app for packaging Win32 applications with the **PowerShell App
Deployment Toolkit (PSADT) v4** and publishing them to **Microsoft Intune**.

Point Packman at an installer (MSI or EXE). It reads the file's metadata, wraps it in a PSADT v4
package on your share, lets you edit the deploy script, test the install on a real machine, builds
the `.intunewin`, and publishes it to your tenant over Microsoft Graph — detection rules,
requirements, return codes, group assignment, code signing and supersedence included.

**Community edition · Apache 2.0 · Windows / .NET 10**

In a hurry? [HOWTO.md](docs/HOWTO.md) is the five-step quick start, and the [manual](docs/MANUAL.md)
explains every screen. See [Contributing](.github/CONTRIBUTING.md), [the Community / Pro roadmap](#community-and-pro)
and [private security reporting](.github/SECURITY.md).
Existing packaging and Intune workflows stay in the free community edition. Key Vault authentication,
WDAC catalog generation and GitLab pipelines are planned commercial integrations.

![Create package page on the Package step in the light theme, with the sample installer Contoso Reader 4.2.0 selected](docs/images/create-package-light.png)

<details>
<summary>Application deployment in the dark theme</summary>

![Deployment tab of the Contoso Reader application detail page in the dark theme, with command lines, a detection rule, requirements, assignment groups and sample deployment status](docs/images/application-deployment-dark.png)

</details>

The screenshots show sample data; they do not show a live tenant deployment.

---

## Contents

- [Features](#features)
- [Requirements](#requirements)
- [Get started](#get-started)
- [Documentation](#documentation)
- [Limits](#limits)
- [Community and Pro](#community-and-pro)
- [Code signing policy](#code-signing-policy)
- [License](#license)

---

## Features

Each area links to the part of the [manual](docs/MANUAL.md) that explains it.

### Packaging

- Create a PSADT v4 package from an **MSI** or **EXE** — browse, drag and drop the file, or
  search **WinGet** and let the winget client download it. The source can also be a whole
  **folder** or a **zip**, with extra files copied in beside it. Name,
  manufacturer, version, icon and (for an MSI) the product code are read straight out of the
  installer, and every field stays editable. See [Creating a package](docs/MANUAL.md#creating-a-package).
- Architecture (x64 / x86) and install context (System / User) are written into the script, along
  with the vendor, name, version and script date, and the install and uninstall calls: `Start-ADTMsiProcess`
  for an MSI, `Start-ADTProcess` with silent-switch placeholders for an EXE.
- `Application/` and `Intune/` per version, an optional `Icon/` and any extra folders you choose,
  under a folder name format you set (`%vendor%_%appName%` by default). See [Package layout](docs/MANUAL.md#package-layout).
- **Upgrade** an existing package to a new version: the old package is copied forward with your
  script edits, the new installer is swapped in and the metadata refreshed. See
  [Upgrading a package](docs/MANUAL.md#upgrading-a-package-to-a-new-version).

### Script editing

- A built-in **Monaco editor** (WebView2) with a package file tree, tabs, search across file names
  and contents, change detection and Ctrl+S save.
- **PSADT v4 IntelliSense** — completions, hover documentation, signature help and a searchable
  function picker from the bundled function catalog, plus PowerShell's own commands, parameter
  values, variables and ready-made `psadt-` steps.
- **Script advice** as you type: syntax errors, PSADT 3 names, unknown functions and parameters,
  and deferral settings that Intune would retry at once, with quick fixes. The usual IDE shortcuts
  work. Nothing in the script is ever executed. See
  [Editing the deploy script](docs/MANUAL.md#editing-the-deploy-script).

### Testing

- **Remote test** a package on a real machine over WinRM or PsExec, on this computer with no WinRM (enter `localhost`), or in a disposable Windows Sandbox, before anything reaches Intune, as
  `NT AUTHORITY\SYSTEM` or in the logged-on user's session, with the same command line Intune runs and
  the PSADT log streamed live.
- After a successful install, Packman proposes a **detection rule** from the executable that was
  actually installed. See [Remote testing](docs/MANUAL.md#remote-testing).

### Publishing

- Builds the `.intunewin` with Microsoft's `IntuneWinAppUtil.exe`, optionally Authenticode-signs the
  PowerShell scripts with a certificate from the Windows store, creates the Win32 app in Intune, uploads
  the encrypted content and assigns your groups.
- Detection rules (file, version, file date in your own time zone, registry, MSI product code),
  requirements, return codes, restart behavior, a PSADT deploy mode picker, per-group assignment
  intent, optional per-package install and uninstall groups, and opt-in supersedence.
- Cancel mid-upload, a per-upload log file and an `Intune\packman.id` link file in the package
  folder. See [Publishing to Intune](docs/MANUAL.md#publishing-to-intune) and
  [Upload to Intune (standalone)](docs/MANUAL.md#upload-to-intune-standalone).

### Tenant management

- Browse the Win32 apps in your tenant with search, filters, sorting and paging, and open an app to
  see its deployment status, devices, package source check, and command lines. See
  [Applications](docs/MANUAL.md#applications--browsing-your-tenant).
- Edit detection rules and assignments on a published app, manage group members, export device
  status to CSV, and delete an app with an explicit confirmation.
- **Advanced** directory tools: bulk-add PCs to a group, list a PC's groups, and list every app
  targeting a group. See [Advanced](docs/MANUAL.md#advanced--directory-tools).

### Application-wide

- Interactive (browser) sign-in or app registration with a certificate, both through MSAL. A
  connection test checks read access and the write permission publishing needs, without changing
  anything. See [Authentication](docs/MANUAL.md#authentication).
- Dark, Light or System theme; crash and error logging to disk.

---

## Requirements

| Requirement | Details |
|---|---|
| **OS** | 64-bit (x64) Windows that .NET 10 supports: Windows 10, Windows 11, or Windows Server 2016 or later |
| **Runtime** | [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0), x64. The installer checks for it and stops with a message when it is missing. To build from source, the .NET 10 SDK instead |
| **Editor host** | Microsoft Edge [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/), for the in-app script editor. Windows 11 includes it; on Windows 10 or Windows Server it may need installing. Without it the editor falls back to opening the script in your own editor |
| **PSADT v4 template** | Included: PSADT 4.1.8 with its runtime, in `PSADT/` beside `Packman.exe`. Set a path in Settings only to use your own (PSADT 4.0 to 4.2) |
| **Content prep tool** | `IntuneWinAppUtil.exe` 1.8.7 (Microsoft Win32 Content Prep Tool). Not included, because Microsoft's terms do not allow redistributing it: Packman downloads it from Microsoft's repository on your first publish and checks its SHA-256. Set a path in Settings only to use your own |
| **Tenant** | An active Microsoft Intune license and Microsoft Graph permissions for the selected [authentication mode](docs/MANUAL.md#authentication). Needed to publish and manage apps; packaging works without signing in |
| **Network** | `login.microsoftonline.com` and `graph.microsoft.com` to sign in and publish, Azure Blob Storage (`*.blob.core.windows.net`) for the content upload, and `raw.githubusercontent.com` once, for the content prep tool download |
| **WinGet search (optional)** | The `winget` client (App Installer). Windows 10 and 11 include it; on Windows Server it may need installing. Only **Get the installer from WinGet** uses it |
| **Remote test (optional)** | A test machine with WinRM enabled and reachable, and administrative rights on it (the package is staged over the `C$` admin share). Or this computer: enter `localhost`, no WinRM, one administrator prompt per run. Without WinRM on the target, use your own Sysinternals PsExec (not included). Without a test machine, use Windows Sandbox (Windows Pro, Enterprise or Education) |

---

## Get started

### Download a release

Install the runtimes listed under [Requirements](#requirements), then download
`Packman-<version>-win-x64.msi` from the newest release on the
[releases page](https://github.com/rsx7dev/Packman/releases) and run it. Setup asks who
Packman is for:

| Choice | Installs to | Administrator | Silent install |
|---|---|---|---|
| **Just for me** (default) | `%LocalAppData%\Programs\Packman` | Not needed | `msiexec /i Packman-<version>-win-x64.msi /qn` |
| **For all users**, for a shared server or packaging computer | `C:\Program Files\Packman` | Needed | `msiexec /i Packman-<version>-win-x64.msi /qn ALLUSERS=1` |

Either way each person keeps their own settings, sign-in and logs under `%LocalAppData%\Packman`;
uninstalling leaves that folder alone. A newer installer upgrades in place and stays where the
earlier one was installed; a silent upgrade of an all-users install needs `ALLUSERS=1` again, and
setup stops with a message instead of installing a second copy the other way. Remove Packman
under **Settings ▸ Apps ▸ Installed apps** in Windows, or with
`msiexec /x Packman-<version>-win-x64.msi /qn`. See
[Where things live on disk](docs/MANUAL.md#where-things-live-on-disk).

The same release has `Packman-<version>-win-x64.zip` for running without installing: extract the
entire archive and launch `Packman.exe`. A `.sha256` file beside each download
holds its checksum. Releases are not Authenticode-signed yet, so Windows SmartScreen may warn when
you run the installer: compare `Get-FileHash -Algorithm SHA256` of the download with that file
first. On first launch Packman asks only for the folder to write packages to; the PSADT
template is included, and `IntuneWinAppUtil.exe` is downloaded from Microsoft on your first publish.

Successful [Windows CI runs](https://github.com/rsx7dev/Packman/actions/workflows/build.yml) also
provide **Packman-community-windows** and **Packman-installer-windows** artifacts. Those are
development builds, not releases.

### Build and run from source

On Windows, with Git and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

```powershell
git clone https://github.com/rsx7dev/Packman.git
cd Packman
dotnet build Packman.sln
dotnet run --project Packman/Packman.csproj
```

Or open `Packman.sln` in a Visual Studio installation with .NET 10 support and run. The first
build restores its NuGet packages from nuget.org. [CONTRIBUTING.md](.github/CONTRIBUTING.md)
covers building the installer.

### Package your first app

On first launch Packman asks one question: where your package folders live. Then follow
[HOWTO.md](docs/HOWTO.md): set up once, generate the package, fix the script, test it on a real machine
and publish.

---

## Documentation

- [HOWTO.md](docs/HOWTO.md) — the five-step quick start from installer to published app.
- [Manual](docs/MANUAL.md) — every screen and setting:
  - [First-run setup](docs/MANUAL.md#first-run-setup--the-settings-page) and
    [Authentication](docs/MANUAL.md#authentication), including a
    [dedicated app registration](docs/MANUAL.md#dedicated-app-registration)
  - [Creating a package](docs/MANUAL.md#creating-a-package) and
    [editing the deploy script](docs/MANUAL.md#editing-the-deploy-script)
  - [Remote testing](docs/MANUAL.md#remote-testing)
  - [Publishing to Intune](docs/MANUAL.md#publishing-to-intune) and
    [upgrading a package](docs/MANUAL.md#upgrading-a-package-to-a-new-version)
  - [Applications](docs/MANUAL.md#applications--browsing-your-tenant) and the
    [Advanced directory tools](docs/MANUAL.md#advanced--directory-tools)
  - [Where things live on disk](docs/MANUAL.md#where-things-live-on-disk) and
    [Troubleshooting](docs/MANUAL.md#troubleshooting)
- [CONTRIBUTING.md](.github/CONTRIBUTING.md) — build, project layout and releases.
- [CHANGELOG.md](CHANGELOG.md) — what changed in each version.
- [SECURITY.md](.github/SECURITY.md) — how to report a vulnerability privately.
- [CODE_OF_CONDUCT.md](.github/CODE_OF_CONDUCT.md) — what is expected of everyone taking part.
- [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) — licenses of bundled components.

---

## Limits

Packman is Windows-only and handles Win32 LOB apps packaged with PSADT v4. It cannot upload a
bare `.intunewin`, edits only detection rules and assignments on a
published app, and has no CLI or background sync. The full list is in
[What Packman cannot do](docs/MANUAL.md#what-packman-cannot-do).

---

## Community and Pro

Packman Community is the Apache 2.0 desktop application in this repository: PSADT packaging, script
editing, remote testing, local certificate authentication and signing, and the Intune management
workflows. None of it needs a subscription, and no existing community feature will move behind a
payment requirement.

Three commercial integrations are planned, in this order. They are not available today, and
release dates, pricing and licensing will be announced separately.

| Priority | Pro integration | Intended outcome |
| --- | --- | --- |
| 1 | Key Vault authentication | Use centrally managed credentials and certificates for Intune authentication and signing, with clear access and expiry feedback. |
| 2 | WDAC catalog generation | Capture the installed files, generate and sign a catalog, validate its coverage and export deployment evidence for App Control for Business. |
| 3 | GitLab pipelines | Connect package source to a build, test and publish pipeline that promotes the exact tested package. |

Commercial implementations live in a separate private codebase and build on the public services
rather than forking the community app.

---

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

---

## License

[Apache License 2.0](LICENSE) — Copyright 2026 [rsx7dev](https://github.com/rsx7dev). Bundled components retain their own terms; see [third-party notices](THIRD-PARTY-NOTICES.md).

Packman is created and maintained by [rsx7dev](https://github.com/rsx7dev).
