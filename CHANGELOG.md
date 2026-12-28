# Changelog

All notable changes to Conduit are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## [1.2.0] - 2026-12-28

### Added

- Conduit finds newer versions of OpenVPN: with *Settings → OpenVPN → Check for updates*, and daily when *Check for updates every day* is on (off by default). *Update OpenVPN* installs it, with the parts of OpenVPN you already have. Nothing is installed without asking.

## [1.1.2] - 2026-12-27

### Fixed

- Conduit could crash when a connection ended while it was still asking for a password or another answer.

## [1.1.1] - 2026-12-23

### Fixed

- The buttons of the window were higher than the title bar.

## [1.1.0] - 2026-12-15

### Added

- ConduitSetup.exe installs or updates Conduit in one go: it downloads the version for your computer, checks its signature and trusts the certificate.
- *Settings → Updates*: *Check for updates* shows what is new and starts Setup. With *Check for updates every day* (off by default) Conduit tells you about a new version. Nothing is installed without asking.
- *Settings → About → Release notes*. After an update, Conduit shows once what changed.

## [1.0.1] - 2026-12-15

### Fixed

- The window sometimes did not close with the X. A click on the notification area icon could create two windows, and the X then closed the hidden one.

## [1.0.0] - 2026-12-10

### Added

- First release: a Windows 11 client for the installed OpenVPN 2.6+, built with WinUI 3 on .NET 11.
- Connections page with a card per profile: status, live download and upload rate, connect and disconnect, and the connection log in a small console while connecting.
- Profile page with connected time, traffic, peak rates, VPN address and server, a two-minute throughput chart and the log.
- Statistics: traffic per day (7, 30 or 90 days), time connected, share per profile and recent sessions.
- Notification-area icon that shows the state, with connect and disconnect for every profile.
- Sign-in prompts for username and password, private-key passphrase, static and dynamic challenges and web (SSO) sign-in. Passwords are saved in Windows Credential Manager only when you choose *Remember*.
- Installs OpenVPN when it is missing (with winget, the official package, without the classic GUI).
- Import profiles by file picker or drag and drop, connect at start, start at sign-in and notifications.
- Signed MSIX package for x64 and ARM64.
