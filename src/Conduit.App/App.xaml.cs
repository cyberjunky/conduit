using Conduit.App.Services;
using Conduit.Core.OpenVpn;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Conduit.App;

public partial class App : Application
{
    private TrayIcon? _tray;
    private bool _exiting, _shownOnce, _creatingWindow;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            CrashLog.Write("UI", e.Exception);
            e.Handled = true;
            MainWindow?.ShowError("Unexpected error", e.Exception.Message);
        };
        SafeSynchronizationContext.Unhandled = ex => MainWindow?.ShowError("Unexpected error", ex.Message);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write("Fatal", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLog.Write("Task", e.Exception);
            e.SetObserved();
        };
    }

    public static new App Current => (App)Application.Current;
    public MainWindow? MainWindow { get; private set; }
    public ConnectionManager Connections { get; private set; } = null!;
    public Updater Updates { get; private set; } = null!;
    public static string IconPath => Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        Connections = new ConnectionManager(dispatcher);
        Notifications.Initialize();
        StartupRegistration.Refresh();
        Updates = new Updater(this);

        _tray = new TrayIcon
        {
            ProfilesProvider = () => Connections.Profiles.Select(p => (p.Id, p.Name, p.IsActive)).ToList(),
        };
        _tray.OpenRequested += ShowMainWindow;
        _tray.ExitRequested += () => _ = ExitAsync();
        _tray.ToggleProfileRequested += async id =>
        {
            if (Connections.Find(id) is { } p) await Connections.ToggleAsync(p);
        };
        Connections.Changed += UpdateTray;
        UpdateTray();

        AppInstance.GetCurrent().Activated += (_, e) => dispatcher.TryEnqueue(() =>
        {
            ShowMainWindow();
            if (e.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launch) _ = ImportFromArgumentsAsync(launch.Arguments);
        });

        if (!Program.StartInTray) ShowMainWindow();
#if DEBUG
        if (Demo.Folder is not null)
        {
            Demo.Start(Connections, dispatcher);
            return;
        }
#endif
        _ = ImportFromArgumentsAsync(string.Join(' ', Environment.GetCommandLineArgs().Skip(1).Select(a => $"\"{a}\"")));
        _ = Connections.ConnectAutoStartProfilesAsync();
    }

    /// <summary>"Conduit.exe profile.ovpn" (or dropping a file on the exe) imports that profile.</summary>
    private async Task ImportFromArgumentsAsync(string arguments)
    {
        foreach (string a in arguments.Split('"', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (a.StartsWith("--", StringComparison.Ordinal) || !File.Exists(a)) continue;
            if (!a.EndsWith("." + Connections.Install.ConfigExtension, StringComparison.OrdinalIgnoreCase)) continue;
            await Views.ConnectionsPage.ImportAsync(a);
        }
    }

    public void ShowMainWindow()
    {
        if (MainWindow is null)
        {
            // Windows can deliver another click on the tray icon while the window is being created, which would create a second one.
            if (_creatingWindow) return;
            _creatingWindow = true;
            MainWindow window;
            try { window = new MainWindow(); }
            finally { _creatingWindow = false; }
            MainWindow = window;
            window.Closed += (_, e) =>
            {
                window.SavePlacement();
                if (!_exiting && Connections.Settings.CloseToTray)
                {
                    // Closing the window keeps the app (and its connections) in the notification area.
                    e.Handled = true;
                    window.AppWindow.Hide();
                    return;
                }
                if (!_exiting)
                {
                    e.Handled = true;
                    _ = ExitAsync();
                }
            };
        }
        bool first = !_shownOnce;
        bool wasHidden = !MainWindow.AppWindow.IsVisible;
        MainWindow.AppWindow.Show();
        MainWindow.Activate();
        if (first)
        {
            _shownOnce = true;
            MainWindow.ApplyStartupState();
        }
        MainWindow.BringToFront();
        if (wasHidden) MainWindow.ScheduleDonatePrompt();   // each time the window opens
        _ = Updates.ShowWhatsNewOnceAsync();
    }

    /// <summary>Closes every connection first: a VPN must not keep running without the app that shows it.</summary>
    public async Task ExitAsync()
    {
        if (_exiting) return;
        _exiting = true;
        if (MainWindow?.AppWindow.IsVisible == true) MainWindow.SavePlacement();
        _tray?.Update(IconState.Connecting, "Conduit – disconnecting…");
        await Connections.DisconnectAllAsync();
        _tray?.Dispose();
        _tray = null;
        Notifications.Shutdown();
        MainWindow?.Close();
        Exit();
    }

    private void UpdateTray()
    {
        if (_tray is null) return;
        var connected = Connections.Profiles.Where(p => p.Status == ConnectionStatus.Connected).ToList();
        var busy = Connections.Profiles.Where(p => p.IsActive && p.Status != ConnectionStatus.Connected).ToList();
        var state = busy.Count > 0 ? IconState.Connecting : connected.Count > 0 ? IconState.Connected : IconState.Disconnected;
        string text = connected.Count switch
        {
            0 when busy.Count > 0 => $"Conduit – connecting {busy[0].Name}…",
            0 => "Conduit – not connected",
            1 => $"Conduit – connected to {connected[0].Name}",
            _ => $"Conduit – {connected.Count} connections",
        };
        _tray.Update(state, text);
    }
}
