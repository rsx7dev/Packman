# Packman privacy policy

Last updated: 1 January 2027

Packman is a desktop application that runs on your own computer. It is published by
[rsx7dev](https://github.com/rsx7dev) as open source under the Apache License 2.0. This policy
covers the Packman application as released in this repository.

## Summary

- Packman has no telemetry, no analytics, no crash reporting and no advertising.
- The publisher runs no servers for Packman and receives no data from it.
- Packman does not check for updates by itself.
- Packman connects to the network only when you ask it to, and then only to the services listed
  below. It works offline when you do not sign in to a tenant.

## Data Packman keeps on your computer

Packman stores its data in your Windows profile, under `%LocalAppData%\Packman`, and in the
package folders you choose. Nothing in these places is sent to the publisher.

| Data | Purpose |
| --- | --- |
| Settings (`appsettings.json`) | Your preferences, package folder paths, and the tenant ID, client ID and certificate thumbprint you enter for sign-in. No password or secret is stored in it. |
| Sign-in token cache (`msal.cache`) | Lets Packman sign in again without a browser after a restart. It is encrypted by Windows (DPAPI) for your Windows account. |
| Logs | A record of publish runs and errors, to help you troubleshoot. |
| Packages, builds, templates, downloads and test files | The installers and scripts you package, and the files built from them. |

You can remove all of it by deleting these folders. Uninstalling Packman does not send anything
anywhere.

## Data Packman sends, and to whom

Packman sends data only to the services below, and only as a result of an action you take.

| Service | When | What is sent or received |
| --- | --- | --- |
| Microsoft sign-in (`login.microsoftonline.com`) | When you sign in to your tenant | Your sign-in, handled by Microsoft. Packman never sees your password. |
| Microsoft Graph (`graph.microsoft.com`) | When you publish to, or manage apps in, Microsoft Intune | The app details you enter (such as name, description, publisher, logo, detection rules and assignments). Packman also reads from your tenant what it needs to show: your apps, their assignments and install status, and the names of groups, users and devices. |
| Azure Blob Storage (Microsoft) | When you publish an app | The encrypted `.intunewin` package, uploaded to the storage location that Intune provides for your tenant. |
| GitHub (`raw.githubusercontent.com`) | On your first publish | Downloads Microsoft's Win32 Content Prep Tool. Nothing of yours is sent. |
| WinGet | When you search for or download an app through WinGet | Packman runs the `winget` client on your computer, which contacts its configured sources. |
| Timestamp server (`timestamp.digicert.com`) | When you sign package files with your own certificate | A hash of the signed file, as is normal for code signing timestamps. |

Data sent to your Microsoft tenant is held by Microsoft under your organisation's agreement with
Microsoft and the [Microsoft Privacy Statement](https://privacy.microsoft.com/privacystatement).
The publisher of Packman has no access to it.

## Data the publisher collects

None. The publisher does not collect, receive, store, sell or share any personal, account or
device data through Packman.

## Changes

Changes to this policy are made in this file, and its history is public in this repository.

## Contact

Questions about this policy can be raised as an
[issue](https://github.com/rsx7dev/Packman/issues).
