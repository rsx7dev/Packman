# Changelog

All notable changes to Packman are recorded here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/). A release is cut by pushing a `v<version>` tag; see
[CONTRIBUTING.md](.github/CONTRIBUTING.md#releases).

## [Unreleased]

### Added

- A **Catalog** page lists apps whose silent switches, uninstall and detection are already known,
  from the public packman-catalog repository. **Download and use** fetches the installer, checks
  its SHA-256 and starts a new package with those values filled in, including the processes to
  close and the Intune detection rule.

## [1.3.0] - 2026-12-19

### Added

- A sun/moon button in the title bar switches between the dark and light theme without opening
  Settings. Settings ▸ Appearance shows the same choice.
- Settings ▸ Package layout: **Keep spaces in names** names package folders with spaces, for
  example `Google - Chrome Enterprise` from the new `%vendor% - %appName%` format. Off by
  default, so existing setups keep their underscores.
- Settings ▸ Package layout: the version folder has its own format, so it can carry the
  architecture (`%appVersion%_%arch%` gives `131.0_x64`). The default stays `%appVersion%`.

### Changed

- The version details that sat at the bottom of the sidebar are now under Settings ▸ About.

### Fixed

- Remote test in Windows Sandbox runs again. It stopped before the copy with "C:\ProgramData\Packman
  is not a safe place to stage an install that runs as SYSTEM", because the sandbox's own `C:\` is
  open to every user. That check still guards real computers.
- The suggested name in Intune no longer repeats the vendor when the application name already
  starts with it: "Contoso Reader 4.2.0", not "Contoso Contoso Reader 4.2.0".
- The same goes for the package name shown on the Upgrade, Publish, Upload and Remote test pages.

## [1.2.0] - 2026-12-18

### Added

- Applications: the list and the side panel show each app's icon from Intune, with the first
  letter of the name until it loads or when the app has none.
- App details ▸ App information ▸ **Edit** now changes the app's categories too, and the page
  shows the categories Intune has for the app.
- An installer: releases now include `Packman-<version>-win-x64.msi` beside the zip. Setup asks
  whether Packman is **Just for me** (`%LocalAppData%\Programs\Packman`, no administrator) or
  **For all users** (`C:\Program Files\Packman`), checks for the .NET 10 Desktop Runtime, adds a
  Start menu shortcut and upgrades in place. `ALLUSERS=1` installs or upgrades for all users silently.
- Settings ▸ Packaging ▸ **Script author** sets what is written to `AppScriptAuthor` (empty keeps
  the Windows user name), and the Package step has a **Script author** field for one package.
- Packman tidies up after itself at startup: logs older than 90 days in its local logs folder, and
  WinGet downloads and extracted icons older than 7 days. A logs folder set in Settings is left alone.
- Create checks that you can write to the packages folder before it starts, and says which folder
  needs Modify rights instead of "Access to the path is denied".

- Settings ▸ Code signing: **What to sign** chooses between all PowerShell files (as before), the
  deploy script only, or the deploy script plus files, folders and wildcards you list, which can
  reach scripts under `Files`.
- First-run setup: **PSADT template** lets you keep the built-in template or use your own, from a
  folder or a zip. Settings ▸ Packaging ▸ **PSADT template path** takes a zip too and unpacks it on save.
- Create step: the source can be a whole folder (**Folder** tab) or a zip, with **Unpack the zip** to
  choose between extracting it into `Files` and copying the archive. For a folder or unpacked zip,
  **Installer to run** picks which MSI or EXE inside is read and named in the install command.
- Create step: **Additional files** copies extra files, folders and zips into `Files` beside the source.
- Script editor: completion for PowerShell's own commands and parameters, parameter values,
  variables and `$adtSession` properties; `psadt-` step snippets; an example in hover; an outline
  (Ctrl+R), go to definition (F12) and re-indent (Shift+Alt+F).
- Script editor: advice underlined in yellow, with quick fixes: PSADT 3 names, unknown functions and
  parameters, `-ArgumentList` on MSI installs, and deferral without `-DeferRunInterval`.
- Script editor shortcuts: save all, close file, next and previous file, search the package,
  command palette, duplicate line, word wrap.
- Review step: Suggestions from the script, and one click to map the deferral exit code to Retry.
- Package step: Get the installer from WinGet, which searches the community repository and
  downloads the installer with the winget client.
- Application detail: the app's icon from Intune is shown, and an "App information" block in the rail
  changes the icon and edits the name, description, publisher, owner, developer and notes in Intune.
- Create step: Change icon is also offered under Package actions as soon as a package exists.
- The publish step's detection rule can now compare a registry value (as a version, text or
  number, with an operator such as "greater than or equal") or run a PowerShell detection script
  (up to 200 KB, with options to run as 32-bit and to enforce the signature check).
