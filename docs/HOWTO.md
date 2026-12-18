# PACKMAN — Quick start

Installer file to published Intune app, in the shortest path that works. Every step links to the
full explanation in the [Packman manual](MANUAL.md).

> Before you start: Windows, the .NET 10 Desktop Runtime, and an Intune account with the required
> Graph permissions — see [Requirements](../README.md#requirements), and
> [Get started](../README.md#get-started) to install Packman. The PSADT v4 template is
> included; `IntuneWinAppUtil.exe` is downloaded from Microsoft on your first publish.

---

## 1. Set it up once

On first launch Packman asks one question: the **Packages folder** where packages are written (see
[First-run setup](MANUAL.md#first-run-setup--the-settings-page)). The PSADT v4 template is
included, and Packman downloads `IntuneWinAppUtil.exe` itself on your first publish, so there is
nothing else to download or locate.

To publish, open **Settings ▸ Authentication**, press **Sign in** (interactive needs no app
registration), then **Test connection** to check read access and publishing permission (it reads the
token's permissions and changes nothing). Sign-in asks for read access only; Packman asks
for write permission the first time you publish or change an app, and for directory access when
you open **Advanced**. A dedicated app registration is recommended over the shared default client:
see [Dedicated app registration](MANUAL.md#dedicated-app-registration). Packaging works without
signing in.

Code signing, group-assignment defaults, Intune defaults and the theme are optional. Until you
dismiss it, the **Create** page shows a **Before your first package** card listing anything still
missing, with a link to the setting that fixes it.

### Using your own IntuneWinAppUtil.exe or PSADT template

Packman bundles PSADT 4.1.8. Microsoft's Win32 Content Prep Tool is not bundled, because its license
terms do not allow redistributing it: on your first publish Packman downloads version 1.8.7 from
[microsoft/Microsoft-Win32-Content-Prep-Tool](https://github.com/microsoft/Microsoft-Win32-Content-Prep-Tool),
checks its SHA-256 and keeps it in `%LocalAppData%\Packman\Tools`. Microsoft's license terms for the
tool apply to your use of it. On a computer that cannot reach `raw.githubusercontent.com`, download
the tool yourself and set **IntuneWinAppUtil path**.

To use another build, set **IntuneWinAppUtil path** or **PSADT template path** under
**Settings ▸ Packaging ▸ Paths**; empty uses Packman's own. Check a tool of your own before you point
Settings at it:

```powershell
Get-AuthenticodeSignature .\IntuneWinAppUtil.exe | Format-List Status, SignerCertificate
Get-FileHash -Algorithm SHA256 .\IntuneWinAppUtil.exe
```

`Status` must be `Valid` with a *Microsoft Corporation* signer. Keep it outside the share Packman
writes packages to.

## 2. Generate the package

**Create** → drag your MSI or EXE onto the **Source** field (a zip or a whole folder works too,
and **Additional files** takes anything else the install needs). Name, manufacturer,
version and icon are filled from the installer; correct anything you disagree with, pick
**x64** or **x86** and **System** or **User**, then **Generate package**. The button stays disabled until the
installer, name, manufacturer, version and output share are set; its tooltip says which is
missing. Dropping a different installer replaces the values the last one filled in, but keeps what
you typed.

→ [Creating a package](MANUAL.md#creating-a-package) — including exactly what an MSI fills in
versus an EXE, and where the package lands on disk.

## 3. Fix the script (EXE packages only)

An MSI package usually runs as generated. For an EXE, the installer panel in the right rail
names the installer type and lists its silent switches; **Add** them to **Install arguments** and
**Uninstall arguments** before generating. Anything left empty is written as the `<silent flags>` /
`<uninstall flags>` placeholders — open **Edit script**, replace them with the real switches, then
Ctrl+S. Configure and Review flag leftover placeholders, and **Publish to Intune** stays disabled until they
are gone.

→ [Editing the deploy script](MANUAL.md#editing-the-deploy-script)

## 4. Test it on a real machine (recommended)

**Remote test** → enter a **Computer** name, then press the ping icon. Choose a **Context**
(**System** or **User**) to match the app’s Intune install behavior and the **Deploy mode** you
will publish with, then **Install** — it stages the package in `C:\ProgramData\Packman` (or under the **Staging folder on target** from Settings ▸ Testing ▸ Remote test; SYSTEM and Administrators only),
runs the same `Invoke-AppDeployToolkit.exe` command line Intune will, and streams the PSADT log live.
Package problems such as a leftover EXE placeholder show as warnings at the top of the log, and
**Cancel** stops a run. Set the detection rule on Configure from where the app really installed. Verify
**Uninstall** on the test device too; test devices need WinRM and admin-share access. No WinRM on the test device? Choose **PsExec** under **Test with** in Settings ▸ Testing (you supply PsExec; see the manual). No test machine? Choose **Windows Sandbox** there for a clean, disposable Windows, or enter `localhost` to test on this computer with one administrator prompt.

→ [Remote testing](MANUAL.md#remote-testing)

## 5. Publish

**Continue to configure**, then:

1. Check the **Name in Intune**.
2. Confirm the **Detection method** — MSI packages default to the product code; anything else needs
   a path.
3. Use **Silent** for unattended Intune deployment and verify that both commands need no user input.
4. Add groups under **Assignments**, each with its own intent (Required / Available / Uninstall).
5. Press **Continue to review**, check the summary, then **Publish to Intune**.

→ [Publishing to Intune](MANUAL.md#publishing-to-intune)

---

## Where to go next

| I want to… | See |
|---|---|
| Roll out a new version of an existing package | [Upgrading a package](MANUAL.md#upgrading-a-package-to-a-new-version) |
| Publish a package I already built | [Upload to Intune (standalone)](MANUAL.md#upload-to-intune-standalone) |
| Browse, filter, edit or delete tenant apps | [Applications](MANUAL.md#applications--browsing-your-tenant) |
| Bulk-add PCs to a group, or see what targets a group | [Advanced](MANUAL.md#advanced--directory-tools) |
| Know what Packman deliberately does not do | [Limits](MANUAL.md#what-packman-cannot-do) |
| Fix an error message | [Troubleshooting](MANUAL.md#troubleshooting) |
| Find the logs | [Where things live on disk](MANUAL.md#where-things-live-on-disk) |
