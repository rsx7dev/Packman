# Packman manual

The complete guide to setting up Packman, packaging an installer, testing the package on a real
machine and publishing it to Microsoft Intune. For the shortest path, start with the
[quick start](HOWTO.md).

Screenshots in this manual are native Windows renders with sample data (Contoso Reader, TEST-PC-01);
they do not show a live tenant or a real deployment.

## Contents

- [Before you start](#before-you-start)
- [First-run setup — the Settings page](#first-run-setup--the-settings-page)
  - [Authentication](#authentication)
  - [Dedicated app registration](#dedicated-app-registration)
  - [Code signing](#code-signing-optional)
- [Creating a package](#creating-a-package)
- [Editing the deploy script](#editing-the-deploy-script)
  - [The Functions picker](#the-functions-picker)
- [Remote testing](#remote-testing)
  - [Choosing where to test](#choosing-where-to-test)
- [Publishing to Intune](#publishing-to-intune)
  - [How the content upload works, for small and large packages](#how-the-content-upload-works-for-small-and-large-packages)
- [Catalog — starting from a known app](#catalog--starting-from-a-known-app)
- [Upgrading a package to a new version](#upgrading-a-package-to-a-new-version)
- [Upload to Intune (standalone)](#upload-to-intune-standalone)
- [Applications — browsing your tenant](#applications--browsing-your-tenant)
- [Advanced — directory tools](#advanced--directory-tools)
- [Where things live on disk](#where-things-live-on-disk)
- [What Packman cannot do](#what-packman-cannot-do)
- [Troubleshooting](#troubleshooting)
- [License and security reporting](#license-and-security-reporting)

## Before you start

| Requirement | Details |
|---|---|
| **OS** | 64-bit (x64) Windows that .NET 10 supports: Windows 10, Windows 11, or Windows Server 2016 or later |
| **Runtime** | [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0), x64. The installer checks for it and stops with a message when it is missing. To build from source, the .NET 10 SDK instead |
| **Editor host** | Microsoft Edge [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/), for the in-app script editor. Windows 11 includes it; on Windows 10 or Windows Server it may need installing. Without it the editor falls back to opening the script in your own editor |
| **PSADT v4 template** | Included: PSADT 4.1.8 with its runtime, in `PSADT/` beside `Packman.exe`. Set a path in Settings only to use your own (PSADT 4.0 to 4.2) |
| **Content prep tool** | `IntuneWinAppUtil.exe` 1.8.7 (Microsoft Win32 Content Prep Tool). Not included, because Microsoft's terms do not allow redistributing it: Packman downloads it from Microsoft's repository on your first publish and checks its SHA-256. Set a path in Settings only to use your own |
| **Tenant** | An active Microsoft Intune license and Microsoft Graph permissions for the selected [authentication mode](#authentication). Needed to publish and manage apps; packaging works without signing in |
| **Network** | `login.microsoftonline.com` and `graph.microsoft.com` to sign in and publish, Azure Blob Storage (`*.blob.core.windows.net`) for the content upload, and `raw.githubusercontent.com` once, for the content prep tool download. The **Catalog** page also reads `raw.githubusercontent.com` and downloads installers from each publisher's own address |
| **WinGet search (optional)** | The `winget` client (App Installer). Windows 10 and 11 include it; on Windows Server it may need installing. Only **Get the installer from WinGet** uses it |
| **Remote test (optional)** | A test machine with WinRM enabled and reachable, and administrative rights on it (the package is staged over the `C$` admin share). Or this computer: enter `localhost`, no WinRM, one administrator prompt per run. Without WinRM on the target, use your own Sysinternals PsExec (not included). Without a test machine, use Windows Sandbox (Windows Pro, Enterprise or Education) |

### Installing

Install the runtimes listed above, then download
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
[Where things live on disk](#where-things-live-on-disk).

The same release has `Packman-<version>-win-x64.zip` for running without installing: extract the
entire archive and launch `Packman.exe`. A `.sha256` file beside each download
holds its checksum. Releases are not Authenticode-signed yet, so Windows SmartScreen may warn when
you run the installer: compare `Get-FileHash -Algorithm SHA256` of the download with that file
first. On first launch Packman asks only for the folder to write packages to; the PSADT
template is included, and `IntuneWinAppUtil.exe` is downloaded from Microsoft on your first publish.

Successful [Windows CI runs](https://github.com/rsx7dev/Packman/actions/workflows/build.yml) also
provide **Packman-community-windows** and **Packman-installer-windows** artifacts. Those are
development builds, not releases.

To build and run from source, see the [README](../README.md#build-from-source).
[HOWTO.md](HOWTO.md) walks through the first package.

---

## First-run setup — the Settings page

On first launch, until the packages folder is set, Packman opens a short setup instead of
the main window: **Packages folder**, the folder every package is written to (a network share or a
local folder). **Get started** checks it: the folder must exist (a write test creates and deletes a
temp folder with a file in it; a folder you cannot write to only warns that packages cannot be
built there). It is saved, the main
window opens, and setup is not shown again. Closing it unfinished ends the app.

**PSADT template** is optional. **Built-in** uses the template that comes with Packman. **My own**
takes a PSADT v4 template with your own config, branding or strings: its folder, or a zip, which
Packman unpacks into `%LocalAppData%\Packman\Templates`. A v3 template or a zip without
`Invoke-AppDeployToolkit.ps1` is refused. The choice is saved as **PSADT template path** in Settings.

Nothing else is asked. The built-in PSADT v4 template (PSADT 4.1.8 with its runtime, in `PSADT\Application`
beside `Packman.exe`) is included. `IntuneWinAppUtil.exe` 1.8.7 is not, because Microsoft's license
terms do not allow redistributing it: Packman downloads it from Microsoft's repository on your first
publish, checks its SHA-256 and keeps it in `%LocalAppData%\Packman\Tools`. Both are
used while **PSADT template path** and **IntuneWinAppUtil path** are empty. Connect to Intune,
choose package folders and change any path in Settings when you need to.

Until you dismiss it, the **Create** page opens with a **Before your first package** card that
checks the output share, PSADT template, `IntuneWinAppUtil.exe` and Intune sign-in, each with an
**Open settings** link, and explains the EXE switches step. **Got it** hides the card for good
(saved in settings); it comes back while the share, template or converter is missing or broken.

Settings has six tabs: **Connection** (Authentication), **Packaging** (Paths, Package layout,
Code signing), **Intune** (Intune defaults, Group assignment), **Testing** (Remote test, Logs),
**Appearance** and **About**. A tab shows its sections one under another; small hints sit behind the ⓘ icon
next to a heading. The sections below describe each one. **Authentication** is needed to
publish and **Paths** only for the packages folder; the rest have working defaults. Press
**Save settings** when done — except Appearance, which applies and saves immediately. While the
form has edits that are not saved, the footer shows **Unsaved changes**; **Discard changes** puts
the form back to the last saved settings.

### Authentication

Two modes:

- **Interactive sign-in** (default) — press **Sign in** and complete the Microsoft prompt. With no
  **Application (Client) ID**, Packman uses the public *Microsoft Graph Command Line Tools* client,
  which exists in virtually every tenant, so there is nothing to register; an administrator still consents to its Intune and group permissions once for the tenant. That client is shared with every
  Graph script in the tenant, so Settings recommends a dedicated registration while it is in use
  (see [Dedicated app registration](#dedicated-app-registration)). There is no Tenant ID to
  enter: Packman signs in through `organizations` and reads the tenant from your account. To pin
  sign-in to one tenant (a guest account in another tenant, or a client ID registered for a
  single tenant), choose **Sign in to a specific tenant** and enter its ID.
- **App registration** — enter **Tenant ID** and **Application (Client) ID**, then under
  **Certificate** choose **Select from store** or **Enter thumbprint** (the `CurrentUser\My` store
  or a pasted thumbprint). The registration needs application permissions and admin consent as
  listed below.

Graph permissions for the available features:

- *Interactive sign-in (delegated)*, requested when first needed rather than at sign-in:
  - Sign-in asks for read access only: `User.Read` and `DeviceManagementApps.Read.All`
    (browsing apps).
  - Publishing, and changing an app on its detail page (republish, detection rules,
    assignments), asks for `DeviceManagementApps.ReadWrite.All` the first time. **Test connection**
    asks for it too, because it verifies publishing.
  - **Advanced** asks for `Group.Read.All`, `GroupMember.ReadWrite.All`, `Device.Read.All`
    and `User.ReadBasic.All` when opened. Group and device access is asked for nowhere else:
    group search on the Upload step and app pages and the group members panel point you to
    Advanced until it has been granted.
  - **Create an install group for each package** and **Create an uninstall group for each
    package** need `Group.ReadWrite.All`, because a signed-in user has no narrower permission to
    create groups. It is asked for when you publish (or test the connection) with one of them on,
    and never otherwise.

  Each request is a normal consent prompt; nothing prompts again once granted. Declining it cancels
  that action only, and nothing is sent. A tenant that already consented to the full set for the
  shared client keeps that consent; to narrow it, remove the grant under *Enterprise applications ▸ Microsoft Graph Command Line Tools ▸
  Permissions*, or move to a dedicated registration.
- *App registration (application):* `DeviceManagementApps.ReadWrite.All`, `Group.Create`,
  `Group.Read.All`, `User.ReadBasic.All`, and `GroupMember.ReadWrite.All`. `Group.Create` lets the
  app create the per-package groups and manage only the groups it created; `Group.ReadWrite.All`
  also works but lets the app change almost any group in the tenant.
  The certificate's private key can publish an app that runs as SYSTEM on every managed device,
  so protect it like a tier-0 credential: a non-exportable (ideally TPM-backed) key, a short
  lifetime, Conditional Access for workload identities limited to your network, and Intune
  multi admin approval for apps.
  Use `Device.ReadWrite.All` to add devices to groups; `Device.Read.All` suffices for device
  lookup if device membership changes are not used. `User.Read` is a delegated permission.

Group changes in interactive mode also require a supported Entra role or group ownership;
Intune operations remain subject to tenant permissions. Microsoft's
[add-member contract](https://learn.microsoft.com/en-us/graph/api/group-post-members?view=graph-rest-beta)
lists the different delegated and application permissions and supported roles.

**Test connection** reads apps, groups, devices and users and reports each read check separately.
The device and user checks run only once the sign-in holds `Device.Read.All` and
`User.ReadBasic.All`; before that they read *Requested when Advanced opens*.

It then checks write permission without writing anything. Packman reads the permissions listed in
the access token (`scp` for a signed-in user, `roles` for an app registration) and requires
`DeviceManagementApps.ReadWrite.All` for publishing, plus `Group.ReadWrite.All` (or `Group.Create`)
when **Create an install group for each package** or **Create an uninstall group for each package**
is on. The summary reads *Read and write verified*, *Read only: publishing will fail*,
*Group creation not permitted* or *Read checks failed*. A signed-in user's Entra role can still
narrow what a granted permission allows, so a pass means the token carries the permissions, not
that every change will succeed.

#### Dedicated app registration

For interactive sign-in through your own registration instead of the shared client:

1. In *Entra admin center ▸ App registrations ▸ New registration*, name it (e.g. *Packman*),
   choose *Accounts in this organizational directory only* and register.
2. Under *Authentication ▸ Add a platform ▸ Mobile and desktop applications*, add
   `https://login.microsoftonline.com/common/oauth2/nativeclient` and the broker redirect URI
   `ms-appx-web://microsoft.aad.brokerplugin/<application-client-id>`. Set
   *Allow public client flows* to *Yes*.
3. Under *API permissions ▸ Microsoft Graph ▸ Delegated*, add the scopes listed above. An
   administrator must grant consent for the Intune and group scopes; a user can consent only to the basic sign-in scopes.
4. In Packman, open **Settings**, choose **Connection** and **Interactive sign-in**, enter the
   **Application (Client) ID** and the **Tenant ID**, then press **Sign in**.

Assign it to the packaging team under *Enterprise applications ▸ Packman ▸ Properties ▸
Assignment required* to limit who can sign in. The connection pill in the title bar turns green and
reads *Connected* once signed in. Hover it for the tenant and account: *Connected to Microsoft
Intune · tenant contoso · you@contoso.com* (the tenant is the domain label of the signed-in
account, or for an app registration the tenant domain from Settings, else the tenant ID).
On the pages that run jobs (Create package, Upload to Intune, an application's detail page), the
**Activity** button sits beside it and opens the Activity panel.

### Code signing (optional)

Switch code signing to **Enabled** to Authenticode-sign the deploy script (`Invoke-AppDeployToolkit.ps1`) and every other unsigned PowerShell file in the package (not the installer payload in `Files`) before the `.intunewin`
is built. It is off by default, and a package publishes and installs without it on devices that do
not enforce script signing. Turn it on when your devices run PowerShell under an **AllSigned** or
**RemoteSigned** execution policy, when App Control for Business (WDAC) or AppLocker script rules
only allow signed scripts, or when your organisation simply wants proof of who published a script
and that nobody changed it afterwards.

Packman signs with **your own certificate**. It does not issue one, does not use a signing
service, and never sends the key or the scripts anywhere: the only network call signing makes is
the timestamp request.

#### Which certificate to use

| Source | Use it when | Devices trust it when |
| --- | --- | --- |
| **Your organisation's own CA** (for example AD CS, with a *Code Signing* template) | The packages stay inside your organisation. The usual choice. | They trust your root CA, which domain or Intune-managed devices normally already do. |
| **A public CA** (DigiCert, Sectigo, GlobalSign and others) | You have no internal PKI, or scripts also go to devices outside your management. | Always: the roots ship with Windows. Public code-signing keys must live on a hardware token or HSM, so the token has to be plugged in to the packaging computer during a publish. |
| **A self-signed certificate** | A lab or a first try. | Only after you install that certificate on each device, in both *Trusted Root Certification Authorities* and *Trusted Publishers*. |

For a self-signed test certificate:

```powershell
New-SelfSignedCertificate -Type CodeSigningCert -Subject "CN=Packman test signing" `
    -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears(2)
```

What Packman requires of the certificate, whatever its source:

- It is in the **Personal** store of the current user or of the computer (`Cert:\CurrentUser\My` or
  `Cert:\LocalMachine\My`). A `.pfx` file is not read directly: import it into the store first
  (double-click it, or `Import-PfxCertificate`), ideally marking the key as not exportable.
- Its **private key** is on this computer (or on a token or smart card that is plugged in).
- It is inside its validity period.
- Its Enhanced Key Usage includes **Code Signing** (or it has no usage restriction at all).

A certificate that fails one of these is not offered for signing, and a publish stops with the
reason, such as *has no private key on this computer*, *expired on …* or *is not issued for code
signing*. Windows would happily sign with a wrong certificate and devices would then reject the
script, so Packman checks first.

#### Choosing it in Settings

Under Settings ▸ Packaging ▸ Code signing:

- **Select from store** lists the certificates in both Personal stores that can sign code. Pick one
  and Packman remembers its thumbprint, name and subject.
- **Enter manually** takes a thumbprint you paste, for a certificate that is added to the store
  later or sits on a token that is not plugged in right now. Spaces in the pasted value are ignored.
- **Timestamp server** is an RFC 3161 address and defaults to `http://timestamp.digicert.com`.
  Packman always timestamps, so a signature stays valid after the certificate expires; an empty
  field stops the publish instead of signing without one. On a network that blocks that host, use
  your CA's own timestamp service. Signatures use SHA-256.

**What to sign** sets how far signing goes:

| Choice | Signed |
| --- | --- |
| **All scripts** (default) | The deploy script and every other unsigned PowerShell file outside `Files`. |
| **Deploy script only** | `Invoke-AppDeployToolkit.ps1` and nothing else. |
| **Selected files and folders** | The deploy script plus the unsigned PowerShell files matching your list: one entry per line, relative to the package's `Application` folder. An entry is a file (`SupportFiles\Fix.ps1`), a folder (`PSAppDeployToolkit.Extensions`) or a wildcard (`*.psm1`). Scripts in the installer payload are signed only by an entry that starts with `Files`, such as `Files\Scripts` or `Files\*.ps1`. |

Only `.ps1`, `.psm1` and `.psd1` files are signed. The installer itself (the MSI or EXE) is never
signed or changed: that is the vendor's file.

#### What happens during a publish

1. The package's `Application` folder is copied to a private build folder under
   `%LocalAppData%\Packman\Build`. Signing and packing happen on that copy, so a file somebody
   changes on the share in the middle of a publish cannot end up signed with your certificate.
2. The files in scope are signed in-process. No PowerShell is started and no temporary PFX is
   written. The upload log lists each file under *FILE SIGNING*.
3. The `.intunewin` is built from the signed copy, and the signed scripts and the `.intunewin` are
   copied back to the package folder on the share. If the share cannot be written, the publish
   still goes ahead from the private copy and the result says what could not be copied back.
4. The private copy is deleted when the publish ends.

Files that already carry a valid signature are kept as they are. That covers the PSADT module
files, which the PSADT project signs, and a script you signed in an earlier publish: on a republish
the deploy script is signed again and the other files keep the signature they have. A script signed
with your own self-signed certificate is accepted on a republish even though this computer does
not trust its root.

A file whose signature does **not** verify stops the publish in every choice, before anything is
signed: it was changed after it was signed, or signed by somebody this computer does not trust.
Restore it from the PSADT template, or, once you have reviewed it and want it under your own
certificate, delete its signature block (from `# SIG # Begin signature block` to the end of the
file) and publish again. If signing is enabled and the certificate or the signing operation fails,
publishing stops before building or uploading content.

#### Making devices trust the signature

Signing only helps if the devices trust the signer:

- The certificate's **root** (and any intermediate CA) must be in the device's trusted root and
  intermediate stores. For an internal CA, deploy it with an Intune *Trusted certificate* profile
  if it is not there already.
- Under an **AllSigned** execution policy the signing certificate itself must also be in **Trusted
  Publishers**, otherwise PowerShell stops to ask whether to trust the publisher, which an install
  running as SYSTEM cannot answer. Deploy it with Group Policy, or from Intune with a custom
  profile for the `RootCATrustedCertificates` CSP (`TrustedPublisher` node).
- With App Control for Business, add the certificate as a signer in your policy.

When the certificate is renewed, choose the new one in Settings. Packages already published stay
valid because they are timestamped; new publishes use the new certificate, which the devices must
trust in the same way.

The certificate used here signs scripts. It is separate from the certificate an
[app registration](#authentication) signs in with, even if you keep both in the same store.

### Paths

| Setting | What it is |
|---|---|
| **Intune applications path** | Root folder where packages are written, typically a share. |
| **PSADT template path** | Optional. Your own PSADT v4 folder — either the folder containing `Invoke-AppDeployToolkit.ps1` or the script path itself — or a zip of one, which **Save** unpacks into `%LocalAppData%\Packman\Templates` and replaces with the unpacked folder. Empty uses the bundled template. |
| **IntuneWinAppUtil path** | Optional. Full path to your own `IntuneWinAppUtil.exe`. Empty uses version 1.8.7, which Packman downloads from Microsoft on your first publish. Set it on a computer that cannot reach `raw.githubusercontent.com`. |
| **PSADT log folder** | Read-only. `LogPath` from the template's `Config\config.psd1`. Suggested `/log` switches write here. Change it in the template. |

Package generation is blocked until the Intune applications path is set.

### Remote test

| Setting | What it is |
|---|---|
| **Test with** | **WinRM**, **PsExec** or **Windows Sandbox**: how every Remote test reaches the computer it runs on. See [Remote testing](#remote-testing). |
| **Staging folder on target** | Optional. A local folder on Remote test targets, such as `D:\Staging`. Packman always stages in its own `Packman` subfolder there. Empty uses `C:\ProgramData`. Network paths and environment variables are refused. The folder and every folder above it must be changeable by administrators only (owned by Administrators or SYSTEM, with no delete or permission rights for anyone else); otherwise the run stops before anything is copied, because the package runs as SYSTEM from there. |
| **PsExec path** | Optional. Full path to your own `PsExec64.exe` or `PsExec.exe`, used by Remote test with **PsExec**. Empty looks for it in the folders on `PATH`. Packman does not include PsExec. |

### Logs

| Setting | What it is |
|---|---|
| **Upload logs folder** | Optional. Where upload and update logs go, for example a share for a team audit trail. Each log names the user and computer. If the folder can't be written during a publish, the log goes to the local folder and the console says so. **Open logs folder** opens it. Empty uses `%LocalAppData%\Packman\Logs`. |

### Package layout

Every new package gets `Application` (the PSADT files and installer; only this folder is packed
into the `.intunewin`) and `Intune` (the built `.intunewin` and `packman.id`). Three things are up to you:

- **Package folder name** — how the app's folder under the Intune applications path is named.
  The default is `%vendor%_%appName%`; `%appName%` drops the vendor and `%vendor%\%appName%`
  gives each vendor a folder. Tokens are `%vendor%` and `%appName%`, with one `\` at most. Spaces
  in the names become underscores unless **Keep spaces in names** is on; with it,
  `%vendor% - %appName%` gives `Google - Chrome Enterprise`. A format without `%appName%` is refused.
  The version folder below has its own format: `%appVersion%` by default, or
  `%appVersion%_%arch%` for `131.0_x64`. It must include `%appVersion%`. Upgrade puts a new
  version beside the existing one whatever the application folder format is now.
- **Script author** — written to `AppScriptAuthor` in each new package's script. Empty uses your
  Windows user name. The Package step can set another author for one package, and Upgrade keeps
  the author the package already has.
- **Icon** (on by default) — keep the app icon in `Icon`. Off: the icon is extracted for the
  upload and not kept.
- **Extra folders** — plain folder names (not `Application`, `Intune` or `Icon`; no `\` or `/`;
  no reserved Windows names) created empty in every new package. They are not packed into the
  `.intunewin`, and a new version made with Upgrade copies their contents forward.

The setting applies to new packages only; existing packages are never changed. It is in
Settings ▸ Packaging ▸ Package layout.

### Group assignment

Defaults applied to every upload started from the **Create** wizard:

- **Create an install group for each package** — auto-create (or reuse) an Entra security group
  named from a template, with a chosen intent (Available / Required). Tokens: `%vendor%`,
  `%appName%`, `%appVersion%`. A live preview shows how the name resolves.
- **Create an uninstall group for each package** — same, always assigned with the *Uninstall* intent.
- **Always assign these existing groups** — a list of group names, each with its own intent. These
  pre-fill the assignment picker on the wizard's Configure step, where you can still edit them per
  package.

### Intune defaults

- **Install command** and **Uninstall command** (default `Invoke-AppDeployToolkit.exe Install` /
  `Uninstall`).
- **Device restart behavior** — the Intune `deviceRestartBehavior`: *based on return codes*, *app
  install may force a device restart* (the admin center default), *no specific action*, or *force*.
  PSADT packages usually map `3010` / `1641` to a soft reboot, so *based on return codes* lets the
  installer decide.
- **Maximum install time (minutes)** (`maxRunTimeInMinutes`, 1–1440, default 60).
- **Wait for Intune processing (minutes)** (1–120, default 10). After the content is uploaded,
  Intune processes it before it accepts supersedence and group assignments. If that takes longer
  than this, the publish stops with a warning that lists what was not done. Raise it for large
  packages. It is Packman's own setting and is not sent to Intune.
- **App title template** for the app title in Intune — same `%vendor%` / `%appName%` /
  `%appVersion%` tokens, with a preview.
- **Device requirements**: minimum operating system, free disk space, memory, processors, CPU speed.
- **Return codes**: the Intune success/retry/failure mapping, with **Restore standard codes**.
- **Privacy URL** and **Information URL** for Company Portal (sent only when set).
- **Owner**, **Developer** and **End-user notifications**: starting values for each new package on
  Configure, where they can still be changed.

### Appearance

Dark (default), Light, or System (follows the Windows app theme). Applied and saved on change.

### About

The Packman version, the PSADT and Microsoft Graph versions it works with, and the .NET runtime
it is running on. Quote the version when you report a problem.

Only implemented settings are shown. Appearance saves immediately; other changes use **Save settings**. Save and error feedback stays below the settings content, next to the **Unsaved changes** marker.

---

## Creating a package

**Create** in the sidebar opens the **Create package** page, a three-step wizard — **Package**,
**Configure** and **Review & publish** — with two optional side trips (**Edit script** and
**Remote test**) available once the package exists. The primary button in the footer moves you
on; **Back** steps back.

![Create package page on the Package step in the light theme, with the sample installer Contoso Reader 4.2.0 selected](images/create-package-light.png)

### Step 1 — Package

1. Leave the mode toggle on **Create new**.

   **Generate package** stays disabled until the source, application name, manufacturer and
   version are filled in and the output share is set in Settings; its tooltip
   names the first thing missing.

2. Pick the source. **File** takes one installer (MSI or EXE) or a zip; **Folder** takes a whole
   folder, which is copied into the package's `Files` folder. Press **Browse…**, or drag the file or
   folder straight onto the **Source** field.

   - A zip shows **Unpack the zip**, on by default: its content goes into `Files`. Turn it off to
     copy the archive as it is.
   - A folder or an unpacked zip shows **Installer to run**, listing the MSI and EXE files found
     inside (up to three folders deep). The one you choose is read for the details below and named
     in the install command. With none inside, the package is still created and the install command
     is yours to write in **Edit script**.
   - **Additional files** takes anything else the install needs, such as a transform, a config file
     or a second installer: **Add files…**, **Add folder…**, or drop them on the list. Files land in
     `Files` itself; a folder keeps its name as a subfolder, and so does a zip with **Unpack** ticked.
   - **Get the installer from WinGet** searches the WinGet community repository instead: pick a
     result and press **Download and use**. Packman runs the `winget` client (`winget download`; it ships with Windows 10 and 11
     and may need installing on Windows Server), which checks the file against the hash in the package manifest,
     for the architecture chosen on this page. The file lands in
     `%LocalAppData%\Packman\WinGet\<package id>` and is read like a browsed one. Downloading
     accepts the package's license terms; nothing is installed on this computer. Packages
     published only as MSIX are refused.

   What Packman reads depends on the installer's type:

   | You select | Packman reads | Fields it fills |
   |---|---|---|
   | `.msi` | The MSI property table (`ProductName`, `Manufacturer`, `ProductVersion`, `ProductCode`, `UpgradeCode`) | Application name, Manufacturer, Version — and it remembers the product code, which later becomes the default detection rule |
   | `.exe` | The file's version resource (product name, company, file version) | Application name, Manufacturer, Version — whatever the resource actually contains |
   | Either | The embedded application icon | The icon shown on the card, archived into the package and uploaded to Intune with the app |

   Picking another installer replaces the name, manufacturer and version the previous one filled in;
   anything you typed into those fields yourself is kept.

   While the file is read the right rail shows **Reading installer…**; a file that cannot be read
   shows a warning there instead. Nothing is ever run: the read is static.

   The installer panel at the bottom of the right rail depends on the file type:

   - EXE — Packman looks at the PE headers, sections, resources and the data appended to the
     file and names the technology (Inno Setup, NSIS, WiX Burn, InstallShield, Advanced Installer,
     InstallAware, Wise, Setup Factory, Squirrel/Velopack, ClickOnce, 7-Zip/WinRAR SFX, MSIX/AppX
     bundle) with a High, Medium or Low confidence and the marker it matched, plus the setup
     program's architecture and whether the file is signed (the signature is not verified). The
     **Install switches** and **Uninstall switches** that type documents are listed with a one-line
     explanation; **Add** puts a switch into the **Install arguments** or **Uninstall arguments**
     field. If nothing matches, the type is *Unknown* and no switches are listed: Packman shows
     only what a recognised type documents, never guesses. The table lives in
     `src/Packman/Services/InstallerCatalog.cs`; a new installer type is a new entry there.
   - MSI — a warning only where the MSI disagrees with the chosen architecture or install
     context (a different platform, a per-user MSI packaged as System, languages other than
     English). **Installer options** lists the public properties the MSI's own dialogs set (check boxes,
     choices, folders and text boxes) with their values and default; **Add** puts `NAME=value`
     into **Install arguments**. **Features** lists the Feature table with each feature's title and
     whether it installs by default; **Add** puts the feature into `ADDLOCAL`. Then the
     **Key properties** (`ALLUSERS`, the reboot properties and the install directories; the
     product code and upgrade code show in **Package preview**),
     then **All properties** with a **Search MSI properties** box. Public (uppercase) properties
     have an **Add** button that puts `NAME=value` into **Install arguments**. `.mst` transforms
     beside the MSI are listed; Packman copies only the MSI, so add the `.mst` to Files and use
     `-Transforms` in Edit script.

   If the EXE has no usable metadata, the app name falls back to a cleaned-up version of the file
   name. Only **empty** fields are filled — anything you already typed is left alone, so you can
   type the name first and drop the file second.

3. Fix up the details yourself. **Manufacturer**, **Application name**, **Version** and
   **Architecture** (**x64** / **x86**) are all plain editable fields. Nothing here is locked:
   installer metadata is often wrong or ugly ("Acme Reader (x64) 24.1 MUI"), and what you type is
   what ends up in the script, in the folder name and — through the app title template — in the app
   title in Intune.

4. Pick the **Install context**. This is written into the script as `RequireAdmin`:

   - **System** — installs for all users, elevated. The usual choice for managed apps.
   - **User** — installs for the current user only, without elevation.

5. **Install arguments** and **Uninstall arguments**. Two optional fields in the
   **Command arguments** section, filled by the rail's **Add** buttons (or typed). They are written into the
   generated script: an EXE's `-ArgumentList` and, for an MSI, `-AdditionalArgumentList`. Leave
   them empty and the EXE keeps the `<silent flags>` / `<uninstall flags>` placeholders. The
   uninstall line still runs the setup file; where the vendor's real uninstaller is a separate file
   the rail says so.

6. Press **Generate package**.

What generation does: Packman copies your PSADT template into

```text
<Intune applications path>\<Vendor>_<AppName>\<Version>\
    Application\      <- the PSADT template; your installer lands in Application\Files\
    Intune\           <- the .intunewin is built here at upload time, plus packman.id linking it to its Intune app
    Icon\             <- the icon extracted from the installer
```

(`<Vendor>_<AppName>` is the default folder name; Settings ▸ Packaging ▸ Package layout can change it.)

then rewrites `Invoke-AppDeployToolkit.ps1` — `AppVendor`, `AppName`, `AppVersion`, `AppArch`,
`AppScriptDate`, `AppScriptAuthor`, `RequireAdmin` — and injects the deployment calls:

- MSI → `Start-ADTMsiProcess -Action 'Install' -FilePath "$($adtSession.DirFiles)\your.msi"`,
  and an uninstall by product code. Usually ready to run as generated.
- EXE → `Start-ADTProcess -FilePath "$($adtSession.DirFiles)\setup.exe" -ArgumentList
  '<silent flags>'`, and the same for uninstall with `'<uninstall flags>'`. Unless you filled
  **Install arguments** and **Uninstall arguments**, you must replace those two placeholders in
  the editor — they are literal text, not real switches.

If that version folder already exists you are asked whether to replace it (**Replace package**);
the prompt says that the folder's script edits go, and whether it is linked to an Intune app.
Declining cancels without touching anything. A replacement is built beside the existing folder and
swapped in only once it is complete, so a cancel or a failed copy leaves the existing package as it
was.

Once a package exists, **Package actions** at the top of the right-hand rail offers three actions —
**Edit script**, **Remote test** and **Open folder** — and the primary button becomes
**Continue to configure**. **Start over**, in the same place, clears the form at any time; a package
folder already created is kept. Leaving the editor with unsaved changes asks whether to save them.

---

## Editing the deploy script

**Edit script** opens the package in the built-in editor. It is optional — but for an EXE package
it is where you replace `<silent flags>` and `<uninstall flags>` with the installer's real switches
(unless you added them in step 1), point the uninstall line at a separate uninstaller, or add
`-Transforms` for an MSI.

- The left rail lists **Package files**; the **Search names and contents…** box searches file
  names and contents and jumps to the matching line.
- Open files become tabs. A dot on a tab means unsaved changes. **Save** (or Ctrl+S) writes to the
  package on the share, preserving the file's original encoding and line endings.
- PowerShell files get PSADT v4 completions, hover documentation with an example, and signature
  help from the bundled catalog (type `Show-ADT…` or `-ADT`; `-` after a function name lists its
  parameters), a **Functions** button (Ctrl+Shift+I) that opens a searchable picker grouped by verb
  and inserts the call at the cursor, and functions that the package's PSADT version lacks are
  hidden from completion and marked in the picker.
- Completion also covers PowerShell's own commands and their parameters, the values a parameter
  accepts (after `-Action `, `-Icon `, `-WindowStyle ` and the like), variables (`$` lists the
  script's own and PSADT's, such as `$envProgramFiles`; `$adtSession.` lists the session
  properties), and ready-made steps: type `psadt-` for close-apps-and-defer, MSI and EXE installs,
  registry values, shortcuts and prompts, or `if`, `foreach`, `try`, `function` for the blocks.
- Syntax errors are underlined in red and counted in the status bar. Yellow underlines are advice:
  PSADT 3 function names, functions and parameters this package's PSADT does not have,
  `-ArgumentList` on `Start-ADTMsiProcess`, `msiexec` through `Start-ADTProcess`, `Start-Process`
  without `-Wait`, and deferral without `-DeferRunInterval`. Ctrl+. on one offers the fix where
  there is one. Both checks only parse; they never run the script.
- Copy, cut and paste use the Windows clipboard directly. The editor has the usual shortcuts:

  | Keys | Action |
  |---|---|
  | Ctrl+S, Ctrl+Shift+S | Save, save all open files |
  | Ctrl+W, Ctrl+Tab, Ctrl+Shift+Tab | Close the file, next file, previous file |
  | Ctrl+P, Ctrl+Shift+F | Search the package's file names and contents |
  | Ctrl+F, Ctrl+H, Ctrl+G | Find, replace, go to line |
  | Ctrl+R, F12 | Outline of functions and sections, go to a function's definition |
  | Ctrl+Shift+P or F1 | Every editor command |
  | Ctrl+/, Ctrl+K Ctrl+C, Ctrl+K Ctrl+U | Toggle, add, remove a line comment |
  | Shift+Alt+F, Ctrl+K Ctrl+D | Re-indent the file |
  | Alt+Up/Down, Shift+Alt+Up/Down, Ctrl+Shift+D | Move the line, copy it, duplicate it |
  | Ctrl+D, Ctrl+Shift+L, Alt+Click | Multi-cursor: next match, all matches, add a cursor |
  | Ctrl+Space, Ctrl+. | Completion, quick fix |
  | Alt+Z, Ctrl+mouse wheel | Word wrap, zoom |
- If a file changes on disk while it is open, a **Changed on disk: reload** button appears.
  **Reload** re-reads the file; **Revert** throws away your buffer and re-reads the file.
- **Open externally** (toolbar) opens the active file — or the deploy script — in VS Code,
  PowerShell ISE, or the system default, in that order of preference.
- **Back to package** returns to the wizard; **Continue to configure** goes straight on. The
  toolbar also offers **Remote test** and **Open folder**.

If the WebView2 Runtime is missing the editor is replaced by a note that points to **Open externally**.

### The Functions picker

PSADT v4 has about 140 public functions, and nobody remembers their parameters. **Functions** in
the editor toolbar (Ctrl+Shift+I, or **PSADT: Insert function** in the command list) opens a
picker over the editor so you can find one and insert a correct call without leaving the script.

- The list on the left holds every function, **grouped by verb** (Add, Close, Copy, Get, Install,
  Remove, Set, Show, Start and so on). Type in **Search functions** to narrow it: the search
  matches the function name and its one-line summary, so `shortcut`, `registry` or `reboot` finds
  the right function even when you do not know what it is called.
- The pane on the right describes the selected function: what it does, every parameter with its
  type and description (required ones first), an example from the PSADT help, and a **Docs** link
  to the function's page on the PSADT website.
- **Insert** (or Enter) writes the call at the cursor with its required parameters as placeholders;
  Tab moves from one to the next. Up and Down move through the list, Esc closes the picker.
- Functions the package's PSADT version does not have are dimmed, marked *not in 4.1.8* (or
  whichever version the package has), and cannot be inserted. A package built on the included 4.1.8 template is not offered
  functions that only exist in 4.2, so the picker cannot write a call that fails on the device.

The same catalog drives completion, hover and signature help while you type. It is built from the
PSADT project's own function help (release 4.1.8 and the 4.2 development branch) and is included
with Packman, so the editor works offline and nothing in the script is ever run to produce it.

---

## Remote testing

**Remote test** stages the package on a machine and runs it there, so you see the real install
before Intune ever sees the package. It is optional.

**Test with**, under Settings ▸ Testing ▸ Remote test, picks how Packman reaches the computer the package runs on.
It is set once and used for every test; the test rail shows it with a **Change…** button. All three run the same
scheduled task, so what you see is the same; they differ in what the target must have.

| Method | Use it when | What it needs |
|---|---|---|
| **WinRM** (default) | You have a test machine with PowerShell remoting, or want to test on this computer (`localhost`). | WinRM enabled on the target (`Enable-PSRemoting`), the `C$` admin share and administrator rights there. |
| **PsExec** | The test machine has no WinRM. | Your own `PsExec64.exe` from Microsoft Sysinternals (see below), the admin shares (File and Printer Sharing) on the target and administrator rights there. |
| **Windows Sandbox** | You have no test machine, or want a clean Windows every time. | The Windows Sandbox feature on this computer (Windows Pro, Enterprise or Education, with virtualization enabled). |

### Choosing where to test

The three methods answer different questions, and the difference matters more than the transport:

| You want to know | Test on | Why |
| --- | --- | --- |
| Will it install on **our devices**, the way they are really set up? | A managed test machine, over **WinRM** or **PsExec** | It has your security baseline, endpoint protection, proxy, App Control or AppLocker rules, existing software and earlier versions of the app. This is the only test that matches production. |
| Does the package install **cleanly at all**, and what does it leave behind? | **Windows Sandbox** | A fresh Windows every time, nothing to clean up, no test machine needed. It has none of your policies, agents or software, so it cannot show a conflict with them. |
| Does my script change do what I meant, right now? | **This computer** (`localhost`) | The fastest loop, but it really installs the app on your workstation, which is rarely a typical device. |

A practical order is the sandbox (or `localhost`) while you are still editing the script, then one
run on a machine that looks like production before you publish. For an **upgrade**, test on a
machine that still has the old version installed; a sandbox always starts without it. For a
package that must close a running app or show a deferral prompt, test in **User** context or on a
machine somebody is signed in to, because a sandbox or an unattended server has nobody to prompt.

Choose between **WinRM** and **PsExec** by what the target allows, not by what the test shows:
both copy the package over the admin share and both run the same scheduled task as SYSTEM.

| | WinRM | PsExec |
| --- | --- | --- |
| Needs on the target | PowerShell remoting (`Enable-PSRemoting`; TCP 5985 by default), the `C$` share | File and Printer Sharing only (SMB, TCP 445): the `ADMIN$` and `C$` shares |
| Needs on this computer | Nothing extra | Your own `PsExec64.exe` from Microsoft Sysinternals |
| Leaves on the target | Nothing besides the staged package | The `PSEXESVC` service while a run is in progress |
| Typical reason to pick it | Remoting is already enabled for management | Remoting is turned off by policy, as on many client devices |

Whichever you choose, your account must be an administrator on the target, and the staged copy is
kept in a folder only SYSTEM and Administrators can change.

**Testing with PsExec.** Packman does not include PsExec, because the Sysinternals license does not
allow redistributing it. Download PsTools from Microsoft Sysinternals and either set **PsExec path**
under Settings ▸ Testing ▸ Remote test or put `PsExec64.exe` in a folder on `PATH`. Packman starts it with
`-accepteula`, which records your acceptance of the Sysinternals license terms for your account on
this computer, and with `-s`, so the staging and task scripts run on the target as SYSTEM. Because
it runs with that much power, Packman only starts a PsExec that carries an intact signature from
Microsoft; a renamed tool or a tampered copy is refused with a message. Each
script is copied to the target's `Windows\Temp` over the `ADMIN$` share and is only run if its
SHA-256 matches. The package itself is copied over the admin share exactly as with WinRM. PsExec
installs its `PSEXESVC` service on the target while it runs; security software often flags that,
so expect to allow it on test machines. A `localhost` target never uses PsExec: it runs through the
administrator prompt described below.

**Testing in Windows Sandbox.** Packman copies the package to
`%LocalAppData%\Packman\Sandbox`, opens a sandbox that maps that copy read-only, and has the sandbox
stage the package in its own `C:\ProgramData\Packman` and run the scheduled task there. The output
is read from a log file in a second mapped folder. Nothing is installed on a real device, and
closing the sandbox window discards the test. **Computer** is not used. Two options appear:
**Close the sandbox after the run** (off by default, so you can look at what the install did) and
**Let the sandbox use the network** (off by default, because the package under test could
otherwise reach everything this computer can, including the internal network; turn it on for an
installer that downloads files).
Windows runs one sandbox at a time, so close an open one first. **User** context runs as the
sandbox's own signed-in account, `WDAGUtilityAccount`. A sandbox is a fresh Windows without your
organisation's policies, agents or software, so it shows whether the package installs cleanly, not
whether it behaves on your managed devices.

**Testing on this computer.** Enter `localhost` (or this computer's own name) as the target and no
WinRM is needed. Packman asks for administrator rights once per run (a Windows prompt for Windows
PowerShell) and that elevated helper stages the package and registers the same scheduled task, so
the install still runs as SYSTEM, or as you for a **User** run. Declining the prompt runs nothing.
It really installs the app on your workstation; a clean test machine is the better final check.

WinRM, PsExec and the sandbox are only the transport — the install itself runs from a one-shot **scheduled task**, because a
remote session runs as the connecting admin and would not match Intune's identity. The task runs
the install or uninstall command line from Settings ▸ Intune defaults (by default
`Invoke-AppDeployToolkit.exe Install`) from the staged `Application` folder, exactly as the Intune
Management Extension does, so the launcher, PowerShell edition and module isolation match production.

1. **Package** — pre-filled with the package the wizard just generated. On the standalone
   **Remote test** page (sidebar) there is no wizard package, so press **Browse…** and pick one
   built earlier; name and version are read back out of its script.
2. **Test with** — shows the method chosen in Settings (WinRM, PsExec or Windows Sandbox; see the table above). **Change…** opens Settings.
   **Computer** — for WinRM and PsExec, type a name or pick a recent one, then press the ping icon (tooltip *Check the
   computer is online (ping)*) to check reachability. The status reads *online* or *unreachable*.
3. **Context**:
   - **System** (default) — runs as `NT AUTHORITY\SYSTEM`, the identity the Intune Management
     Extension uses for a System-context deployment. SYSTEM has a different `%TEMP%` and
     HKCU, and reaches network shares as the *machine* account, so a package that works under your
     own login can still fail here.
   - **User** — runs in the logged-on user's session, so their profile and HKCU apply and the PSADT
     dialogs can be visible when the deployment mode permits interaction. Somebody must be logged on.

   Choose the context that matches the app’s configured Intune install behavior.
4. **Deploy mode** — Auto / Interactive / NonInteractive / Silent, appended to the command
   line as `-DeployMode` the same way the Configure step does it. Pick the mode you intend to
   publish with; the resulting install and uninstall commands are previewed underneath.
5. Optionally tick **Delete the staged package from the target after the run** (off by default, so
   a re-run only copies what changed). The setting is remembered.
6. **Install** first checks the package as Review does and lists anything wrong as a warning
   (a leftover EXE placeholder, say); the run still goes ahead. It then makes sure
   the staging folder on the target (`C:\ProgramData\Packman` unless Settings ▸ Testing ▸ Remote test sets another
   parent) is owned by Administrators, with inheritance off and
   access for SYSTEM and Administrators only. A folder there that anyone else could change is
   renamed to `Packman.untrusted-<timestamp>` and a fresh one is created; if the folder still
   can't be secured, the run stops before anything is copied. It then copies the package there over
   the admin share (a **User** run also gives that user read access to this package's
   folder and write access to its console log, nothing more), registers the
   task with the install command line, and streams the PSADT log into the **Output** console as the
   toolkit writes it — the launcher itself prints nothing, so the log is the live view. Warnings and
   errors are colour-coded from the log entry's own severity. **Uninstall** does the same with the
   uninstall command line. The log folder comes from the package's `Config\config.psd1`
   (`Toolkit.LogPath`, falling back to `LogPathNoAdminRights` and the toolkit defaults); with
   `CompressLogs` enabled PSADT writes to a temp folder and zips at the end, so nothing streams.
Set the detection rule yourself on the Configure step; Remote test does not suggest one.

**Cancel** stops the copy (robocopy and its workers are ended) or the deployment; a cancelled
deployment also stops and removes the scheduled task on the target. Cancelling a sandbox test
closes the sandbox.

Exit codes `0`, `3010` and `1641` count as success (the latter two mean *reboot required*).

---

## Publishing to Intune

### Step 2 — Configure

Nothing is sent to Intune from this step. It is where you decide how the app will land. The
per-package decisions (name, deploy mode, detection, groups) come first and stay open. What
Settings ▸ Intune defaults already defines is shown as a locked summary with **Edit in Settings**,
and the optional sections (**App information**, **Notifications and schedule**, **Supersedence**)
are folded under a one-line summary of what is in them: click the title to open one.

1. **Name in Intune** — built from the **App title template** in Settings
   (`%vendor% %appName% %appVersion%` by default). The vendor is left out when the application
   name already starts with it. This is the title users and admins see; edit it freely, it does
   not change the folder or the script.

2. **Detection rule** — how Intune decides the app is installed. Pick **File**, **Registry**,
   **MSI** or **Script** along the top, then what the rule checks. Every choice is a chip, so the
   options are visible without opening a dropdown:

   | Tab | Checks | You supply | Pre-filled when |
   |---|---|---|---|
   | **File** | Exists, Version, Date modified, Date created | path + file or folder name; for Version a version, for the dates a date and time | non-MSI packages: Version with the package's version |
   | **Registry** | Key or value exists, Compare a value | hive + key path + value name; to compare, read it as **Version**, **Text** or **Integer**, then a value | — |
   | **MSI** | Product code | the product code | the package contains an MSI — Packman reads the code and selects this tab |
   | **Script** | PowerShell script | a `.ps1` (32-bit and signature options) | — |

   Comparisons are chips showing the symbol and its meaning (`≥ at least`, `< less than`, and for
   dates `≥ on or after`, `< before`). File dates use the date picker described under step 5.
   Pick the **Time zone** the date is typed in: your local time (the default), UTC, or any other
   zone. Intune stores the date as UTC, so Packman converts it and shows the UTC time beside yours.

   Under the fields, the rule is read back as a sentence ("Installed when …\app.exe has version at
   least 8.7.1.") with the exact rule Intune receives. **Check on this computer** runs the rule
   against the PC Packman is on, without changing anything, and says whether it matches and what it
   found (the file's version or date, or the registry value). **Use …** copies what it found into
   the rule. Packman refuses to upload an incomplete rule — Intune would accept it and then never
   detect the app, so a Required assignment would reinstall forever.

   ![The detection editor in the dark theme: File tab, Date modified check, comparison chips, a date field and the rule read back as a sentence](images/detection-editor-dark.png)

   ![The date picker open over a file date rule: quick picks, a month calendar, hour and minute, and common times](images/detection-editor-date-picker-dark.png)

3. **PSADT deploy mode** — how `Invoke-AppDeployToolkit.exe` runs on the device:

   | Mode | Behaviour |
   |---|---|
   | **Auto** (default) | PSADT chooses from session state and toolkit configuration; behavior depends on the PSADT version. |
   | **Interactive** | For attended testing; do not rely on user interaction during an Intune installation. |
   | **NonInteractive** | Does not wait for user input; progress may be shown when a suitable user session exists. |
   | **Silent** | No dialogs at all. |

   Anything other than *Auto* appends `-DeployMode <mode>` to **both** command lines; the result is
   shown in the locked **From Settings ▸ Intune defaults** summary under the picker, with the install
   context, restart behavior and maximum install time. A command that already sets `-DeployMode` in
   Settings is used as written. Hover the picker for what each mode does.

4. **Requirements and return codes** — minimum Windows release, disk, memory, processors, CPU
   speed, and the success/retry/failure return-code map. Locked to Settings ▸ Intune defaults and
   shown as a one-line summary ("Windows 10 1607 or later · x64 · no other minimums"). Saving new
   defaults in Settings updates it. **Override for this app** opens the fields for this package
   only and marks the section *Overridden*; **Reset to Settings** goes back to the saved defaults.

5. **Assignments** — who gets the app. Pre-filled with the groups from
   Settings ▸ Intune ▸ Group assignment (each resolved against Entra when the step opens). To change it:
   pick an intent — **Required** (installs it), **Available** (offers it in Company Portal) or
   **Uninstall** (removes it) — type at least part of a group name, and click a result to add it as
   a chip. Each row keeps its own intent, so one package can push to a pilot group as Required,
   offer itself to a wider group as Available, and remove itself from a third, all in one upload.
   Remove any row you do not want for this package. A default group that no longer exists in Entra
   is shown but skipped, with a note saying so.

   **Notifications and schedule** (folded; its summary reads e.g. "Show all toast notifications ·
   Available as soon as possible · deadline as soon as possible") holds **End-user notifications**,
   **Available from** and **Deadline**, which apply to every assignment the
   publish makes. The notifications choice starts from Settings ▸ Intune defaults. Type a date as `yyyy-MM-dd HH:mm`, or click the calendar button: it has quick
   picks (Now, Today at 17:00, Tomorrow morning, Next Monday, In a week), a month calendar, hour
   and minute, and common times of day. The line under each box reads the value back with its
   weekday and how far away it is ("Fri 12 Dec 2026, 17:00 UTC · in 2 days"), and turns amber for a
   time in the past or a value that is not a date. A deadline before the app becomes available
   blocks **Publish** until it is fixed.
6. **App information** (optional, folded) — description, owner, developer, notes and categories
   shown in Intune and Company Portal. **Owner** and **Developer** start from Settings ▸ Intune
   defaults.
7. **Supersedence** (optional, folded unless something is superseded) — search the connected
   tenant's Win32 apps in the **Supersedes**
   box and choose the ones this app supersedes, each as **Update** or **Replace**. Nothing is
   superseded unless you add it; the relationships are written in one call after upload.

### Step 3 — Review & publish

A short read-only summary: the package (icon, name, version, architecture, context, size) and one line per Configure section (name in Intune, deploy mode, install behavior, detection, requirements and return codes, assignment with groups and schedule, app information, and supersedence when set). The exact command lines, with copy buttons, are under the folded **Command lines**. Per-package groups that will be created or reused are listed under Assignment. **Edit package**, **Edit configuration** and **Run remote test** return directly to the relevant task. Check it, confirm you are signed in
and that the IntuneWinAppUtil path is set, then press **Publish to Intune**.

Packman checks the staged `Application/` folder for the PSADT script, launcher and module manifest whenever you enter Configure or Review, and again when you close Edit script there. It parses the script without executing it and flags syntax errors and the generated EXE `<silent flags>` / `<uninstall flags>` placeholders. The rail's **Package** row reads *Checking…*, *Ready* or *Needs attention* with the first issue, Review lists every issue, and **Publish to Intune** stays disabled until the package is clean. The same check runs again before signing or building. This is a preflight check, not proof that the installer works: test both installation and removal on a representative device.

Review also lists **Suggestions** from reading the script, the same advice the editor underlines in
yellow. They never block publishing. When the script lets users defer and the deferral exit code
(1602 unless `config.psd1` changes it) is not among the return codes as Retry, Intune would report
every deferral as a failed install; **Map it to Retry** adds the code.

Use **Silent** for unattended Intune deployment. Microsoft's Win32 guidance requires installation without user interaction. PSADT Auto behavior also depends on toolkit version and configuration; see [Microsoft's Win32 app guidance](https://learn.microsoft.com/en-us/intune/app-management/deployment/add-win32) and [PSADT deployment modes](https://psappdeploytoolkit.com/docs/explanation/deployment-modes).

Upload does the following, with a shared five-stage progress panel:

1. *Signing with Authenticode*: copies the package to a private build folder and signs its
   PowerShell files there, if [code signing](#code-signing-optional) is enabled in Settings.
2. *Building .intunewin package*: builds the `.intunewin` from that copy using
   `IntuneWinAppUtil.exe`, then copies it into the package's `Intune` folder.
3. *Registering Win32 app*: registers the app in your tenant with your detection rule,
   install/uninstall command lines, requirements, return codes, install context, icon, and the
   privacy/information URLs.
4. *Uploading to your tenant*: uploads the encrypted content to Azure blob storage, streamed
   straight out of the `.intunewin` in blocks, and commits it. See
   [How the content upload works](#how-the-content-upload-works-for-small-and-large-packages).
5. *Publishing and assigning*: publishes the app and assigns the groups listed on the Review
   step — and, if those options are on in Settings, creates (or reuses) the per-package install
   group and uninstall group from their name templates and assigns those too. A per-package group
   that already existed is reused, and the log says so: check who owns it and who is in it.

#### How the content upload works, for small and large packages

A 5 MB MSI and a 20 GB CAD suite go through the same steps. What changes with size is how long
each step takes and which limits can come into play.

- **A private build copy.** The package's `Application` folder is first copied to
  `%LocalAppData%\Packman\Build`, and the `.intunewin` is built there. That needs free space on
  the local disk of about twice the package size (the copy and the `.intunewin`), for the length
  of the publish. The copy is removed when the publish ends; one left behind by a crash is
  removed by a later publish once it is a day old.
- **Streaming, not loading.** The encrypted content is read straight out of the `.intunewin` and
  sent in blocks, one at a time, through a single reused buffer. Memory use stays at a few
  megabytes whether the package is 5 MB or 50 GB, and nothing is unpacked to `%TEMP%`.
- **Block size.** Content up to 5 GB is sent in 6 MB blocks; larger content in 4 MB blocks. A
  small package is a single block. Azure Storage allows 50,000 blocks per file, and Packman checks
  that before it sends anything, so a package that could never fit fails at once instead of after
  hours. (Intune's own limit for a Win32 app is far lower than that: 30 GB at the time of writing.)
- **Progress.** The panel and the log read *Uploading chunk 37/412 (9%)*, so you can see a large
  upload moving and estimate what is left.
- **A lost connection.** A block that fails or times out is sent again, up to five times, with a
  growing, randomised pause between attempts. Only that block is repeated, never the whole file.
  A block gets several minutes before it counts as timed out, which allows for slow links. An
  error that cannot succeed on a retry (Azure refusing the request) stops the upload at once with
  the status code.
- **Uploads longer than a few minutes.** Intune hands out an upload address that expires. Packman
  asks for a fresh one every seven minutes, and earlier if the address is about to run out or
  Azure reports it as expired, then carries on with the same block. A large upload therefore does
  not fail halfway because of its length.
- **After the last block.** Packman commits the block list, tells Intune the file is complete and
  waits for Intune to verify and process it (up to 10 minutes for the commit). Intune then
  publishes the app, which for a large package can take much longer than the upload did.
  **Wait for Intune processing** under Settings ▸ Intune ▸ Intune defaults (10 minutes by default,
  up to 120) is how long Packman waits for that before it stops with a warning listing the
  supersedence and assignments still to do. Raise it for packages of several gigabytes.
- **Cancel** works at any point, including between blocks, and Packman then tries to remove the
  half-created app.

For large packages it also helps to keep the packages folder on a fast share (the build copy reads
every file once), to publish from a wired connection, and to raise **Maximum install time** in
Settings if the install itself is long: Intune stops an install that runs past it. Devices
download the content from Intune, not from your share, and Delivery Optimization settings on the
devices decide how they share it with each other.

If the package folder is already linked to an app in this tenant (`Intune\packman.id`), publishing
asks first: publishing again creates a second app. To update the existing app, use **Republish
content** on its page under Applications.

When a publish is cancelled or fails before publication, Packman tries to remove the half-created
app, and the result line says whether that worked. If no app ID was confirmed, check Intune before
retrying.

On success the status reads *Uploaded to Intune · App ID …*, `Intune\packman.id` (app ID, tenant
ID, upload time, display name and version, `.intunewin` file name and size) is written into the
package folder, and — if you chose apps in **Supersedence** on Configure — their
**supersedence** relationships are written, each as **Update** or **Replace**, in one call.

Packman waits for Intune to report the app as published before assigning groups. If final
publication is uncertain, or later assignment or supersedence work fails or is cancelled,
Packman retains the app and shows its ID with a warning. Review its content, publishing state
and assignments in Intune before creating another copy; a lost response does not prove that
the change failed.

---

## Catalog — starting from a known app

The **Catalog** page lists applications whose silent install switches, uninstall and detection
are already known, so a package can start with those fields filled in. Each entry is a *recipe*:
a small JSON file in the public [packman-catalog](https://github.com/rsx7dev/packman-catalog)
repository. Recipes are generated once a day from the WinGet community repository, and only for
apps where all three values are known. A recipe is data only. It never carries script, and the
result is an ordinary PSADT package that you can read and change.

1. Open **Catalog** and search by name, publisher or WinGet ID. **Curated** and **Verified**
   narrow the list to recipes a person has improved or tested.
2. Select an app. The panel on the right shows the installer type, the install switches, how it
   uninstalls, how Intune detects it, the processes it asks users to close, where the installer
   downloads from and its SHA-256. Beside each value is where it comes from: the WinGet manifest,
   the installer type, or a curated correction.
3. Choose **x64** or **x86** where the app has both, and press **Download and use**. Packman
   downloads the installer from the publisher's address into
   `%LocalAppData%\Packman\Catalog\Downloads`, and refuses a file whose SHA-256 is not the one
   in the recipe. Nothing is installed on this computer.
4. **Create** opens as a new package with the installer as its source and the recipe's values
   filled in. Everything stays editable. Choosing another source drops the recipe.

What the recipe adds to the package:

| Recipe value | Where it goes |
|---|---|
| Install switches | **Install arguments** on Create |
| Uninstall, EXE installers | **Uninstall arguments**, and an `Uninstall-ADTApplication` line that finds the app by its exact key under Windows' Uninstall registry key instead of by name |
| Uninstall, MSI | The product code read from the MSI, as for any MSI |
| Processes to close | `AppProcessesToClose` in the script, which PSADT's welcome prompt uses |
| Detection | The detection rule on **Configure**: the MSI product code, or the app's Uninstall key with its `DisplayVersion` at or above the packaged version, or a file rule |

| Label | Meaning |
|---|---|
| **Ready** | Generated from WinGet. The values are the documented ones and have not been tested |
| **Curated** | Generated, then improved by hand, for example with the processes to close. Not tested |
| **Verified** | Someone installed, detected and removed this version with the recipe |

Treat a recipe as a head start, not as a tested package: run a [remote test](#remote-testing)
before you assign it. An app that installs per user keeps the usual file rule for detection,
because Intune cannot read a user's registry. Apps that WinGet offers only for ARM64 or as MSIX
are not listed. An app that is missing can still be packaged from Create with **Get the
installer from WinGet**. The list is stored on this computer, so the page opens offline with the
last copy; **Refresh** fetches it again.

## Upgrading a package to a new version

From **Create Package**, switch the mode toggle to **Upgrade existing**:

1. Press **Browse…** next to **Existing package folder** and pick the existing package folder.
   Packman reads its vendor, name, version and install context back out of the script.
2. Select the **New source file** (the new MSI or EXE); **New version** is auto-filled from its
   metadata (edit it if you disagree).
3. Press **Upgrade package**.

The old package is copied forward — keeping your script edits and everything under `Files\`
(transforms, config and licence files stay put) — only the package's installer is replaced by the
new one: the file under the generated `## MSI Installation` / `## EXE Installation` heading, or
else the first `.msi` or `.exe` the script runs from `Files\`. Prerequisites and helper scripts it
also references are left alone, and the status line names them. The script metadata and MSI product
code are refreshed (the script author stays as it was), and the icon is carried over. If the script names no installer, the old one is
left next to the new one and the status line says so. Switching between MSI and EXE leaves the
install and uninstall commands for you to rewrite; the status line says so, and an unknown product
code is left as `{PRODUCT-CODE-PLACEHOLDER}`, which the preflight check flags. The wizard then continues exactly as for a new package. Nothing is superseded
automatically: if the old package was published from Packman, Configure offers a one-click
**Supersede the previous version** suggestion (identified by `Intune\packman.id` in the old package folder).

Unlike Create, an upgrade **fails** rather than prompting if the target version folder already
exists — delete it or pick a different version.

---

## Upload to Intune (standalone)

**Upload** in the sidebar opens the **Upload to Intune** page, which publishes a package that
already exists on disk, without going through the wizard:

1. Press **Browse…** under **Package folder** and select the package folder (the one containing
   `Application\`). Packman checks for `Invoke-AppDeployToolkit.exe` and the deploy script, then
   reads the metadata and install context back out of the script.
2. Edit the **Name in Intune** if needed.
3. Review the **Detection rules** — a product-code rule is proposed from a staged MSI. Unlike the
   wizard you can add several rules here with **Add rule** (File, Registry or MSI); Intune requires
   all of them to match, and the upload refuses to start with none.
4. Under **Assignments**, search and add Entra groups, each with an intent.
5. Press **Publish to Intune**. The same five-stage overlay as the wizard tracks the publish and
   can be cancelled.

The page takes the install/uninstall command lines, requirements and return codes from Settings ▸
Intune defaults, shown locked as on Configure; the **PSADT deploy mode** picker, **Override for this
app** and **Reset to Settings** work as in Configure. The icon archived in the package's `Icon`
folder is uploaded with the app, and you can pick another one here. This page has no **Supersedes**
field: use the wizard for that.

---

## Applications — browsing your tenant

**Applications** lists the Win32 LOB apps in your tenant. It requires being signed in; if you
are not, the page offers a link to Settings instead. The list is fetched once and cached for the
session — **Refresh** forces a re-fetch, and it reports progress while paging through Graph.

### Navigating the list

- **Search applications** matches the display name and publisher.
- **Category**, **Publisher** and **Updated** (Any time / Last 7 / 30 / 90 days) filters. The
  category and publisher lists are built from the apps actually returned.
- Click the **Application** or **Updated** column header to sort; click again to flip direction.
  The default is newest-updated first.
- 50 apps per page, with previous/next and a "showing X–Y of Z" readout. Changing any filter
  resets you to page 1.
- A row whose publishing state is not *published* carries a pill — *Processing…* or *Upload
  incomplete*.
- A single click selects a row and fills the right rail; double-click it, or press Enter, to open its
  detail (**Open details** in the rail does the same). The **Applications** breadcrumb takes you back.

The rail shows the selected app's publishing state and category, its **Install status** (a bar plus
installed, pending, failed, not installed and not applicable counts), its **Assignments**, when it was
last modified and its App ID with a copy button. These load when you select the app and are kept until
the next **Refresh**. When another app in the tenant has the same name and version, a notice says so;
**Show** narrows the list to that name. Under **Actions**, **Republish** opens the detail page and asks to
republish the content, **Open folder** opens the package folder on the share, and **View in Intune** opens
the app in the admin center. Republish and Open folder need a package folder linked through `packman.id`.

### Application detail

The header carries **Republish content**, **Open folder** and **Edit script** when the package folder's
`Intune\packman.id` links it to this app in the connected tenant; otherwise they are hidden. The right
rail shows **Install status**, the **Assignments** (read-only; **Edit** jumps to the Deployment tab) and
**Intune publishing**, with **View in Intune** and the App ID with a copy action. Two tabs:

**Overview** — publisher, version, category and owner (dimmed when empty), size and install context;
the description, unless it only repeats the app's name; **App information**, where **Edit** changes
the name, description, publisher, owner, developer, notes and categories in Intune and
**Change icon…** replaces the icon with a PNG or JPEG (both save to Intune straight away and need a
sign-in that can publish); **Relationships** (one line when the app has no
dependencies or supersedence); **Devices**; **Package source**; and the **Danger zone** with
**Delete from Intune**.

**Package source** (on Overview) is where the app lives on your share. Packman searches the version
folders (`<Vendor>_<AppName>\<Version>` or `<Vendor>\<AppName>\<Version>`) under the Intune Applications path for the one whose `Intune\packman.id` links it to this app
and runs an integrity check. If more than one folder is linked to the same app, none is used —
anyone who can write to the share can write a `packman.id`, so Packman will not guess — and the page
lists the folders so you can delete the link from the wrong ones.

| Check | Meaning |
|---|---|
| `Invoke-AppDeployToolkit.ps1` | deploy script present |
| `*.intunewin` | present, and its size compared against what Intune reports (10% tolerance for encryption overhead) |
| `Icon\…` | icon archived with the package |

From here you can **Copy** the path or **Open folder**; **Edit script** in the header opens it in VS Code / ISE.

**Deployment** — the **Command lines** (with **Copy** buttons), editable **Detection rules**,
**Requirements** and **Assignment groups**. The detection editor supports:

- **Add rule** — MSI, File or Registry.
- Inline edit of path, file/folder or value name, detection type (exists, does not exist, version,
  string, integer, size in MB, modified date), operator and value, then **Save rule**.
- Delete a rule, with a warning that removing the last matching rule makes Intune think the app is
  not installed and reinstall it on Required assignments.
- Saving PATCHes the whole rule array back to Intune; devices re-evaluate at their next check-in.
- PowerShell script detection rules are shown but cannot be edited in Packman.

Requirements show install context, restart behavior, maximum install time and disk space.
The right rail shows the deployment rollup: targeted devices with an installed / pending / failed
bar plus not-installed and not-applicable counts. The Overview's **Devices** section lists every
device that reported, with the report's own status detail and the error code in hex and decimal;
codes Microsoft documents (Windows Installer, Win32, Intune) also get their published meaning.
**Export CSV** saves the rows on show as UTF-8 CSV, with formula-like values prefixed by `'` so
Excel treats them as text. The report needs `DeviceManagementApps.Read.All`, which the
`DeviceManagementApps.ReadWrite.All` permission above includes. Assignment actions include:

- **Add assignment**: pick Required / Available / Uninstall, search Entra groups, press **Add group**.
- Remove an assignment.
- Press **Manage members** on a group to open the members panel, which takes the place of the app's details in the right-hand rail.
  A **Users | Devices** switch at the top sets both what the list shows and what the search finds;
  it opens on whichever the group mostly holds. **Add user** finds people by the start of their
  name, email, sign-in name or surname and shows the sign-in name under each result, so two people
  with the same name can be told apart. **Add device** finds devices by the start of their name and
  shows the operating system. Click a result to add it; the **x** on a member removes it after a
  confirmation. Nested groups are listed under both. The line at the bottom counts the members by
  kind, and says so when a group holds both users and devices: a user gets the app on every device
  they sign in to, a device gets it whoever signs in. Membership changes affect every
  app assigned to that group — the panel says so — and are saved to Entra ID immediately. Built-in
  targets (All Devices / All Users) have no member list.
- **Delete from Intune** (in the **Danger zone**) removes the app and its assignments from the
  tenant after a confirmation. It cannot be undone; devices keep their installed copy.

![Deployment tab of the Contoso Reader application detail page in the dark theme, with command lines, a detection rule, requirements, assignment groups and sample deployment status](images/application-deployment-dark.png)

---

## Advanced — directory tools

Three lookups the Intune portal does not offer directly. All require being signed in. Opening the
screen asks for the directory scopes sign-in leaves out (`Group.Read.All`,
`GroupMember.ReadWrite.All`, `Device.Read.All`, `User.ReadBasic.All`); if you decline, the tools stay
hidden behind a **Grant access** button.

1. **Bulk add PCs to group** — pick a **Target group** (you must select it from the results, so the
   name is known to exist), paste PC names separated by newlines, commas, semicolons, tabs or
   spaces, and press **Add to group**. Each name gets a row: *Added*, *Already a member*, *Not
   found* or *Failed*, plus a summary line. Re-enrolled machines that left several Entra device
   records are all added, so the live one is covered.
2. **PC group membership** — search a device by name and list the groups it is a direct member of,
   marked Assigned or Dynamic.
3. **Apps assigned to group** — search a group and list every app that targets it, with the intent
   and whether the target is an exclusion. Graph has no reverse index for this, so Packman walks the
   app list with assignments expanded and reports progress while it does.

---

## Where things live on disk

| What | Where |
|---|---|
| Settings | `%LocalAppData%\Packman\appsettings.json` (a legacy copy next to the executable is read once and migrated) |
| Upload logs | `<Upload logs folder>\Upload\<App>-<date>.log`; default `%LocalAppData%\Packman\Logs` |
| Update logs | `<Upload logs folder>\Update\<App>-<date>.log` |
| Crash / error logs | `%LocalAppData%\Packman\Logs\Errors\error-<date>.log` |
| Sign-in token cache | `%LocalAppData%\Packman\msal.cache`, encrypted for your Windows account |
| Build copy for a publish | `%LocalAppData%\Packman\Build\`, removed when the publish ends |
| Downloaded `IntuneWinAppUtil.exe` | `%LocalAppData%\Packman\Tools\` |
| WinGet downloads | `%LocalAppData%\Packman\WinGet\<package id>\` |
| Catalog list and downloads | `%LocalAppData%\Packman\Catalog\`, downloads under `Downloads\<app id>\` |
| Unpacked template zips | `%LocalAppData%\Packman\Templates\` |
| Sandbox test sessions | `%LocalAppData%\Packman\Sandbox\` |
| Extracted icons | `%TEMP%\Packman\` |
| Editor cache | `%LocalAppData%\Packman\WebView2\` |
| Packman itself, installed | `%LocalAppData%\Programs\Packman` (just for me) or `C:\Program Files\Packman` (all users) |
| Packages | `<Intune applications path>\<Vendor>_<AppName>\<Version>\` (the folder name follows Settings ▸ Packaging ▸ Package layout) |
| `packman.id` link file | `<package>\Intune\`, next to the `.intunewin`; written on a successful upload or republish |
| Staged test copy | `<Staging Folder>\Packman\...` on the target, default `C:\ProgramData\Packman` (SYSTEM and Administrators only) |

Everything under `%LocalAppData%\Packman` belongs to the signed-in Windows user, also when Packman
is installed for all users of a server. Each time it starts, Packman deletes logs older than 90
days from `%LocalAppData%\Packman\Logs`, and WinGet downloads, Catalog downloads and extracted icons older than 7
days. A logs folder you set yourself is never cleaned. Uninstalling Packman leaves
`%LocalAppData%\Packman` in place.

---

## What Packman cannot do

Known limits, so you do not go looking:

### Scope

- Windows only. There is no macOS, Linux or web build.
- Win32 LOB apps only. The Applications list filters on `win32LobApp`; store apps, LOB MSI, web
  links and iOS/Android apps are not shown and cannot be created.
- Packages must be PSADT v4 (templates from 4.0 to 4.2 are supported). Both the upgrade flow and the standalone upload refuse a folder
  without `Invoke-AppDeployToolkit.ps1` / `Invoke-AppDeployToolkit.exe`; PSADT v3 packages are not
  supported.
- You cannot upload a bare `.intunewin` or an arbitrary installer — the package must have the
  PSADT layout.
- A template path of your own must include the PSADT runtime. Without it the `.intunewin` build
  produces nothing, and a remote test refuses to start because `Invoke-AppDeployToolkit.exe` is
  missing. The bundled template includes it.

### Editing published apps

- Apps uploaded outside Packman can't be updated from Packman yet. Linking existing Intune apps is planned.
- On a published app you can edit the app information (name, description, publisher, owner,
  developer, notes, categories), the icon, detection rules and assignments. Command lines,
  requirements, return codes, restart behavior and install time cannot be changed from Packman:
  publish a new version, or edit those in the Intune admin center.
- Restart behavior and maximum install time are tenant-wide defaults from Settings, not editable per
  package in the wizard. The architecture requirement follows the package's `AppArch`; there is no
  ARM64-only choice in the wizard.
- **Republish content** rebuilds the existing source folder and replaces the content served by the same Intune app. It preserves metadata, detection, commands and assignments, so review those separately when the installed application changes. For a new application version with supersedence, use **Create** and switch to **Upgrade existing**.
- PowerShell script detection rules can be viewed but not edited.
- **Delete from Intune** deletes the app in the tenant. There is no soft-retire, archive or undo. Use an Uninstall assignment to remove an installed app from devices.

### Assignments

- Assignments target security groups only. Packman does not create *All Devices* / *All Users*
  assignments, exclusion targets, or assignment filters — it can display an exclusion found
  on a group (**Apps assigned to group** in Advanced) but not create one.
- Per-package groups are assigned security groups. Packman does not create dynamic groups, and
  membership of a dynamic group cannot be edited by hand.
- Group display names must resolve unambiguously — a default group name from Settings that does
  not match exactly one Entra group is skipped, with a warning in the log.
- Adding or removing members needs `GroupMember.ReadWrite.All`; without it the panel reports a
  permission error rather than failing silently.

### Wizard and testing

- The remote test runs **Install** and **Uninstall** only — there is no Repair button.
- Remote testing needs WinRM enabled on the target (except a `localhost`, PsExec or Windows Sandbox run), firewall access, and administrative rights (the
  copy goes over `C$`). PsExec is not included; you supply it. The **User** context additionally needs somebody logged on.
- The wizard's Configure step takes one detection rule. Use the standalone **Upload to Intune** page
  when you need several.
- The standalone **Upload to Intune** page cannot set supersedence; use the wizard for that.

### Performance and scale

- The Applications list is loaded in full and then filtered, sorted and paged client-side. A very
  large tenant means a longer first load.
- **Apps assigned to group** scans every app in the tenant. It reports progress, but it is slow by
  nature.
- Nothing is scheduled or automated: Packman has no CLI, no batch import, and no background sync.

---

## Troubleshooting

| Symptom | Fix |
|---|---|
| *Set the Intune applications path in Settings first.* | Set it under Settings ▸ Packaging ▸ Paths. |
| *PSADT template not found.* | The template path must be the folder containing `Invoke-AppDeployToolkit.ps1` (or that script's path). |
| *IntuneWinAppUtil finished but produced no .intunewin file.* | A template of your own needs the full PSADT v4 runtime, not just the script. Clear **PSADT template path** to use the bundled one. |
| *Package version … already exists.* | Confirm the replace prompt (create), or delete the version folder / pick another version (upgrade). |
| *Sign in to Intune on the Settings page first.* | Sign in, then press **Test connection**, before uploading. |
| Connection test shows a failed read check | Review the HTTP status, consent and tenant access for that service. The write checks run separately. |
| Connection test reads *Read only: publishing will fail* | The sign-in lacks `DeviceManagementApps.ReadWrite.All`. Press **Test connection** again and accept the consent prompt, or grant the permission to the app registration with admin consent. |
| Connection test reads *Group creation not permitted* | Per-package groups are on but the token lacks `Group.ReadWrite.All` (or `Group.Create` for an app registration). Test the connection again and accept the prompt, grant it to the app registration, or turn the group options off. |
| The connection test passes but a change is refused | The test reads the permissions in the token and cannot see Entra roles or group ownership. Check the signed-in user's role for the operation. |
| *Detection needs a path and a file name.* | The upload is blocked deliberately — Intune would accept an incomplete rule and then never detect the app. |
| The app installs but Intune keeps reinstalling it | The detection rule does not match reality. Remote-test the package, check where it installs, and fix the rule on the app's Deployment tab. |
| An EXE package "succeeds" but installs nothing | The `<silent flags>` placeholder was never replaced. Open the script and put the installer's real silent switches in. |
| The in-app editor shows a plain note instead of code | The Edge WebView2 Runtime is missing. Install it, or use **Open externally**. |
| Remote test: *WinRM connection failed* | Run `Enable-PSRemoting -Force` on the target and allow WinRM through its firewall. To test on this computer, enter `localhost`: that needs no WinRM. |
| Remote test: *PsExec was not found* | Download PsTools from Microsoft Sysinternals and set **PsExec path** under Settings ▸ Testing ▸ Remote test, or put `PsExec64.exe` in a folder on `PATH`. |
| Remote test: *Could not write to \\\\PC\\ADMIN$* or *PsExec could not run the script* | The target needs File and Printer Sharing (the admin shares) reachable and your account must be an administrator there. Security software may block the `PSEXESVC` service PsExec installs. |
| Remote test: *Windows Sandbox is not installed* | Turn on the **Windows Sandbox** Windows feature (Pro, Enterprise or Education; virtualization enabled in firmware) and restart. |
| Remote test: *Windows Sandbox is already open* | Close the open sandbox window. Windows runs one sandbox at a time. |
| Remote test: *Windows Sandbox did not report back* | The sandbox did not start or its logon command did not run. Start Windows Sandbox by hand once to check it works, then run the test again. |
| Remote test: *The administrator prompt was declined* | A `localhost` test needs administrator rights to stage the package and run it as SYSTEM. Run it again and approve the Windows prompt. |
| Remote test: the status reads *unreachable* | The target did not answer a ping — check the name and that it is powered on. Some networks block ICMP while WinRM still works; try the run anyway. |
| Remote test: *No user is logged on…* | A **User** context run needs somebody signed in to the target. Use **System**, or log on first. |
| Upload failed partway | Read the per-upload log under `<Upload logs folder>\Upload\` (default `%LocalAppData%\Packman\Logs`); its path is printed at the start of the run. Packman tries to delete a known half-created app. If publication was confirmed or is uncertain it keeps the app and shows its ID, so check Intune before retrying. |
| Publish warning: *Intune did not report it as published within … minutes* | The app and its content are in Intune, but Intune was still processing them. The warning lists the supersedence and group assignments that were not done; add them on the app's Deployment tab once the app reads *Published*. Raise **Wait for Intune processing** under Settings ▸ Intune defaults to wait longer next time. |
| Group not assigned after upload | The name did not resolve to an Entra group. The log names it under *GROUP ASSIGNMENT*. |
| Create: *Packman cannot create folders and files in …* | Your account can read the packages folder but not write to it. Ask for Modify rights on that folder, or set another one under Settings ▸ Packaging. The setup checklist on the Create page shows the same check. |
| Publish result: *could not be copied back to …* or *packman.id could not be written* | The app is in Intune, signed, but the package folder was not writable: it keeps unsigned scripts and no `.intunewin`, and without `packman.id` Packman will not offer Republish content or Edit script for the app. Fix the access and republish. |
| Code signing: *is not in the CurrentUser or LocalMachine Personal store* | The certificate was removed, or its token is not plugged in. Import it or plug the token in, or choose another under Settings ▸ Packaging ▸ Code signing. |
| Code signing: *has no private key on this computer*, *expired on …* or *is not issued for code signing* | The certificate cannot sign. Use one with its private key here, inside its validity period, with the Code Signing usage. See [Which certificate to use](#which-certificate-to-use). |
| Code signing: *Could not reach the timestamp server* | The packaging computer cannot reach the address in **Timestamp server**. Check the proxy or firewall, or enter your CA's timestamp service. |
| Code signing: *carry a signature that does not verify* | A signed PowerShell file was edited after it was signed. Restore it from the PSADT template, or delete its signature block and publish again so it is signed with your certificate. |
| A signed package fails on devices with *is not digitally signed* or a publisher prompt | The devices do not trust the certificate. Deploy its root, and under AllSigned the certificate itself to Trusted Publishers. See [Making devices trust the signature](#making-devices-trust-the-signature). |
| Upload: *Failed to upload block … after 5 attempts* | The connection to Azure Storage (`*.blob.core.windows.net`) dropped repeatedly or is blocked. Check the proxy and firewall and publish again. |
| Upload: *Package is too large to upload* | The content would need more blocks than Azure Storage allows. Reduce the payload, or split the installer from data that can be delivered another way. |
| Publish: not enough disk space while building | The build needs about twice the package size free under `%LocalAppData%\Packman\Build` on the local disk. Free space and publish again. |
| Settings will not save | Packman writes to `%LocalAppData%\Packman\`; the page reports the actual error under the **Save settings** button. |

---

## License and security reporting

Packman is released under the [Apache License 2.0](../LICENSE). Bundled components keep their own
terms; see the [third-party notices](../THIRD-PARTY-NOTICES.md). Report vulnerabilities privately,
as described in [SECURITY.md](../.github/SECURITY.md); do not post secrets, tokens or tenant details in public
issues.