- **App information** in the publish step: description, owner, developer, notes and Intune
  categories (loaded from the tenant once you sign in, shown as pills to click on or off). The description falls back to the one
  Packman wrote before when left blank.
- Assignment options in the publish step: end-user notifications, an **Available from** time, a
  **Deadline** for Required assignments, and whether those times use the device's local time.
- A date and time picker for Available from, Deadline and file date rules: quick picks, a month
  calendar, hour and minute, common times, and the value read back with its weekday and how far
  away it is.
- Detection rules by file **date modified** or **date created**, with any comparison.
- A **Time zone** picker for file date rules: type the date in your local time (the default), UTC
  or any other zone. Packman converts it to the UTC value Intune stores and shows both.
- The detection editor shows File, Registry, MSI and Script as tabs and every check and comparison
  as a chip (`≥ at least`, `< before`), reads the rule back as a sentence, and can **Check on this
  computer** and copy the version, date or value it finds into the rule.
- Review lists the app information, categories, notifications and timing.

### Changed

- Releases: without a code-signing certificate the release job now publishes unsigned files with
  their SHA-256 checksums instead of failing.
- Remote test: **Test with** (WinRM, PsExec or Windows Sandbox) is now chosen in Settings ▸ Testing and
  used for every test. The test rail shows the method with a **Change…** button.
- Application detail: Manage members opens in the right-hand rail in place of the app's details,
  instead of a panel floating over the Deployment tab.
- Review step: while a package publishes, the right-hand rail shows the publish steps, the result and
  Done in place of "Publish readiness", and the summary of what is being sent stays on screen.
- Create step: Edit script, Remote test and Open folder moved from the "Package created" banner to a
  "Package actions" block at the top of the right-hand rail, with Start over, which now also clears
  the form before a package exists.
- Configure is decluttered. Name, deploy mode, detection and groups come first and stay open.
  Command lines, context, restart behavior and install time, and the requirements and return
  codes, now show as locked summaries from Settings ▸ Intune defaults; **Override for this app**
  opens requirements and return codes for one package, and **Reset to Settings** locks them again.
  App information, notifications and schedule, and supersedence are folded under a summary line.
  Upload to Intune gets the same locked summaries.
- Settings ▸ Intune defaults has **Owner**, **Developer** and **End-user notifications**, the
  starting values for each new package on Configure.
- The **Activity** button moved to the title bar, beside the connection pill, which now reads just
  *Connected* (tenant and account are in its tooltip).
- Settings has five tabs instead of nine: Connection, Packaging (Paths, Package layout, Code
  signing), Intune (Intune defaults, Group assignment), Testing (Remote test, Logs) and Appearance.
- The title bar shows just Packman; the page name stays in each page's header.
- Upload to Intune shows the package card once, in the rail; the form keeps Name in Intune and
  Change icon.
- Short hints on Configure and in Settings moved behind an ⓘ icon next to their heading.
- Review is a short summary, one line per Configure section, with the command lines folded.
- Motion: pages fade in when you switch to them, the left nav highlight slides to the current
  page, buttons press in and spring back, the activity strip rises in when a job starts, and
  confirmation dialogs fade in. All of it is off when Windows' Animation effects setting is off.
- More motion: the Settings gear turns as Settings opens, tab underlines slide between tabs,
  dropdowns grow out of their field, the group members panel slides in, publish steps pop their
  check or cross as they finish, a failed publish shakes its result, and confirmation dialogs
  fade out. Motion now also plays over Remote Desktop, which turns Windows' animation flag off.
