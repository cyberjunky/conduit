using System.ServiceProcess;
using Microsoft.Win32;

namespace Conduit.Core.OpenVpn;

public enum ServiceStatus { NotInstalled, Stopped, Starting, Running, Stopping }

/// <summary>
/// Where the installed OpenVPN keeps its files, read from HKLM\SOFTWARE\OpenVPN (written by the OpenVPN installer).
/// Conduit uses the installed openvpn.exe and Interactive Service; it never installs or changes anything there.
/// </summary>
public sealed record OpenVpnInstall(string ExePath, string GlobalConfigDir, string ConfigExtension, string? Version)
{
    public const string InteractiveServiceName = "OpenVPNServiceInteractive";

    /// <summary>Per-user profiles and logs, in the same place the classic OpenVPN GUI uses, so existing profiles just appear.</summary>
    /// <remarks>Settable only for the demo mode of Debug builds, which uses a folder of its own.</remarks>
    public static string UserConfigDir { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OpenVPN", "config");
    public static string UserLogDir { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OpenVPN", "log");

    public bool IsInstalled => File.Exists(ExePath);

    public static OpenVpnInstall Detect()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\OpenVPN");
        string root = key?.GetValue(null) as string ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenVPN");
        string exe = key?.GetValue("exe_path") as string ?? Path.Combine(root, "bin", "openvpn.exe");
        string config = key?.GetValue("config_dir") as string ?? Path.Combine(root, "config");
        string ext = (key?.GetValue("config_ext") as string ?? "ovpn").TrimStart('.');
        string? version = null;
        try
        {
            if (File.Exists(exe)) version = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion;
        }
        catch (Exception) { }
        return new OpenVpnInstall(exe, config, ext, version);
    }

    /// <summary>Reading a service's status needs no special rights.</summary>
    public static ServiceStatus QueryInteractiveService()
    {
        try
        {
            using var sc = new ServiceController(InteractiveServiceName);
            return sc.Status switch
            {
                ServiceControllerStatus.Running => ServiceStatus.Running,
                ServiceControllerStatus.StartPending or ServiceControllerStatus.ContinuePending => ServiceStatus.Starting,
                ServiceControllerStatus.StopPending or ServiceControllerStatus.PausePending => ServiceStatus.Stopping,
                _ => ServiceStatus.Stopped,
            };
        }
        catch (InvalidOperationException) { return ServiceStatus.NotInstalled; }
    }
}
