using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Conduit.Core.OpenVpn;

namespace Conduit.App.Services;

/// <summary>
/// Installs OpenVPN with winget: the official MSI from openvpn.net, checked against the hash in the winget
/// repository. Windows Installer asks for administrator rights itself (one UAC prompt); Conduit never runs elevated.
/// Only what Conduit uses is installed: openvpn.exe, the Interactive Service and the drivers.
/// </summary>
public static class OpenVpnSetup
{
    public const string PackageId = "OpenVPNTechnologies.OpenVPN";
    public const string DownloadPage = "https://openvpn.net/community-downloads/";

    // MSI features to install: openvpn.exe with the Interactive Service, and the DCO and TAP drivers. Listing them is
    // what leaves the rest out (the classic GUI, the auto-start service, docs, samples): with ADDLOCAL, Windows
    // Installer installs only the named features. (REMOVE=<list> on a first install does not work: it skips the
    // defaults too, every feature stays absent, and the "successful" install installs nothing.)
    private const string Features = "OpenVPN,Drivers,Drivers.OvpnDco,Drivers.TAPWindows6";

    private const int MsiUserCancelled = 1602;

    public static bool IsRunning { get; private set; }

    /// <summary>Raised on the calling thread when an install starts or ends, so every page can update.</summary>
    public static event Action? StateChanged;

    /// <summary>Installs OpenVPN. Returns null when it is installed afterwards, otherwise what went wrong.</summary>
    public static async Task<string?> InstallAsync()
    {
        if (IsRunning) return "OpenVPN is already being installed.";
        IsRunning = true;
        StateChanged?.Invoke();
        try
        {
            var psi = new ProcessStartInfo("winget.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (var a in new[]
            {
                "install", "--id", PackageId, "--exact", "--source", "winget",
                "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity",
                "--custom", "ADDLOCAL=" + Features,
            }) psi.ArgumentList.Add(a);

            Process process;
            try { process = Process.Start(psi)!; }
            catch (Win32Exception)
            {
                return "Windows Package Manager (winget) is not available on this PC. Install OpenVPN from openvpn.net instead.";
            }

            string output;
            int exitCode;
            using (process)
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                output = await stdout + "\n" + await stderr;
                exitCode = process.ExitCode;
            }

            if (OpenVpnInstall.Detect().IsInstalled) return null;
            if (output.Contains(MsiUserCancelled.ToString())) return "The installation was cancelled.";
            if (exitCode == 0)
                return "The OpenVPN installer finished, but OpenVPN is still not there. Install OpenVPN from openvpn.net instead.";
            return "OpenVPN could not be installed." + (LastMessage(output) is { } m ? " " + m : "");
        }
        finally
        {
            IsRunning = false;
            StateChanged?.Invoke();
        }
    }

    /// <summary>winget's last line of text, without its progress bars and spinners.</summary>
    private static string? LastMessage(string output) =>
        output.Split('\r', '\n')
            .Select(l => l.Trim())
            .LastOrDefault(l => l.Count(char.IsLetter) >= 8);
}