- Settings is easier to read. Remote test (staging folder, PsExec) and Logs have their own tabs
  instead of sitting under Paths. The footer shows **Unsaved changes** while the form differs
  from the saved settings, and **Reset** is now **Discard changes**, enabled only when there is
  something to discard. Authentication puts the connection status and **Test connection** first,
  with shorter help text. Field labels use sentence case. The status rail names what it checks
  (Intune applications path, install commands), and **Wait for Intune processing** moved to its
  own Publishing section, since it is not sent to Intune.

### Removed

- The vendored `packages/` folder (149 MB of `.nupkg` files) and `NuGet.config`. Packages are
  restored from nuget.org, and the offline build instructions are gone with them.
- The automated tests, `check.sh` and the helper scripts are no longer in the repository, together
  with the vendored test packages. CI still restores, builds, publishes and smoke-launches the app.
- The unused Martian Mono font.
- Remote test no longer suggests a detection rule from the test machine. Set it on Configure.

### Fixed

- Upgrading a package no longer replaces its script author with whoever ran the upgrade.
- A publish that could not copy the signed scripts and the `.intunewin` back to the package folder
  now says so in the result, not only in the log.
- An icon that could not be saved into the package is reported on the Package step instead of
  being dropped silently.
- The packages folder check also tries to create a folder, so a share that allows files but not
  folders is caught at setup.
- Script editor: Ctrl+C, Ctrl+X and Ctrl+V, the context menu's Cut, Copy and Paste, and the same
  keys in the Functions search box now use the Windows clipboard directly.
- Application detail: the page scrollbar sits in the right margin instead of against the cards.
- Leaving the script editor with Back to package or Continue to configure now offers to save unsaved
  changes, so the publish checks no longer read the old script from disk.
- Review now blocks **Publish** when Configure has a problem (for example a deadline before the
  app becomes available), and the message clears once it is fixed.
- The PSADT template's sample "You can customize text…" prompt is removed from generated scripts.
- Group search asks for directory access itself instead of needing a visit to Advanced first.
- MSI packages show the product's icon (read from the MSI's Icon table).
- Settings refuses to save a PSADT template folder that is not a PSADT template.
- The Applications search box and filters line up: same height, fill and outline.
- Buttons, categories, steps and activity lines have screen-reader names.
- The Applications list now loads by itself after you sign in, instead of staying empty until
  you press Refresh.
- EXE packages now uninstall through `Uninstall-ADTApplication`, which runs the uninstaller the
  app registered in Apps & features (matched by a display name starting with the app name).
  Running the setup file again with uninstall switches never removed NSIS or Inno apps.
- A certain (High) detection of an Inno Setup, NSIS or WiX Burn installer fills in its silent
  install and uninstall switches, so the script no longer waits on `<silent flags>`. Switches you
  typed are kept.
- Names read from an installer drop the version they repeat ("7-Zip 24.09 (x64 edition)" becomes
  "7-Zip (x64 edition)"), vendors drop e-mail and web addresses, and an EXE version uses the file
  name's dotted form of the same number (Notepad++ 8.71 becomes 8.7.1).
- **Updated** in the Applications list was off by your timezone offset, and so was the
  **Updated: Last 7 days** filter; the date column now shows local dates.
- First-run setup offers to create a packages folder that does not exist yet (press **Get
  started** again), and shows the read-only warning before it continues instead of closing over it.
- Create: **Installer to run** no longer goes blank after a second folder or zip is loaded, and
  switching **Unpack the zip** off and on keeps the installer you picked.
- Create: **Start over** returns the source picker to File, **Command arguments** is hidden for a
  zip that is copied as it is, and a failed build no longer leaves an empty application folder.
- WinGet import: a cancelled or refused download no longer leaves its folder behind.
- Script editor: Ctrl+K Ctrl+C comments the line again instead of copying it.
- Script editor: re-indent (Shift+Alt+F, Ctrl+K Ctrl+D) works on scripts whose comments contain
  quotes, which includes the PSADT template.
- Script editor: the status bar counts warnings instead of saying "No problems", and Ctrl+F12
  goes to a definition as the context menu says.
