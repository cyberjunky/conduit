[![GitHub Release][releases-shield]][releases]
[![GitHub Activity][commits-shield]][commits]
[![License][license-shield]](LICENSE)
![Project Maintenance][maintenance-shield]

[![Donate via PayPal](https://img.shields.io/badge/Donate-PayPal-blue.svg?style=for-the-badge&logo=paypal)](https://www.paypal.me/cyberjunkynl/)
[![Sponsor on GitHub](https://img.shields.io/badge/Sponsor-GitHub-red.svg?style=for-the-badge&logo=github)](https://github.com/sponsors/cyberjunky)

# Conduit

<img src="src/Conduit.App/Assets/AppIcon.png" width="96" align="right" alt="">

**Conduit** is a Windows 11 client for [OpenVPN](https://openvpn.net/community/), built with WinUI 3 on .NET 11.
It replaces the classic *OpenVPN GUI* and uses the same profiles, with:

- **Connections.** Your profiles as cards, with status, live download and upload rate, and connect/disconnect. While a profile connects, its log runs in a small console on the card. The ⋯ menu has details, connect at start, edit, show in Explorer, log file, forget password and delete.
- **Profile page.** Connected time, traffic, peak rates, VPN address and server, a live two-minute throughput chart and the connection log.
- **Statistics.** Traffic per day (7, 30 or 90 days), time connected, the share of each profile and recent sessions.
- **Notification area.** The icon shows the state; right-click to connect or disconnect any profile.
- **Sign-in prompts** for username and password, private-key passphrase, static and dynamic (CRV1) challenges, CR_TEXT and web (SSO) sign-in.
- **Import** by file picker or drag and drop, **start at sign-in**, and **notifications** when a connection comes up or drops.

## Screenshots

![Connections: every profile with its status and live rates, and the log of a profile that is connecting](docs/screenshots/connections.png)

| Profile | Statistics |
|---|---|
| ![Profile: connected time, traffic, peak rates, a live throughput chart and the log](docs/screenshots/profile.png) | ![Statistics: traffic per day, time connected and the share of each profile](docs/screenshots/statistics.png) |

| Settings |
|---|
| ![Settings: startup, notification area, notifications and the installed OpenVPN](docs/screenshots/settings.png) |

## Prerequisites

| | |
|---|---|
| Windows | Windows 10 version 2004 (build 19041) or later, or Windows 11; x64 or ARM64 |
| OpenVPN | OpenVPN 2.6 or later with the **Interactive Service** (the default). If it is missing, Conduit installs it for you (see below). |
| Rights | Administrator rights only once, to install or update. The app itself runs without them. |

Nothing else needs to be installed: the .NET runtime and Windows App SDK are included.

## How it works

Conduit does not contain a VPN. It uses the installed OpenVPN: `openvpn.exe`, the DCO/TAP drivers and the **OpenVPN Interactive Service**. Conduit asks the Interactive Service to start `openvpn.exe` for a profile, then controls it through the management interface: state, byte counts, log lines and password requests. Routes, DNS and the adapter are set up by the Interactive Service, exactly as with the classic GUI.

## Installation

Download **ConduitSetup.exe** from the [latest release](https://github.com/cyberjunky/conduit/releases/latest) and open it. If Windows shows *Windows protected your PC*, click **More info** and then **Run anyway**: Conduit is signed with its own certificate, which Windows does not know.

Setup asks for administrator rights, downloads the version for your computer (x64 or ARM64), checks its signature, trusts the certificate and installs the package. Conduit then shows up in *Start* and *Settings → Apps* like any other app. Run Setup from an account that is an administrator: Windows installs the app for the account that confirms the prompt.

For scripts, `ConduitSetup.exe /quiet` installs or updates without a window. Trusting the certificate allows only packages signed with its key; see [SECURITY.md](SECURITY.md).

**OpenVPN itself.** If OpenVPN is not installed yet, Conduit shows **Install OpenVPN** on the *Connections* page (and offers it when you connect). That runs [winget](https://learn.microsoft.com/windows/package-manager/winget/) to install the official OpenVPN from openvpn.net, checked against the hash in the winget repository, with one UAC prompt. Only what Conduit uses is installed: `openvpn.exe`, the Interactive Service and the drivers; the classic OpenVPN GUI, the auto-start service, documentation and samples are left out. Without winget, install OpenVPN from [openvpn.net](https://openvpn.net/community-downloads/); the *OpenVPN GUI* component is not needed.

**Updating OpenVPN:** *Settings → OpenVPN → Check for updates* asks winget for the latest version, and **Update OpenVPN** installs it with one UAC prompt. The parts of OpenVPN that are installed stay the same. All VPN connections are closed during the update.

**Updating Conduit:** use *Settings → Updates → Check for updates*, or open Setup again. With *Check for updates every day* (off by default) Conduit tells you about new versions of itself and of OpenVPN. It never installs anything by itself. Setup closes Conduit, and its connections, before it installs; profiles, settings and history are kept.

## Usage

1. Put your `.ovpn` profiles in `%USERPROFILE%\OpenVPN\config` (the same folder as the classic GUI), or drop them on the *Connections* page.
2. Click **Connect** on a card. Conduit asks for what the server needs; tick *Remember* to save the password.
3. Click the card for the live chart and the log. *Statistics* shows your traffic over time.

Closing the window keeps Conduit in the notification area (switch this off in *Settings*). **Exit** from the tray menu disconnects every profile first: a VPN never keeps running without the app that shows it.

### Where things are stored

| What | Where |
|---|---|
| Your profiles (same as the classic GUI) | `%USERPROFILE%\OpenVPN\config` |
| Shared profiles (read-only here) | `C:\Program Files\OpenVPN\config` |
| OpenVPN logs | `%USERPROFILE%\OpenVPN\log` |
| Settings, history, window position | `%LOCALAPPDATA%\Conduit` (Windows keeps the installed package's copy in its own app data folder) |
| Saved passwords | Windows Credential Manager, entries named `Conduit/...` |
| Start at sign-in | The package's startup task (*Settings → Apps → Startup*), only when switched on |

## Security

- **No administrator rights.** The app runs as you. It adds no service, scheduled task, firewall rule or group membership, and the package asks for no capabilities beyond running as a desktop app.
- **Management interface** on `127.0.0.1` only, a fresh port per connection, protected by a random password that reaches `openvpn.exe` through its stdin. It is never on a command line or on disk.
- **Saved passwords** only when you tick *Remember*, in Windows Credential Manager (your account, this computer). A saved password that is refused is deleted. One-time codes and challenge responses are never saved.
- **Import** copies a profile and the key files it names into its own folder. Paths that leave that folder (`..`, absolute paths) are not followed. Deleting a profile moves it to the Recycle Bin.
- Sign-in links from the server are opened only if they are `http` or `https`.
- **Updates** come from this repository's GitHub releases. Setup is started, and a package installed, only when it is signed with Conduit's release certificate. The check sends nothing about your computer. OpenVPN updates come from openvpn.net through winget, which checks them against the hash in its repository.

Please report vulnerabilities privately, as described in [SECURITY.md](SECURITY.md).

## Uninstall

Remove **Conduit** in *Settings → Apps → Installed apps*. Your profiles and OpenVPN itself stay. To also remove saved passwords, use *Settings → Remove saved passwords* in Conduit first.

## Troubleshooting

- **"The OpenVPN Interactive Service is not running"**: start *OpenVPN Interactive Service* in *Services* (`services.msc`) and set it to start automatically, or reinstall OpenVPN with that component.
- **A profile outside your config folder is refused**: the Interactive Service only starts such profiles for members of *OpenVPN Administrators*. Import the profile instead, or move it into `%USERPROFILE%\OpenVPN\config`.
- **Connection fails**: open the card (or its log file from the ⋯ menu). The console on the card shows the last lines while connecting.

## Building from source

Requirements: the [.NET 11 SDK](https://dot.net) on Windows. Visual Studio is optional.

```powershell
# Build and run the tests
dotnet build Conduit.slnx -p:Platform=x64
dotnet test --project tests\Conduit.Core.Tests -p:Platform=x64

# The app in one folder (artifacts\publish\win-x64); runs the unit tests first, -SkipTests skips them
.\publish.ps1
.\publish.ps1 -Runtime all            # x64 and ARM64

# Signed MSIX package from the published folder: artifacts\Conduit-<version>-win-x64.msix
.\msix.ps1                    # add -Publish to run publish.ps1 first, -Runtime all for x64 and ARM64
.\msix.ps1 -Install           # also install it on this computer
```

`msix.ps1` needs no Windows SDK: `makeappx` and `signtool` come from the `Microsoft.Windows.SDK.BuildTools` NuGet package that the build already downloads. The first run creates a self-signed code-signing certificate (*CN=Conduit self-signed*, valid for 5 years) in *Current User → Personal* and reuses it afterwards, so new packages can update installed ones. Its public part is saved as `artifacts\Conduit.cer`. Increase `<Version>` in `Directory.Build.props` for each release you hand out.

### Making the screenshots

The screenshots come from a Debug build in demo mode. It shows made-up profiles, history and a live-looking connection from a folder of its own, and never starts OpenVPN or touches your profiles, settings or history:

```powershell
.\src\Conduit.App\bin\x64\Debug\net11.0-windows10.0.26100.0\win-x64\Conduit.exe --demo $env:TEMP\conduit-demo
```

### Releases

Every push and pull request is built and tested by GitHub Actions. To publish a release, bump `<Version>` in `Directory.Build.props`, add a section for it to [CHANGELOG.md](CHANGELOG.md), then push a matching tag:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

The release workflow builds and tests both architectures, signs the packages with the certificate in the `SIGNING_PFX` / `SIGNING_PASSWORD` secrets, and attaches `ConduitSetup.exe`, the `.msix` files and `Conduit.cer` to a GitHub release, with that version's changelog section as notes.

### Project layout

| Project | Contents |
|---|---|
| `src/Conduit.Core` | The OpenVPN side: Interactive Service pipe, management protocol, profiles, history, settings, saved credentials. No UI. |
| `src/Conduit.App` | WinUI 3 app: connections, profile page, statistics, settings, notification-area icon |
| `src/Conduit.Setup` | `ConduitSetup.exe`: downloads, checks and installs the latest release. Built by `msix.ps1 -Setup`. |
| `tests/Conduit.Core.Tests` | Unit tests for the protocol and the logic |

## Support This Project

If you find Conduit useful, please consider supporting its development:

[![Donate via PayPal](https://img.shields.io/badge/Donate-PayPal-blue.svg?style=for-the-badge&logo=paypal)](https://www.paypal.me/cyberjunkynl/)
[![Sponsor on GitHub](https://img.shields.io/badge/Sponsor-GitHub-red.svg?style=for-the-badge&logo=github)](https://github.com/sponsors/cyberjunky)

- Star this repository
- [Report issues](https://github.com/cyberjunky/conduit/issues)
- Share it with other OpenVPN users

Conduit itself asks too, but rarely: a small card in the corner of the window, first 14 days after you start using it. *Maybe later* waits 30, 60 and then 90 days; *Don't show again* or a donation ends it.

## Community

Questions, ideas or just want to chat? Join The Junkyard on Discord:

<a href="https://discord.gg/hUBQxRhJCU">
  <img src="https://raw.githubusercontent.com/cyberjunky/cyberjunky/main/assets/junkyard-discord.svg"
       alt="Join The Junkyard on Discord" width="600">
</a>

## License

This project is licensed under the MIT License — see the [LICENSE](LICENSE) file for details.

Conduit is independent and not affiliated with or endorsed by OpenVPN Inc. OpenVPN is a registered trademark of OpenVPN Inc.

---

[releases-shield]: https://img.shields.io/github/release/cyberjunky/conduit.svg?style=for-the-badge
[releases]: https://github.com/cyberjunky/conduit/releases
[commits-shield]: https://img.shields.io/github/commit-activity/y/cyberjunky/conduit.svg?style=for-the-badge
[commits]: https://github.com/cyberjunky/conduit/commits/main
[license-shield]: https://img.shields.io/github/license/cyberjunky/conduit.svg?style=for-the-badge
[maintenance-shield]: https://img.shields.io/badge/maintainer-cyberjunky-blue.svg?style=for-the-badge
