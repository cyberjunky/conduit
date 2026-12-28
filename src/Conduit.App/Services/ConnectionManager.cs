using System.Collections.ObjectModel;
using Conduit.App.ViewModels;
using Conduit.App.Views;
using Conduit.Core.OpenVpn;
using Conduit.Core.Storage;
using Microsoft.UI.Dispatching;

namespace Conduit.App.Services;

/// <summary>
/// The profiles, their connections, settings and history. Lives on the UI thread. Rescans the config folders when
/// files change there, and answers the connections' questions with dialogs.
/// </summary>
public sealed class ConnectionManager : IConnectionUi
{
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _rescan;
    private readonly DispatcherQueueTimer _tick;
    private readonly List<FileSystemWatcher> _watchers = [];
    private bool _watchingGlobal;

    public OpenVpnInstall Install { get; private set; }
    public Settings Settings { get; } = Settings.Load();
    public TrafficHistory History { get; } = TrafficHistory.Load();
    public ObservableCollection<ProfileViewModel> Profiles { get; } = [];

    /// <summary>Any connection changed state (for the tray and the window).</summary>
    public event Action? Changed;
    /// <summary>A session was added to the history.</summary>
    public event Action? HistoryChanged;

    public ConnectionManager(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        Install = OpenVpnInstall.Detect();

        _rescan = dispatcher.CreateTimer();
        _rescan.Interval = TimeSpan.FromMilliseconds(400);
        _rescan.IsRepeating = false;
        _rescan.Tick += (_, _) => Rescan();

        // Durations on the cards count up once a second while something is connected.
        _tick = dispatcher.CreateTimer();
        _tick.Interval = TimeSpan.FromSeconds(1);
        _tick.Tick += (_, _) =>
        {
            foreach (var p in Profiles.Where(p => p.Status == ConnectionStatus.Connected)) p.Refresh();
        };
        _tick.Start();

        Rescan();
        Watch(OpenVpnInstall.UserConfigDir);
        _watchingGlobal = Watch(Install.GlobalConfigDir);
    }

    public ProfileViewModel? Find(string id) => Profiles.FirstOrDefault(p => p.Id == id);
    public int ActiveCount => Profiles.Count(p => p.IsActive);
    public int ConnectedCount => Profiles.Count(p => p.Status == ConnectionStatus.Connected);

    public void Rescan()
    {
        Install = OpenVpnInstall.Detect();
        var found = ProfileStore.Scan(Install);

        // Keep the view models (and running connections) of profiles that are still there.
        foreach (var gone in Profiles.Where(p => !p.IsActive && found.All(f => f.Id != p.Id)).ToList()) Profiles.Remove(gone);
        for (int i = 0; i < found.Count; i++)
        {
            var existing = Find(found[i].Id);
            if (existing is null)
            {
                existing = Create(found[i]);
                Profiles.Insert(Math.Min(i, Profiles.Count), existing);
            }
            else
            {
                existing.Connection.Update(found[i], Install);
                int at = Profiles.IndexOf(existing);
                if (at != i && i < Profiles.Count) Profiles.Move(at, i);
                existing.Refresh();
            }
        }
        Changed?.Invoke();
    }

    private ProfileViewModel Create(Profile profile)
    {
        var connection = new VpnConnection(profile, Install, this, History);
        var vm = new ProfileViewModel(connection);
        var last = ConnectionStatus.Disconnected;
        connection.Changed += c =>
        {
            if (c.Status == ConnectionStatus.Connected && last != ConnectionStatus.Connected && Settings.Notifications)
                Notifications.Show($"Connected to {c.Profile.Name}", string.IsNullOrEmpty(c.LocalIp) ? "The VPN connection is up." : $"Your VPN address is {c.LocalIp}.");
            last = c.Status;
            Changed?.Invoke();
        };
        connection.Ended += (c, error) =>
        {
            HistoryChanged?.Invoke();
            if (!Settings.Notifications) return;
            if (error is not null) Notifications.Show($"{c.Profile.Name}: connection failed", error);
            else Notifications.Show($"Disconnected from {c.Profile.Name}", "The VPN connection was closed.");
        };
        return vm;
    }