- Review: **Map it to Retry** now sticks. A settings save, or hiding the navigation, used to put
  the default return codes back.
- Configure: the per-package group name shows the package's name on the first visit.
- Settings: certificates installed while Packman is open appear the next time Settings opens.
- Code signing errors no longer print the Windows error code twice.
- WinGet results and the files in the editor's package tree have screen-reader names.
- Script editor: a package folder removed outside Packman no longer raises an error when the
  file tree refreshes.

### Security

- Publishing copies the package's Application folder to a private build folder under
  `%LocalAppData%\Packman\Build`, then signs, packs and uploads that copy. A change made on the
  share during a publish no longer reaches the signature or the uploaded `.intunewin`. The signed
  scripts and the `.intunewin` are copied back to the package folder afterwards, as before.
- **Let the sandbox use the network** is off by default for new settings: a package under test
  could otherwise reach everything the computer can. Saved settings keep their choice.
- The script editor page carries a Content-Security-Policy: only its own files run, and it loads
  nothing from elsewhere. Its script moved from the page into `editor.js`.
- Code signing keeps a PowerShell file's existing signature only when Windows verifies it (or it is
  Packman's own intact signature from the configured certificate). A file that was changed after
  signing, or only carries the text of a signature block, stops the publish before anything is
  signed; previously it was skipped and shipped as is.
- The Advanced screen asks for `Group.Read.All` instead of `Group.ReadWrite.All`. Creating a group
  per package asks for `Group.ReadWrite.All` when you publish (or test the connection) with that
  option on, and an app registration needs `Group.Create` and `Group.Read.All` instead of
  `Group.ReadWrite.All`.
- Graph requests, including the next page of a list, are refused for any host other than
  `graph.microsoft.com`, so the sign-in is never sent elsewhere.
- Remote test over PsExec runs PsExec only when it carries a valid Microsoft signature.
- Remote, local and Windows Sandbox test copies no longer follow junctions or symbolic links in
  the package folder.
- The crash log under `Logs\Errors` is redacted like the console.
- MSAL.NET updated from 4.67.2 to 4.93.0; versions before 4.81 put HTTP response headers in
  exception text.
- Release builds: GitHub Actions are pinned to commits, and the signing job runs in the protected
  `release` environment.

## [1.1.0] - 2026-12-03

The first public release.

### Accessibility

- Status text marked as a live region is now announced by screen readers: generation and publish
  progress, results, errors and save confirmations. WPF records the setting but raises nothing by
  itself.
- Readiness rows, app tiles and page headers are exposed to screen readers with a name, for example
  "Detection: Ready, ok".
- Windows contrast themes are honoured: surfaces, text, lines and the accent take the system's own
  colours, and the app follows the theme being switched on or off while it runs.
- **System** theme follows a change of the Windows light/dark setting without a restart.
- In the light theme the selected-row bar, tab underline, progress fill and radio dot use a darker
  amber that holds 3:1 against every surface (the brand fill was 2.2:1 on white), and the chosen
  segment of a two-way toggle has a visible outline.

### Fixed

- When Intune is still processing a new app after the wait, the warning now lists what was not done
  (the supersedence, each group that was not assigned, and per-package groups that were not created)
  instead of only saying that follow-up did not finish. The wait, 10 minutes by default, is the new
  **Wait for Intune processing** setting under Settings ▸ Intune defaults.
- The publish log names every file it signed and says how many, instead of reporting only the
  deployment script.
- A new app's package file is recorded in Intune as `<vendor>_<name>_<version>.intunewin`, so apps
  can be told apart in the admin center. Every app used to read `IntunePackage.intunewin`. Apps
  published earlier keep their name.
- Detection: a registry key pasted with its hive (`HKLM:\SOFTWARE\…`, `Computer\HKEY_LOCAL_MACHINE\…`)
  is no longer prefixed with the hive a second time; MSI product codes must be GUIDs and are sent as
  `{UPPER-CASE}`; versions must be one to four numbers; the standalone Upload page asks for the same
  fields as the wizard and offers "not equal"; a blank version pre-fills "File exists".
- Detection rules are marked "32-bit app on 64-bit" only for x86 packages. Every file rule used to
  be, which sent `%ProgramFiles%` paths of 64-bit apps to Program Files (x86).
