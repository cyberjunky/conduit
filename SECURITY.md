# Security Policy

## Reporting a Vulnerability

If you discover a security vulnerability in Conduit, please report it privately with a security advisory on the
project's GitHub repository (*Security → Report a vulnerability*).

**Please do NOT open a public issue for security vulnerabilities.** This allows us to address the issue before it
becomes public knowledge.

Please include the Conduit version (*Settings → About*), your Windows and OpenVPN versions, the steps to reproduce,
and logs with secrets, host names and addresses removed.

Vulnerabilities in OpenVPN itself (`openvpn.exe`, the Interactive Service, the drivers) belong to the OpenVPN
project: see https://openvpn.net/security-advisories/.

## Supported Versions

Only the latest release receives security fixes. Please update before reporting.

## Security Considerations

### What Conduit does

- **It runs without administrator rights** (`asInvoker`, never elevated). The OpenVPN Interactive Service starts
  `openvpn.exe` as the signed-in user and makes the privileged changes (routes, DNS, adapter) on its behalf, with
  OpenVPN's own checks on which options and config locations are allowed.
- **It adds nothing to the system**: no service, driver, scheduled task, firewall rule, group membership or
  machine-wide setting. *Start when I sign in* is a value in the user's own `Run` key, only when switched on.
- **The management interface** of each connection listens on `127.0.0.1` only, on a new port each time, and
  requires a random 128-bit password. The password reaches `openvpn.exe` through its stdin (via the Interactive
  Service), so it never appears on a command line, in a file or in a log.
- **Saved credentials** are stored only when the user ticks *Remember*, in Windows Credential Manager as generic
  credentials of the user (encrypted by Windows, kept on this computer, not roamed). A saved password that the
  server refuses is deleted. One-time codes and challenge responses are never stored. *Settings → Remove all*
  deletes every credential Conduit saved.
- **Passwords are never logged** by Conduit; OpenVPN logs the password command as `password [...]`.
- **Importing a profile** copies the `.ovpn` file and the key and certificate files it names, but only plain file
  names next to it: absolute paths and paths with `..` are not followed. Each profile gets its own folder in
  `%USERPROFILE%\OpenVPN\config`.
- **Deleting a profile** moves it to the Recycle Bin. Shared profiles in the OpenVPN install folder cannot be
  deleted from Conduit.
- **Sign-in links** sent by a server (web/SSO authentication) are opened in the default browser only when they are
  `http` or `https` URLs.
- **Updates**: the check asks GitHub for the latest release, only when you click it or switched on the daily check. The
  downloaded Setup is started only when its signature is intact and made with Conduit's release certificate. Setup runs
  as administrator, checks the package the same way, and adds that certificate to *Local Computer → Trusted People*.
- **OpenVPN updates**: the same daily check, or the button in *Settings → OpenVPN*, runs `winget show` to look up the latest
  version. Only when you choose *Update OpenVPN*, winget downloads the official installer, checks it against the hash in the
  winget repository and starts it; Windows Installer asks for administrator rights itself.
- **When Conduit exits, every connection it started is closed.** If `openvpn.exe` does not stop within 10 seconds
  it is ended (the Interactive Service gives the user that right) and the service undoes its network changes.

### What it does not do

- Conduit does not contain or change the VPN itself. Encryption, certificate checks and the tunnel are OpenVPN's:
  keep OpenVPN updated, and use profiles that verify the server (`remote-cert-tls server` or `verify-x509-name`).
- Profiles and their key files are protected by the permissions of your user folder. Anyone who can sign in as you
  can use them, and can read passwords you chose to remember.
- Using a profile outside the OpenVPN config folder requires membership of *OpenVPN Administrators* (or
  *Administrators*): this is OpenVPN's rule, enforced by the Interactive Service, not by Conduit.

### Best Practices

1. **Keep Conduit and OpenVPN updated** - security fixes are released with new versions
2. **Install from official sources** - the releases of this repository, or build it yourself
3. **Prefer certificate or SSO sign-in** over remembered passwords on shared computers
4. **Review the code** - as an open-source project, you can audit it before use

## Disclosure Timeline

When a vulnerability is confirmed:

1. We will assess the severity and impact
2. A fix will be prepared for the latest version
3. A new release will be published
4. A security advisory will be published on GitHub (with credit to the reporter if desired)

Thank you for helping keep this project secure!
