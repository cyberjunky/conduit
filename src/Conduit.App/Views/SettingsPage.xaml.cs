using Conduit.App.Services;
using Conduit.Core.OpenVpn;
using Conduit.Core.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace Conduit.App.Views;

public sealed partial class SettingsPage : Page
{
    private bool _loading;

    public SettingsPage() => InitializeComponent();

    private static ConnectionManager Connections => App.Current.Connections;

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        _loading = true;
        try { StartupSwitch.IsOn = await StartupRegistration.IsEnabledAsync(); }
        catch (Exception) { StartupSwitch.IsEnabled = false; }
        TraySwitch.IsOn = Connections.Settings.CloseToTray;
        NotifySwitch.IsOn = Connections.Settings.Notifications;
        UpdatesSwitch.IsOn = Connections.Settings.CheckForUpdates;
        ShowLastCheck();
        VersionText.Text = $"Version {Updater.Current}";
        _loading = false;

        await ShowEngineAsync();
    }

    private async Task ShowEngineAsync()
    {
        var install = OpenVpnInstall.Detect();
        ShowEngineUpdate(install.IsInstalled);
        SetState(EngineGlyph, install.IsInstalled);
        EngineTitle.Text = install.IsInstalled ? $"OpenVPN {install.Version}" : "OpenVPN is not installed";
        EngineText.Text = install.IsInstalled ? install.ExePath : "Use Install OpenVPN on the Connections page, or install OpenVPN 2.6 or later from openvpn.net.";

        var service = await Task.Run(OpenVpnInstall.QueryInteractiveService);
        SetState(ServiceGlyph, service == ServiceStatus.Running);
        ServiceTitle.Text = "Interactive Service: " + service switch
        {
            ServiceStatus.Running => "running",
            ServiceStatus.Starting => "starting",
            ServiceStatus.NotInstalled => "not installed",
            _ => "stopped",
        };
    }

    /// <summary>One button: it looks for a new version, and installs it once there is one.</summary>
    private void ShowEngineUpdate(bool installed)
    {
#if DEBUG
        installed |= Demo.Folder is not null;
#endif
        var updates = App.Current.Updates.OpenVpn;
        var update = updates.Available;
        EngineUpdate.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        EngineUpdateBusy.IsActive = OpenVpnSetup.IsRunning;
        EngineUpdateButton.IsEnabled = !OpenVpnSetup.IsRunning;
        EngineUpdateButton.Content = update is null ? "Check for updates" : "Update OpenVPN";
        EngineUpdateText.Text = OpenVpnSetup.IsRunning ? "Updating OpenVPN…"
            : update is { } u ? $"OpenVPN {u.To} is available"
            : updates.LastCheck is { } last ? $"Last check: {last:g}" : "Not checked yet";
    }

    private async void OnEngineUpdate(object sender, RoutedEventArgs e)
    {
        var updates = App.Current.Updates.OpenVpn;
        if (updates.Available is not null)
        {
            void Show() => ShowEngineUpdate(true);
            OpenVpnSetup.StateChanged += Show;
            try { await updates.UpdateAsync(); }
            finally { OpenVpnSetup.StateChanged -= Show; }
            await ShowEngineAsync();
            return;
        }

        EngineUpdateButton.IsEnabled = false;
        EngineUpdateBusy.IsActive = true;
        string? error = await updates.CheckAsync();
        ShowEngineUpdate(true);
        if (error is not null) await Ui.MessageAsync("The latest OpenVPN version could not be looked up", error);
        else if (OpenVpnUpdates.Installed is null)
            await Ui.MessageAsync("Conduit cannot compare the versions", "Your OpenVPN is not in the Windows list of installed apps. See openvpn.net for the latest version.");
        else if (updates.Available is null) EngineUpdateText.Text = "You have the latest version";
    }

    private static void SetState(FontIcon icon, bool ok)
    {
        icon.Glyph = ok ? "" : "";
        icon.Foreground = (Brush)Application.Current.Resources[ok ? "SystemFillColorSuccessBrush" : "SystemFillColorCautionBrush"];
    }

    private async void OnStartupToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        string? problem;
        try { problem = await StartupRegistration.SetAsync(StartupSwitch.IsOn); }
        catch (Exception ex) { problem = ex.Message; }
        if (problem is null) return;
        App.Current.MainWindow?.ShowError("Start at sign-in could not be changed", problem);
        _loading = true;
        StartupSwitch.IsOn = !StartupSwitch.IsOn;
        _loading = false;
    }

    private void OnSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Connections.Settings.CloseToTray = TraySwitch.IsOn;
        Connections.Settings.Notifications = NotifySwitch.IsOn;
        bool checkNow = UpdatesSwitch.IsOn && !Connections.Settings.CheckForUpdates;
        Connections.Settings.CheckForUpdates = UpdatesSwitch.IsOn;
        Connections.SaveSettings();
        if (checkNow) _ = App.Current.Updates.CheckIfDueAsync();
    }

    private void ShowLastCheck() => UpdatesText.Text = App.Current.Updates.LastCheck is { } last ? $"Last check: {last:g}" : "Not checked yet";

    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        UpdatesBusy.IsActive = true;
        try { await App.Current.Updates.CheckAndShowAsync(); }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
            UpdatesBusy.IsActive = false;
            ShowLastCheck();
        }
    }

    private async void OnClearPasswords(object sender, RoutedEventArgs e)
    {
        if (!await Ui.ConfirmAsync("Remove all saved passwords?", "You are asked for them again the next time you connect.", "Remove all", destructive: true)) return;
        int n = CredentialStore.DeleteAll();
        App.Current.MainWindow?.ShowInfo(InfoBarSeverity.Success, "", n == 0 ? "There were no saved passwords." : $"Removed {n} saved password{(n == 1 ? "" : "s")}.");
    }

    private void OnOpenConfigFolder(object sender, RoutedEventArgs e) => Shell.OpenFolder(OpenVpnInstall.UserConfigDir);
    private void OnOpenLogFolder(object sender, RoutedEventArgs e) => Shell.OpenFolder(OpenVpnInstall.UserLogDir);
    private async void OnShowReleaseNotes(object sender, RoutedEventArgs e) => await Updater.ShowReleaseNotesAsync();
    private void OnShowLicense(object sender, RoutedEventArgs e) => Shell.Open(Path.Combine(AppContext.BaseDirectory, "LICENSE.txt"));
    private void OnDonatePayPal(object sender, RoutedEventArgs e) => Shell.Open(Links.PayPal);
    private void OnSponsorGitHub(object sender, RoutedEventArgs e) => Shell.Open(Links.GitHubSponsors);
}