- Upgrade repoints the script when the installer's file name has an apostrophe, and removes the
  previous installer when its name has a `$` or a backtick.
- Generation warns when no installer was found for the command it writes, and preflight blocks a
  script that names a file missing from `Files` or runs an installer with the command for the
  other kind (MSI/EXE).
- Settings ▸ Code signing lists only certificates that can sign code, so the sign-in
  certificate in the same store can no longer be picked by mistake.
- Code signing signs every unsigned PowerShell file in the package (the template's Extensions
  module was left unsigned), refuses a certificate that is expired, not yet valid, without a
  private key or not issued for code signing, names the timestamp server when it cannot be
  reached, and no longer falls back to DigiCert when the timestamp server is empty.
- Security: a package's `config.psd1` is never evaluated as PowerShell by the remote-test monitor;
  the folders above a custom staging folder must be administrator-only; line breaks in installer
  metadata cannot inject script; the upload log file is redacted like the console; copy and
  delete no longer follow junctions on the share.
- Generation adds `RequireAdmin` (and any other missing `$adtSession` entry) instead of skipping
  it; PSADT 4.2 templates dropped that entry.
- Deleting or replacing a package clears read-only attributes first; PSADT ships read-only files,
  which made the delete fail with "access denied".
- Console lines keep the order they were logged in across threads.
- An indeterminate progress bar sweeps instead of drawing as a full, static bar.
- The font stack loads as intended: Segoe UI Variable and Cascadia Mono where Windows has them, with
  the bundled Instrument Sans and JetBrains Mono as fallbacks. A pack URI in the family list had
  broken every name around it, so the UI always fell back to Segoe UI and Consolas.

- Remote test no longer reports a failed install as succeeded when the exit code is above
  0x7FFFFFFF (HRESULT and crash codes, `exit -1`) or cannot be read. A cancelled run reads as
  cancelled, and known exit codes are explained.
- **Replace package** builds the new package beside the existing one and swaps it in at the end; a
  cancel or failed copy leaves the existing package and its `packman.id` untouched. The prompt says
  what is discarded and whether the folder is linked to an Intune app.
- A source path that does not exist fails generation instead of producing a package without an
  installer; a path pasted with quotes is accepted, and an `.msi` whose product code cannot be read
  is still packaged as an MSI.
- Upgrade replaces only the package's own installer, not every file the script runs from `Files\`,
  and warns about the others and about an MSI/EXE switch. Preflight flags
  `{PRODUCT-CODE-PLACEHOLDER}`.
- The detection rule applied from Remote test survives the first visit to Configure.
- **Registry key exists** with a blank value name builds a key-exists rule instead of an error.
- The app detail page no longer saves detection rules it failed to load, which replaced the app's
  rules in Intune. A rule Intune rejects is put back and its editor reopened; incomplete rules are
  refused before saving. Republish can be cancelled from the detail page.
- Graph requests that can be replayed are retried on 408, 500 and 502 as well as 503 and 504.
  Report queries are retried as reads, and an unavailable status report no longer fails the app
  detail page.
- A sign-in that expires during a publish reports itself instead of failing inside a UI update.
- Publishing a package folder already linked to an app in the tenant asks before creating a second
  app. A failed publish says whether the half-created app was removed.
- All publish paths upload the package's icon; an upgraded package publishes with its own
  architecture. A new or rebuilt package starts Configure from the defaults again.
- Default groups from Settings are resolved by exact name; a name shared by several Entra groups is
  skipped with a warning instead of picking one.
- Closing Packman during a remote test or upgrade asks first, and the close no longer waits forever
  on a job that does not stop.
- The Application detail page's `detection.xml` check, which could never pass, is gone.

### Security

- Upgrade deletes the previous installer only when its name from the script is a plain file name
  inside the new package's `Files\`, and writes a new product code only when it is a braced GUID.
- When more than one package folder claims the same app, none is used for Republish content or
  Edit script; previously the newest date written in the (editable) `packman.id` won.
  `packman.id` ids with path or query characters are ignored.
- A per-package group that already exists is still reused, and the log now says so.

