using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Conduit.Core.OpenVpn;

namespace Conduit.App.Services;

/// <summary>
/// Installs and updates OpenVPN with winget: the official MSI from openvpn.net, checked against the hash in the winget
/// repository. Windows Installer asks for administrator rights itself (one UAC prompt); Conduit never runs elevated.
/// Only what Conduit uses is installed the first time: openvpn.exe, the Interactive Service and the drivers.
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

    private const string NoWinget = "Windows Package Manager (winget) is not available on this PC.";

    public static bool IsRunning { get; private set; }

    /// <summary>What is running is an update of an OpenVPN that is already there.</summary>
    public static bool IsUpdating { get; private set; }

    /// <summary>Raised on the calling thread when an install starts or ends, so every page can update.</summary>
    public static event Action? StateChanged;

    /// <summary>Installs OpenVPN. Returns null when it is installed afterwards, otherwise what went wrong.</summary>
    public static Task<string?> InstallAsync() => RunSetupAsync(updating: false, async () =>
    {
        if (await InstallPackageAsync("--custom", "ADDLOCAL=" + Features) is not var (exitCode, output))
            return NoWinget + " Install OpenVPN from openvpn.net instead.";
        if (OpenVpnInstall.Detect().IsInstalled) return null;
        if (output.Contains(MsiUserCancelled.ToString())) return "The installation was cancelled.";
        if (exitCode == 0)
            return "The OpenVPN installer finished, but OpenVPN is still not there. Install OpenVPN from openvpn.net instead.";
        return "OpenVPN could not be installed." + (LastMessage(output) is { } m ? " " + m : "");
    });

    /// <summary>
    /// Updates the installed OpenVPN to at least <paramref name="version"/>. Returns null when that is installed
    /// afterwards, otherwise what went wrong. No features are named here: Windows Installer then keeps the ones that
    /// are installed, such as an OpenVPN GUI that the user chose.
    /// </summary>
    public static Task<string?> UpdateAsync(Version version, Func<Task> closeConnections) => RunSetupAsync(updating: true, async () =>
    {
        await closeConnections();
        if (await InstallPackageAsync() is not var (_, output))
            return NoWinget + " Update OpenVPN from openvpn.net instead.";
        if (await Task.Run(OpenVpnVersions.Installed) is { } now && now >= version) return null;
        if (output.Contains(MsiUserCancelled.ToString())) return "The update was cancelled. You still have the version you had.";
        return "The new version is not installed." + (LastMessage(output) is { } m ? " " + m : "");
    });

    /// <summary>The latest version that winget can install, or what went wrong.</summary>
    public static async Task<(Version? Latest, string? Error)> FindLatestAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            if (await RunWingetAsync(["show", .. Package, "--accept-source-agreements", "--disable-interactivity"], timeout.Token) is not var (_, output))
                return (null, NoWinget);
            return OpenVpnVersions.FromWinget(output) is { } v ? (v, null)
                : (null, "Check the internet connection." + (LastMessage(output) is { } m ? "\n\n" + m : ""));
        }
        catch (OperationCanceledException) { return (null, "Windows Package Manager (winget) did not answer."); }
    }

    private static async Task<string?> RunSetupAsync(bool updating, Func<Task<string?>> run)
    {
        if (IsRunning) return "OpenVPN is already being installed.";
        IsRunning = true;
        IsUpdating = updating;
        StateChanged?.Invoke();
        try { return await run(); }
        finally
        {
            IsRunning = IsUpdating = false;
            StateChanged?.Invoke();
        }
    }

    private static readonly string[] Package = ["--id", PackageId, "--exact", "--source", "winget"];

    private static Task<(int ExitCode, string Output)?> InstallPackageAsync(params string[] more) =>
        RunWingetAsync(["install", .. Package, "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity", .. more]);

    /// <summary>Runs winget without a window. Null when this PC does not have it.</summary>
    private static async Task<(int ExitCode, string Output)?> RunWingetAsync(string[] args, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo("winget.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (string a in args) psi.ArgumentList.Add(a);

        Process process;
        try { process = Process.Start(psi)!; }
        catch (Win32Exception) { return null; }
        using (process)
        {
            var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
            try { await process.WaitForExitAsync(ct); }
            catch (OperationCanceledException)
            {
                try { process.Kill(); } catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
                throw;
            }
            return (process.ExitCode, await stdout + "\n" + await stderr);
        }
    }

    /// <summary>winget's last line of text, without its progress bars and spinners.</summary>
    private static string? LastMessage(string output) =>
        output.Split('\r', '\n')
            .Select(l => l.Trim())
            .LastOrDefault(l => l.Count(char.IsLetter) >= 8);
}
