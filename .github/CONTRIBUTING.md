# Contributing to Packman

Packman is a Windows desktop application for preparing PSADT packages and managing Win32 applications in Intune. The community edition includes the workflows documented in the [manual](../docs/MANUAL.md). See [Community and Pro](../README.md#community-and-pro) for the boundary between community work and planned commercial integrations.

## Build and validate

Use Windows with the .NET 10 SDK. Visual Studio is optional.

```powershell
dotnet restore Packman.sln
dotnet build Packman.sln -c Release --no-restore
dotnet run --project Packman/Packman.csproj
```

The repository has no automated test suite. CI restores, builds and publishes the application on
`windows-latest`, then launches the packaged build and checks that it opens a window and closes
cleanly. Everything else is validated by hand, so say in the pull request what you exercised and
how.

The repository's NuGet feed is the vendored `packages/` directory, plus nuget.org for the packages listed in `third-party/nuget-external.json`. Keep package references and the vendored feed in sync when changing dependencies. Preserve their licenses and notices, and do not vendor a package whose terms do not allow redistribution.

## Documentation screenshots

The screenshots in `docs/images` and on the website show sample data (Contoso Reader 4.2.0,
TEST-PC-01), never a live tenant. When a screen changes, capture it again on Windows at 100%
display scaling with the same sample data, in the theme named in the file name, and describe the
image in its alt text.

## Offline builds

`NuGet.config` at the repo root points restore at `packages/`, a folder of `.nupkg`
files checked into the repo — the project's dependency closure, transitive
packages included. The config opens with `<clear />`, so restore ignores any feed
configured on the machine.

One package is not vendored: `Microsoft.Management.Infrastructure.Runtime.Win`, whose
Microsoft license terms do not allow this repository to redistribute it. `NuGet.config`
maps that package alone to nuget.org, and `third-party/nuget-external.json` records its
version and SHA-256. The first restore on a machine therefore needs nuget.org once;
after that the package is in the machine's NuGet cache and the build works with no
network access. To prepare a machine that is never online, copy that `.nupkg` into its
NuGet cache or a local feed of its own.

The .NET 10 SDK and the WebView2 Runtime from [Requirements](../README.md#requirements) still have
to be installed on the machine; neither ships as a NuGet package.

### Publishing offline

`packages/` also carries the `win-x64` runtime packs, so both publish modes work with
no network:

```bash
dotnet publish Packman/Packman.csproj -r win-x64 --self-contained false -c Release
```

```bash
dotnet publish Packman/Packman.csproj -r win-x64 --self-contained true -c Release
```

Self-contained produces a ~170 MB folder that needs no .NET install on the target. It
pulls in the ASP.NET Core runtime pack as well as the desktop one, because
`System.Management.Automation` carries a framework reference to `Microsoft.AspNetCore.App`.

Only `win-x64` is vendored. Another RID (`win-arm64`, `win-x86`) means re-vendoring
with that RID in the restore command below.

### Adding or updating a package

Do it somewhere with internet, then re-vendor:

```powershell
$feed = "https://api.nuget.org/v3/index.json"
dotnet restore Packman.sln --source $feed --packages .\obj\pkgstage
dotnet restore Packman\Packman.csproj -r win-x64 --source $feed --packages .\obj\pkgstage
Get-ChildItem .\obj\pkgstage -Recurse -Filter *.nupkg | Copy-Item -Destination .\packages
```

`--source` bypasses the offline config for those commands. The second restore is what
picks up the runtime packs — skip it and publishing breaks offline while building still
works, which is an easy thing not to notice.

Leave out any package whose license does not allow redistribution: add it to
`third-party/nuget-external.json` and map it to nuget.org in `NuGet.config` instead.

Commit the new `.nupkg` files together with the `.csproj` change, then confirm the
result still works with no network:

```bash
dotnet restore Packman.sln --force
```

## Releases

1. Move the `[Unreleased]` entries in [CHANGELOG.md](../CHANGELOG.md) under a new version heading.
2. Tag the commit `v<major>.<minor>.<patch>` (a `-suffix` such as `-beta.1` makes a pre-release)
   and push the tag. The version comes from the tag; `Packman.csproj` is not edited.
3. The `release` job in `.github/workflows/build.yml` builds with that version, signs
   `Packman.exe` and `Packman.dll`, builds and signs the installer from `installer/`, and creates
   a GitHub Release with `Packman-<version>-win-x64.msi`, `Packman-<version>-win-x64.zip`, their
   `.sha256` files and generated notes.

The installer is built with the [WiX Toolset](https://wixtoolset.org/) 6.0.2, restored from
nuget.org by `installer/NuGet.config` only when the installer is built; it is a build tool and no
part of it ships. WiX asks organizations that earn money with it to pay its
[Open Source Maintenance Fee](https://wixtoolset.org/osmf/). To build and test the installer
yourself, from an elevated PowerShell on a computer without Packman installed:

```powershell
dotnet publish Packman/Packman.csproj -c Release --self-contained false -o artifacts/Packman
dotnet build installer/Packman.wixproj -c Release -p:AppDir=$PWD\artifacts\Packman -p:Version=1.2.0 -o artifacts/installer
dotnet build installer/Packman.wixproj -c Release -p:AppDir=$PWD\artifacts\Packman -p:Version=99.0.0 --no-incremental -o artifacts/installer-upgrade
installer/Test-Installer.ps1 -Msi artifacts/installer/Packman-1.2.0-win-x64.msi -UpgradeMsi artifacts/installer-upgrade/Packman-99.0.0-win-x64.msi
```

Signing needs two repository secrets: `SIGNING_CERT_PFX_BASE64` (the code-signing PFX, base64) and
`SIGNING_CERT_PASSWORD`. Without them the job fails rather than publish unsigned files. The workflow
comment shows the Azure Trusted Signing alternative.

## Project layout

.NET 10 / WPF (`net10.0-windows`), MVVM, no DI container. Authentication via MSAL with the
Windows broker. Intune access over the Microsoft Graph beta endpoint
(`deviceAppManagement/mobileApps`). Remote testing over PowerShell remoting
(`System.Management.Automation`). Script editing hosted in WebView2 with Monaco.

```text
Packman/
  Models/         settings, application info, detection rules, groups, return codes
  Services/       PSADT generation, upgrade, code signing, remote test, detection
                  discovery, syntax validation, settings, theme, logging
    Intune/       Graph client and upload pipeline (blob upload, detection rules,
                  assignments, supersedence, advanced directory lookups)
  ViewModels/     one per screen and wizard step, plus the shared publish overlay
                  and editor session
  Views/          XAML screens and wizard steps
    Controls/     shared headings, assignment picker, return-code editor, publishing
                  status, and six focused Settings sections and the package layout editor
  Helpers/        the PSADT script editor (PsadtScript), package paths, MSI/EXE
                  metadata, icon extraction, converters
  Themes/         light/dark palettes, styles, icons
  Fonts/          embedded UI fonts
  MonacoEditor/   the editor host page and Monaco assets
  PSADT/          bundled PSADT v4 template (script and runtime)
docs/             the manual and the documentation screenshots
installer/        the MSI (WiX), its test and the release signing script
packages/         vendored .nupkg files for restore without nuget.org
site/             the project website (static files)
.github/workflows/build.yml   restore, build, app startup and installer test on windows-latest; signed releases from v* tags
```

## Making a change

For a bug, explain what you did, what happened and what you expected. For a larger feature, describe the packaging problem in an issue before building a new workflow.

Keep view state in view models, reusable behavior in services and shared appearance in `Themes/Styles.xaml`. Reuse the existing controls and dependency patterns. Avoid putting Graph calls or packaging logic in XAML event handlers.

Exercise by hand any behavior that can lose edits, alter generated scripts, change Graph payloads or affect cancellation and cleanup. For UI changes, inspect both themes with realistic long names and the minimum window size. Include validation results in the pull request and update the [manual](../docs/MANUAL.md) when the workflow or a label changes.

Use a test tenant and disposable Windows device for deployment validation. Remove access tokens, certificate material, tenant identifiers and personal information from example files, screenshots and logs submitted publicly. Report vulnerabilities privately as described in [SECURITY.md](SECURITY.md).

## License and commercial work

Contributions to this repository are provided under its existing [Apache 2.0 license](../LICENSE). Bundled dependencies retain their own terms. Paid integration implementations are maintained separately; the public core and its documented extension contracts remain usable without a commercial subscription.

The planned Pro products are not required to build or run the community app. Do not add unavailable paid actions to community navigation or publish proprietary integration code here.