- Remote test stages packages in `C:\ProgramData\Packman` instead of `C:\Temp\Packman`. Before the
  copy the folder is made owner Administrators, inheritance off, SYSTEM and Administrators only; a
  folder there that other accounts could change is renamed aside, and the run stops if the folder
  cannot be secured. A logged-on-user run gets read access to its own package folder and write
  access to its console log only.
- Interactive sign-in asks only for read scopes (`User.Read`, `DeviceManagementApps.Read.All`).
  The write scope is requested when first needed (publishing and app changes); group and device
  scopes are requested only when the Advanced screen opens, and group features elsewhere point
  there until they are granted.
- Settings recommends a dedicated app registration while the shared Microsoft Graph Command Line
  Tools client is in use, and the manual documents how to create one.

### Changed

- The Create package stepper shows each step as a card with a line on what it involves
  (*Installer and details*, *Detection, requirements, groups*, *Check, then send to Intune*);
  the current step is filled with the accent tint and a finished one shows a tick.
- The group members panel on an app's Deployment tab has a **Users | Devices** switch that sets both
  the member list and the search, so a search for a person no longer fills up with devices. Users
  are found by name, email, sign-in name or surname (it was display name only) and show their
  sign-in name; devices show their operating system. Each search returns up to 20 results instead
  of 8 of each kind. The panel counts members by kind, notes when a group mixes users and devices,
  and says when the object you picked was already a member. Its link on the group row now reads
  **Manage members**.
- `IntuneWinAppUtil.exe` is no longer shipped with Packman, because Microsoft's license terms do not
  allow redistributing it. With **IntuneWinAppUtil Path** empty, Packman downloads version 1.8.7 from
  Microsoft's repository on the first publish, checks its SHA-256, keeps it in
  `%LocalAppData%\Packman\Tools` and checks the hash again before every publish. A computer that
  cannot reach `raw.githubusercontent.com` needs the tool downloaded by hand and its path set in
  Settings.
- `Microsoft.Management.Infrastructure.Runtime.Win` is restored from nuget.org instead of the
  vendored `packages/` folder, for the same reason; the first restore on a machine needs nuget.org.
- CI no longer runs on pushes to `codex/**` branches.
- The Settings tab **Network paths** is now **Paths**.
- The Package layout tab no longer lists fixed **Application** and **Intune** rows; the example
  tree shows them.
- Package preview: the "MSI package" facts are gone, **Upgrade code** is shown, and a warning
  appears only where the MSI disagrees with the chosen architecture or install context.
- Script warnings from generation show on the **Package generated** card with an **Edit script**
  link, not only in the console.
- Preflight blocks publishing while a 4.2 template's Install or Uninstall phase is empty.
- On wide windows the form pages stay a centred 860px column and the side rail grows from 312px
  to 480px.
- The title bar pill names the tenant (`Connected · contoso`) instead of *Connected · your*; an
  app registration shows its tenant domain or ID.
- The Package step rail no longer shows the Installer / Output share / Intune connection readiness
  rows; it shows the package preview and what was read from the installer.
- An unrecognised EXE lists no switches instead of untested guesses. A recognised EXE also shows
  the setup program's architecture and whether it is signed.
- An MSI shows the options its dialogs set and its features, each with **Add**.
- Loading another installer replaces the name, manufacturer and version the previous installer
  filled in, and keeps values typed by hand.
- **Generate package** is disabled until the installer, name, manufacturer, version and output share
  are set; its tooltip names the first missing item.
- Package preflight runs on entering Configure and Review. The rail shows its state, Review lists the
  issues, and **Publish** stays disabled until the package is clean.
- Remote test runs the same preflight and lists issues as warnings in the log.
- The remote copy runs asynchronously and can be cancelled; cancelling ends robocopy's process tree
  and removes the test task from the target.
- The Settings connection test skips the device and user read checks until those scopes are granted.
- CI runs `./check.sh`, so every test program runs, not two of them.
- The README is a short landing page. The feature guide moved to `docs/MANUAL.md`, and the contributor
  sections (preview utility, releases, offline builds, project layout) moved to CONTRIBUTING.md.