    private bool Watch(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return false;
            var w = new FileSystemWatcher(dir) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
            FileSystemEventHandler h = (_, _) => _dispatcher.TryEnqueue(() => { _rescan.Stop(); _rescan.Start(); });
            w.Created += h;
            w.Deleted += h;
            w.Renamed += (s, e) => h(s, e);
            w.EnableRaisingEvents = true;
            _watchers.Add(w);
            return true;
        }
        catch (Exception) { return false; }
    }

    public async Task ToggleAsync(ProfileViewModel p)
    {
        if (p.Status == ConnectionStatus.Disconnected)
        {
            if (!await CheckReadyAsync()) return;
            await p.Connection.ConnectAsync();
        }
        else await p.Connection.DisconnectAsync();
    }

    public const string InstallExplanation =
        "Conduit uses OpenVPN for the connection itself. It can install it for you: the official OpenVPN from openvpn.net, " +
        "without the classic OpenVPN GUI. Windows asks once for administrator rights.";

    /// <summary>Installs OpenVPN, then picks it up. Shows what went wrong; true when OpenVPN is there afterwards.</summary>
    public async Task<bool> InstallOpenVpnAsync()
    {
        string? error = await OpenVpnSetup.InstallAsync();
        Rescan();
        if (!_watchingGlobal) _watchingGlobal = Watch(Install.GlobalConfigDir);
        if (error is null) return true;
        await Ui.MessageAsync("OpenVPN was not installed", error);
        return false;
    }

    /// <summary>Closes all connections and updates OpenVPN. Returns what went wrong, or null.</summary>
    public async Task<string?> UpdateOpenVpnAsync(Version version)
    {
        string? error = await OpenVpnSetup.UpdateAsync(version, DisconnectAllAsync);
        Rescan();
        return error;
    }

    /// <summary>OpenVPN and its Interactive Service must be there; say what is missing instead of failing later.</summary>
    private async Task<bool> CheckReadyAsync()
    {
        if (OpenVpnSetup.IsUpdating)
        {
            await Ui.MessageAsync("OpenVPN is being updated", "Connect again when the update has finished.");
            return false;
        }
        Install = OpenVpnInstall.Detect();
        if (!Install.IsInstalled)
        {
            if (OpenVpnSetup.IsRunning
                || !await Ui.ConfirmAsync("OpenVPN is not installed", InstallExplanation, "Install OpenVPN")
                || !await InstallOpenVpnAsync()) return false;
        }
        var service = await Task.Run(OpenVpnInstall.QueryInteractiveService);
        if (service is ServiceStatus.Running or ServiceStatus.Starting) return true;
        await Ui.MessageAsync("The OpenVPN Interactive Service is not running",
            service == ServiceStatus.NotInstalled
                ? "This service sets up routes and DNS for OpenVPN, so that Conduit does not need administrator rights. Reinstall OpenVPN with the Interactive Service component."
                : "This service sets up routes and DNS for OpenVPN, so that Conduit does not need administrator rights. Start “OpenVPN Interactive Service” in Services (services.msc) and set it to start automatically.");
        return false;
    }

    public async Task ConnectAutoStartProfilesAsync()
    {
        var auto = Profiles.Where(p => Settings.AutoConnect.Contains(p.Id) && !p.IsActive).ToList();
        if (auto.Count == 0 || !await CheckReadyAsync()) return;
        foreach (var p in auto) _ = p.Connection.ConnectAsync();
    }

    public void SetAutoConnect(ProfileViewModel p, bool on)
    {
        Settings.AutoConnect.Remove(p.Id);
        if (on) Settings.AutoConnect.Add(p.Id);
        SaveSettings();
        p.Refresh();
    }

    public void SaveSettings()
    {
        try { Settings.Save(); }
        catch (Exception ex) { CrashLog.Write("Settings", ex); }
    }

    public async Task DisconnectAllAsync()
    {
        var active = Profiles.Where(p => p.IsActive).ToList();
        await Task.WhenAll(active.Select(p => p.Connection.DisconnectAsync()));
        for (int i = 0; i < 50 && Profiles.Any(p => p.IsActive); i++) await Task.Delay(100);
    }

    public void ForgetCredentials(ProfileViewModel p)
    {
        foreach (string kind in (string[])["auth", "key", "proxy"])
            CredentialStore.Delete(CredentialStore.Target(p.Id, p.Name, kind));
    }

    public bool HasSavedCredentials(ProfileViewModel p) =>
        ((string[])["auth", "key", "proxy"]).Any(k => CredentialStore.Read(CredentialStore.Target(p.Id, p.Name, k)) is not null);

    // IConnectionUi ----------------------------------------------------------------------------

    public Task<CredentialAnswer?> AskAsync(CredentialRequest request, CancellationToken ct) => CredentialDialog.AskAsync(request, ct);

    public Task<bool> ConfirmAsync(Profile profile, string title, string text, CancellationToken ct) =>
        Ui.ConfirmAsync($"{profile.Name}: {title}", text, "OK", ct: ct);

    public void OpenUrl(Uri url) => Shell.Open(url.AbsoluteUri);
}
