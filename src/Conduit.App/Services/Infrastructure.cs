using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Conduit.Core.Storage;
using Microsoft.UI.Dispatching;
using Microsoft.Win32;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Conduit.App.Services;

/// <summary>Appends unexpected errors to %LocalAppData%\Conduit\app-errors.log.</summary>
public static class CrashLog
{
    public static string FilePath => Path.Combine(AppStorage.Directory, "app-errors.log");

    public static void Write(string kind, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(AppStorage.Directory);
            var info = new FileInfo(FilePath);
            if (info.Exists && info.Length > 1024 * 1024) info.Delete();
            File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {kind}: {ex}\r\n\r\n");
        }
        catch (Exception) { }
    }
}

/// <summary>
/// The UI thread's SynchronizationContext, with every callback inside a catch: an exception escaping an
/// <c>async void</c> handler is logged and shown instead of ending the process.
/// </summary>
public sealed class SafeSynchronizationContext(DispatcherQueue queue) : SynchronizationContext
{
    public static Action<Exception>? Unhandled { get; set; }

    public override void Post(SendOrPostCallback d, object? state) => queue.TryEnqueue(() => Invoke(d, state));

    public override void Send(SendOrPostCallback d, object? state)
    {
        if (queue.HasThreadAccess) Invoke(d, state);
        else throw new NotSupportedException("Send to the UI thread is not supported; use Post.");
    }

    public override SynchronizationContext CreateCopy() => new SafeSynchronizationContext(queue);

    private static void Invoke(SendOrPostCallback d, object? state)
    {
        try { d(state); }
        catch (Exception ex)
        {
            CrashLog.Write("Handler", ex);
            try { Unhandled?.Invoke(ex); } catch (Exception) { }
        }
    }
}

public sealed record WindowPlacementData(int X, int Y, int Width, int Height, bool Maximized);

/// <summary>The main window's last normal bounds (physical pixels) and whether it was maximized.</summary>
public static class WindowPlacement
{
    private static string FilePath => Path.Combine(AppStorage.Directory, "window.json");

    public static WindowPlacementData? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var data = JsonSerializer.Deserialize(File.ReadAllText(FilePath), WindowJson.Default.WindowPlacementData);
            return data is { Width: > 100, Height: > 100 } ? data : null;
        }
        catch (Exception) { return null; }
    }

    public static void Save(WindowPlacementData data)
    {
        try
        {
            Directory.CreateDirectory(AppStorage.Directory);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(data, WindowJson.Default.WindowPlacementData));
        }
        catch (Exception) { }
    }
}

[JsonSerializable(typeof(WindowPlacementData))]
internal sealed partial class WindowJson : JsonSerializerContext;

/// <summary>Whether Conduit runs from its MSIX package (installed) or as a plain folder (development, zip).</summary>
public static partial class Packaging
{
    private const int AppModelErrorNoPackage = 15700;

    public static bool IsPackaged { get; } = HasPackage();

    private static bool HasPackage()
    {
        uint length = 0;
        return GetCurrentPackageFullName(ref length, 0) != AppModelErrorNoPackage;
    }

    [System.Runtime.InteropServices.LibraryImport("kernel32.dll")]
    private static partial int GetCurrentPackageFullName(ref uint length, nint name);
}

/// <summary>
/// "Start when I sign in". Installed (MSIX): the package's startup task, which Windows also lists under
/// Settings › Apps › Startup. From a plain folder: a value under the user's own Run key. No service or elevation.
/// </summary>
public static class StartupRegistration
{
    public const string TaskId = "ConduitStartup";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "Conduit";

    private static string Command => $"\"{Environment.ProcessPath}\" --tray";
#if DEBUG
    private static readonly bool DebugBuild = true;
#else
    private static readonly bool DebugBuild = false;
#endif

    public static async Task<bool> IsEnabledAsync()
    {
#if DEBUG
        if (Demo.Folder is not null) return true;   // demo: a picture of the setting, not the real one
#endif
        if (Packaging.IsPackaged)
        {
            var task = await Windows.ApplicationModel.StartupTask.GetAsync(TaskId);
            return task.State is Windows.ApplicationModel.StartupTaskState.Enabled or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;
        }
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(Name) is string;
    }

    /// <summary>Returns why it could not be changed, or null when it was.</summary>
    public static async Task<string?> SetAsync(bool enabled)
    {
#if DEBUG
        if (Demo.Folder is not null) return null;
#endif
        if (Packaging.IsPackaged)
        {
            var task = await Windows.ApplicationModel.StartupTask.GetAsync(TaskId);
            if (!enabled)
            {
                task.Disable();
                return null;
            }
            return await task.RequestEnableAsync() switch
            {
                Windows.ApplicationModel.StartupTaskState.Enabled or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy => null,
                Windows.ApplicationModel.StartupTaskState.DisabledByUser => "It was turned off in Settings › Apps › Startup. Turn it on there.",
                _ => "It is turned off by your organization's policy.",
            };
        }
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(Name, Command);
        else key.DeleteValue(Name, throwOnMissingValue: false);
        return null;
    }

    /// <summary>From a plain folder the exe may have moved: keep the Run entry pointing at this one.</summary>
    /// <summary>Keeps an existing Run entry pointing at this exe (after the app folder moved). Release builds only:
    /// a Debug build or the demo must never take over the sign-in entry.</summary>
    public static void Refresh()
    {
        if (DebugBuild || Packaging.IsPackaged) return;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key?.GetValue(Name) is string) key.SetValue(Name, Command);
        }
        catch (Exception) { }
    }
}

public static class Notifications
{
    private static bool _registered;

    public static void Initialize()
    {
        try
        {
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception) { _registered = false; }
    }

    public static void Show(string title, string message)
    {
        if (!_registered) return;
#if DEBUG
        if (Demo.Folder is not null) return;   // made-up connections: no toasts
#endif
        try { AppNotificationManager.Default.Show(new AppNotificationBuilder().AddText(title).AddText(message).BuildNotification()); }
        catch (Exception) { }
    }

    public static void Shutdown()
    {
        if (_registered) try { AppNotificationManager.Default.Unregister(); } catch (Exception) { }
    }
}

public static class Shell
{
    public static void Open(string pathOrUrl)
    {
        try { Process.Start(new ProcessStartInfo(pathOrUrl) { UseShellExecute = true }); }
        catch (Exception) { }
    }

    public static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception) { }
    }

    public static void ShowInExplorer(string file)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true }); }
        catch (Exception) { }
    }

    /// <summary>Opens a config or log in Notepad: .ovpn has no default program on most systems.</summary>
    public static void Edit(string file)
    {
        try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{file}\"") { UseShellExecute = true }); }
        catch (Exception) { }
    }
}