- First-run setup asks one question, the packages folder, instead of five steps. Connecting to
  Intune and the package folders are set in Settings, which no longer has **Run setup again**.
- An empty **PSADT Template Path** or **IntuneWinAppUtil Path** uses the bundled copy, so only the
  packages folder is needed to start packaging.

### Removed

- Internal design drafts and review notes, and the tooling folders that generated them, ahead of
  publishing the source.
- `docs/UI-DESIGN.md` and `docs/PRO-INTEGRATIONS.md`: design notes for work that is finished or not
  part of the community edition. The manual and CONTRIBUTING.md cover what contributors need.

### Added

- Remote test has a **Test with** choice: **WinRM** (as before), **PsExec** or **Windows Sandbox**.
  - **PsExec** tests a remote computer that has no WinRM, over the admin shares. Packman does not
    include PsExec (its license does not allow redistribution); set **PsExec Path** in Settings ▸
    Paths or put `PsExec64.exe` on `PATH`. The scripts run on the target as SYSTEM and only if their
    SHA-256 matches.
  - **Windows Sandbox** runs the test in a clean, disposable Windows on this computer, with options
    to close the sandbox after the run and to turn its network off. Nothing is installed on a real
    device. Detection discovery does not run for a sandbox test.
- `CODE_OF_CONDUCT.md`.
- **Package folder name** in Settings ▸ Package layout: a format of `%vendor%` and `%appName%` with
  at most one `\` (default `%vendor%_%appName%`, unchanged). The version is always its own
  subfolder; a format with `%appVersion%`, without `%appName%`, or with unknown tokens or invalid
  characters is refused and blocks **Save settings**. Upgrade puts the new version beside the
  existing one whatever the format is now, and linked packages are also found under
  `Vendor\App\Version`.
- One-click suggestions for extra folders (Documentation, Source, Detection) and an example package
  tree on the Package layout tab.
- Settings ▸ Paths: **Staging Folder on Target** (a local folder on Remote test targets; Packman
  stages in its own `Packman` subfolder there, empty uses `C:\ProgramData`), **Upload Logs Folder**
  with **Open logs folder** (falls back to the local folder when it cannot be written, and the
  console says so), and a read-only **PSADT Log Folder** read from the template's
  `Config\config.psd1`.
- PSADT 4.2 templates: the install and uninstall phases are found in
  `New-Variable -Name Install -Value { }` blocks as well as the 4.0/4.1
  `<Perform … tasks here>` markers, or under a `## MARK:` heading. The console logs the template's
  PSADT version and layout.
- Remote test on this computer: enter `localhost` (or this computer's name) and the run needs no
  WinRM. One administrator prompt per run starts a helper that stages the package and runs the
  same scheduled task, so the install still runs as SYSTEM or in your session.
- Console: resize from its top edge, collapse to the header (it reopens on a warning or error),
  warning and error counts, **Issues only**, and a pop-out into its own window. The state is kept
  as you move between pages.
- Bundled PSADT 4.1.8 template with its runtime (`Invoke-AppDeployToolkit.exe` and the
  `PSAppDeployToolkit` module), copied beside `Packman.exe`. Licenses are in THIRD-PARTY-NOTICES.md.
- `tests/BundledToolsTests.py`, run by `check.sh`: the template has its runtime, the script matches
  the runtime version, and `IntuneWinAppUtil.exe` is the pinned build.
- `tests/DocsLinkTests.py`, run by `check.sh`: checks relative links, `#` anchors, image alt text,
  heading levels, code fence languages, repo paths in code fences and leaked internal references in
  the tracked markdown. `--external` also fetches every web link before a release.
- **Before your first package** card on the Create page: output share, PSADT template,
  IntuneWinAppUtil and sign-in, each with an **Open settings** link, plus the EXE switches step. Its
  dismissal is saved in settings.
- **Cancel** for remote test runs.
- `tests/Packman.Tests` xunit project, run by `check.sh` on Windows.
- Tag-triggered release job: builds with the tag's version, signs `Packman.exe` and `Packman.dll`,
  and publishes a zip and its SHA256 as a GitHub Release.
- HOWTO instructions for checking the signature and hash of an `IntuneWinAppUtil.exe` of your own.
