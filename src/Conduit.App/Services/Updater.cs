using System.ComponentModel;
using System.Reflection;
using Conduit.Core.Storage;
using Conduit.Core.Updates;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Conduit.App.Services;

/// <summary>
/// Finds new releases (with the button in Settings, or daily when switched on there), starts Setup when the user
/// chooses Update, and shows what changed the first time a new version opens. Never installs anything by itself.
/// </summary>
public sealed class Updater
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromDays(1);

    private readonly App _app;
    private readonly string _folder;
    private readonly UpdateState _state;
    private readonly DispatcherQueueTimer _timer;
    private bool _showing;

    public Updater(App app)
    {
        _app = app;
        _folder = AppStorage.Directory;
        _state = UpdateState.Load(_folder);
        OpenVpn = new OpenVpnUpdates(app, _state, _folder);
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(10);   // not while the app is still starting
        _timer.Tick += async (timer, _) =>
        {
            timer.Interval = TimeSpan.FromHours(1);   // also tries again when offline
            await CheckIfDueAsync();
        };
        _timer.Start();
    }

    /// <summary>The same for OpenVPN.</summary>
    public OpenVpnUpdates OpenVpn { get; }

    /// <summary>The version of this app, in three parts as in the releases.</summary>
    public static Version Current { get; } = Version.Parse(
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+', '-')[0]);

    /// <summary>A check found a release, or the message about it was closed.</summary>
    public event Action? Changed;

    public DateTime? LastCheck => _state.LastCheck;

    /// <summary>The newer release that the last check found, if any.</summary>
    public Version? Available => UpdateState.ToVersion(_state.Latest) is { } v && v > Current ? v : null;

    public bool ShowMessage => Available is not null && _state.Dismissed != _state.Latest;

    public void Dismiss()
    {
        _state.Dismissed = _state.Latest;
        _state.Save(_folder);
        Changed?.Invoke();
    }

    /// <summary>The daily checks, only when the user switched them on. Problems are not reported: the next hour tries again.</summary>
    public async Task CheckIfDueAsync()
    {
        if (!_app.Connections.Settings.CheckForUpdates) return;
        await CheckConduitIfDueAsync();
        await OpenVpn.CheckIfDueAsync(CheckEvery);
    }

    private async Task CheckConduitIfDueAsync()
    {
        if (LastCheck is { } last && DateTime.Now - last < CheckEvery && last <= DateTime.Now) return;
        try { await CheckAsync(); }
        catch (Exception) { return; }

        if (Available is not { } version || _state.Notified == _state.Latest) return;
        _state.Notified = _state.Latest;
        _state.Save(_folder);
        Notifications.Show($"Conduit {version} is available", "Open Conduit to see what is new and to update.");
    }

    private async Task<UpdateRelease?> CheckAsync()
    {
        var release = await UpdateClient.FindLatestAsync();
        _state.Latest = release?.Version.ToString();
        _state.LastCheck = DateTime.Now;
        _state.Save(_folder);
        Changed?.Invoke();
        return release;
    }

    /// <summary>Checks now, shows the result and installs the update if the user wants it.</summary>
    public async Task CheckAndShowAsync()
    {
        if (_showing) return;
        _showing = true;
        try
        {
            UpdateRelease? release;
            try { release = await CheckAsync(); }
            catch (Exception ex)
            {
                await Ui.MessageAsync("The latest version could not be looked up", $"Check the internet connection.\n\n{ex.GetBaseException().Message}");
                return;
            }
            if (release is null || release.Version <= Current)
            {
                await Ui.MessageAsync("Conduit is up to date", $"You have the latest version, {Current}.");
                return;
            }

            var changes = await UpdateClient.ChangesAsync(release, Current);
            var answer = await Ui.ShowDialogAsync(new ContentDialog
            {
                Title = $"Conduit {release.Version} is available",
                PrimaryButtonText = "Update",
                CloseButtonText = "Later",
                DefaultButton = ContentDialogButton.Primary,
                Content = changes.Count > 0 ? ReleaseNotes.Create(changes)
                    : new TextBlock { Text = $"You have version {Current}.", TextWrapping = TextWrapping.Wrap },
            });
            if (answer == ContentDialogResult.Primary) await StartSetupAsync(release);
        }
        finally { _showing = false; }
    }

    /// <summary>
    /// Windows gives the installed package a private copy of AppData, where only Conduit itself can find files by
    /// their normal path. Setup is started by Windows, so it goes to the package's own temporary folder, a real path.
    /// </summary>
    private static string SetupFolder => Path.Combine(
        Packaging.IsPackaged ? Windows.Storage.ApplicationData.Current.TemporaryFolder.Path : AppStorage.Directory, "update");

    private async Task StartSetupAsync(UpdateRelease release)
    {
        _app.MainWindow?.ShowInfo(InfoBarSeverity.Informational, "", "Starting Setup. Windows asks for permission, then Setup offers the update. Your connections stay up until it installs.");
        try { await Task.Run(() => UpdateClient.StartSetupAsync(release, SetupFolder)); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { }   // the user said No to Windows
        catch (Exception ex) { _app.MainWindow?.ShowError("The update could not be started", ex.GetBaseException().Message); }
    }

    /// <summary>The first time the window opens after an update: what changed since the version that ran before.</summary>
    public async Task ShowWhatsNewOnceAsync()
    {
        var before = UpdateState.ToVersion(_state.LastVersion);
        if (before == Current) return;
        _state.LastVersion = Current.ToString();
        if (!_state.Save(_folder) || before is null) return;   // it would show at every start; or this is the first one
        var changes = Changelog.Between(Bundled(), before, Current);
        if (changes.Count > 0) await ShowNotesAsync($"Conduit was updated to {Current}", changes);
    }

    public static Task ShowReleaseNotesAsync() => ShowNotesAsync("Release notes", Bundled());

    private static Task ShowNotesAsync(string title, List<ChangelogEntry> changes) =>
        Ui.ShowDialogAsync(new ContentDialog
        {
            Title = title, CloseButtonText = "Close", DefaultButton = ContentDialogButton.Close, Content = ReleaseNotes.Create(changes),
        });

    /// <summary>The changelog that comes with this version.</summary>
    private static List<ChangelogEntry> Bundled()
    {
        using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("CHANGELOG.md")!);
        return Changelog.Parse(reader.ReadToEnd());
    }
}
