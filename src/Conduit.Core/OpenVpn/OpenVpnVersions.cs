using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Conduit.Core.OpenVpn;

/// <summary>
/// The version of the OpenVPN installer: 2.7.1001 is OpenVPN 2.7.10, build 1. The Windows list of installed apps and
/// winget both use it, so the two can be compared; openvpn.exe itself does not tell the build.
/// </summary>
public static partial class OpenVpnVersions
{
    /// <summary>The installed version, or null when OpenVPN was not installed by its own installer.</summary>
    public static Version? Installed()
    {
        Version? newest = null;
        using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var apps = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
        foreach (string name in apps?.GetSubKeyNames() ?? [])
        {
            using var app = apps!.OpenSubKey(name);
            if (!IsOpenVpn(app?.GetValue("DisplayName") as string, app?.GetValue("Publisher") as string)) continue;
            if (Version.TryParse(app!.GetValue("DisplayVersion") as string, out var v) && (newest is null || v > newest)) newest = v;
        }
        return newest;
    }

    /// <summary>"OpenVPN" or "OpenVPN 2.6.14-I001 amd64", but not OpenVPN Connect, which is another program.</summary>
    internal static bool IsOpenVpn(string? name, string? publisher) =>
        name is not null && AppName().IsMatch(name) && publisher?.StartsWith("OpenVPN", StringComparison.Ordinal) == true;

    /// <summary>The version in the output of "winget show". The labels are translated, so it is the first line with only a version as its value.</summary>
    public static Version? FromWinget(string output) =>
        VersionLine().Match(output) is { Success: true } m && Version.TryParse(m.Groups[1].Value, out var v) ? v : null;

    /// <summary>As OpenVPN itself writes it: 2.7.10. With <paramref name="build"/>: 2.7.10 (build 1).</summary>
    public static string Text(Version v, bool build = false) =>
        v.Build < 0 ? v.ToString() : $"{v.Major}.{v.Minor}.{v.Build / 100}" + (build ? $" (build {v.Build % 100})" : "");

    /// <summary>Both versions as text; with the build when that is the only difference.</summary>
    public static (string From, string To) Texts(Version from, Version to)
    {
        bool build = Text(from) == Text(to);
        return (Text(from, build), Text(to, build));
    }

    [GeneratedRegex(@"^OpenVPN(?: \d.*)?$")]
    private static partial Regex AppName();

    [GeneratedRegex(@"^[^\s:：][^:：\r\n]*[:：]\s*(\d+\.\d+\.\d+)\s*$", RegexOptions.Multiline)]
    private static partial Regex VersionLine();
}
