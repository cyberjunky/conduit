using Conduit.Core.OpenVpn;
using Conduit.Core.Updates;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Conduit.App.Services;

/// <summary>
/// Finds newer versions of OpenVPN: with the button in Settings, or daily together with the check for Conduit itself.
/// Installs one only when the user chooses Update OpenVPN.
/// </summary>
public sealed class OpenVpnUpdates(App app, UpdateState state, string folder)
{
    /// <summary>A check found something, an update was installed, or the message about it was closed.</summary>
    public event Action? Changed;

    public DateTime? LastCheck => state.OpenVpnLastCheck;

    public static Version? Installed =>
#if DEBUG
        Demo.Folder is not null ? new Version(2, 6, 1401) :
#endif
        OpenVpnVersions.Installed();

    /// <summary>The newer version that the last check found, if any, with both versions as text.</summary>
    public (Version Version, string From, string To)? Available
    {
        get
        {
            if (UpdateState.ToVersion(state.OpenVpnLatest) is not { } latest || Installed is not { } installed || latest <= installed) return null;
            var (from, to) = OpenVpnVersions.Texts(installed, latest);
            return (latest, from, to);
        }
    }

    public bool ShowMessage => !OpenVpnSetup.IsRunning && state.OpenVpnDismissed != state.OpenVpnLatest && Available is not null;

    public void Dismiss()
    {
        state.OpenVpnDismissed = state.OpenVpnLatest;
        state.Save(folder);
        Changed?.Invoke();
    }

    /// <summary>The daily check. The caller knows whether it is switched on. Problems are not reported: the next hour tries again.</summary>
    public async Task CheckIfDueAsync(TimeSpan every)
    {
        if (LastCheck is { } last && DateTime.Now - last < every && last <= DateTime.Now) return;
        if (OpenVpnSetup.IsRunning || await Task.Run(() => Installed) is null) return;
        if (await CheckAsync() is not null) return;

        if (Available is not { } update || state.OpenVpnNotified == state.OpenVpnLatest) return;
        state.OpenVpnNotified = state.OpenVpnLatest;
        state.Save(folder);
        Notifications.Show($"OpenVPN {update.To} is available", $"You have {update.From}. Open Conduit to update it.");
    }

    /// <summary>Looks up the latest version. Returns what went wrong, or null.</summary>
    public async Task<string?> CheckAsync()
    {
        var (latest, error) = await OpenVpnSetup.FindLatestAsync();
        if (latest is null) return error;
        state.OpenVpnLatest = latest.ToString();
        state.OpenVpnLastCheck = DateTime.Now;
        state.Save(folder);
        Changed?.Invoke();
        return null;
    }

    /// <summary>Asks, closes the connections and installs the update.</summary>
    public async Task UpdateAsync()
    {
        if (OpenVpnSetup.IsRunning || Available is not { } update) return;
        var text = new StackPanel { Spacing = 12 };
        text.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = $"You have {update.From}. Conduit gets the official installer from openvpn.net, and Windows asks once for administrator rights. " +
                   "The parts of OpenVPN that are installed now stay the same.",
        });
        text.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = "All VPN connections on this PC are closed during the update. Connect again afterwards.",
        });
        text.Children.Add(new HyperlinkButton { Content = "What is new in OpenVPN", NavigateUri = new Uri("https://github.com/OpenVPN/openvpn/releases"), Padding = new Thickness(0) });
        var answer = await Ui.ShowDialogAsync(new ContentDialog
        {
            Title = $"Update OpenVPN to {update.To}?", PrimaryButtonText = "Update OpenVPN", CloseButtonText = "Later",
            DefaultButton = ContentDialogButton.Primary, Content = text,
        });
        if (answer != ContentDialogResult.Primary) return;
#if DEBUG
        if (Demo.Folder is not null) return;   // nothing is installed from the demo
#endif
        string? error = await app.Connections.UpdateOpenVpnAsync(update.Version);
        Changed?.Invoke();
        if (error is null) app.MainWindow?.ShowInfo(InfoBarSeverity.Success, "", $"OpenVPN was updated to {update.To}.");
        else await Ui.MessageAsync("OpenVPN was not updated", error);
    }
}
