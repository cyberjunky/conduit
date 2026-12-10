using System.ComponentModel;
using Conduit.App.Services;
using Conduit.Core.OpenVpn;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Conduit.App.ViewModels;

/// <summary>A profile and its connection, as shown on the cards. Raises one "everything changed" notification.</summary>
public sealed class ProfileViewModel : INotifyPropertyChanged
{
    public ProfileViewModel(VpnConnection connection)
    {
        Connection = connection;
        connection.Changed += _ => Refresh();
        connection.StatsUpdated += _ => Refresh();
        connection.LogAdded += (_, _) => { if (ConsoleVisibility == Visibility.Visible) Refresh(); };
    }

    private const int ConsoleLines = 8;

    /// <summary>The console on the card: shown while connecting, and after a failure to show why.</summary>
    public Visibility ConsoleVisibility =>
        Connection.Status is ConnectionStatus.Connecting or ConnectionStatus.Reconnecting
        || (Connection.Status == ConnectionStatus.Disconnected && Connection.LastError is not null && Connection.Log.Count > 0)
            ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The last log lines, without the management-interface chatter.</summary>
    public string ConsoleText => string.Join('\n', Connection.Log
        .Where(l => !l.Contains("MANAGEMENT: CMD", StringComparison.Ordinal) && !l.Contains("MANAGEMENT: >STATE", StringComparison.Ordinal))
        .TakeLast(ConsoleLines));

    public VpnConnection Connection { get; }
    public Profile Profile => Connection.Profile;
    public string Id => Profile.Id;
    public string Name => Profile.Name;
    public ConnectionStatus Status => Connection.Status;
    public bool IsActive => Connection.IsActive;

    public string StatusText => Connection.Status switch
    {
        ConnectionStatus.Connected => Connection.ConnectedSince is { } since
            ? $"Connected · {Connection.LocalIp} · {Format.Duration(DateTimeOffset.Now - since)}"
            : "Connected",
        ConnectionStatus.Connecting => $"Connecting · {StateText(Connection.Detail)}",
        ConnectionStatus.Reconnecting => $"Reconnecting · {StateText(Connection.Detail)}",
        ConnectionStatus.Disconnecting => "Disconnecting…",
        _ when Connection.LastError is { } e => e,
        _ => Profile.IsUserProfile ? "Not connected" : "Not connected · shared profile",
    };

    public string StatusGlyph => Connection.Status switch
    {
        ConnectionStatus.Connected => "",         // CheckMark
        ConnectionStatus.Disconnected when Connection.LastError is not null => "",   // ErrorBadge
        ConnectionStatus.Disconnected => "",      // Shield, gray
        _ => "",                                  // Sync
    };

    public Brush StatusBrush => Res(Connection.Status switch
    {
        ConnectionStatus.Connected => "SystemFillColorSuccessBrush",
        ConnectionStatus.Disconnected when Connection.LastError is not null => "SystemFillColorCriticalBrush",
        ConnectionStatus.Disconnected => "TextFillColorTertiaryBrush",
        _ => "SystemFillColorCautionBrush",
    });

    public string ActionText => Connection.Status switch
    {
        ConnectionStatus.Disconnected => "Connect",
        ConnectionStatus.Connected => "Disconnect",
        _ => "Cancel",
    };

    public bool CanAct => Connection.Status != ConnectionStatus.Disconnecting;
    public Visibility BusyVisibility => Connection.Status is ConnectionStatus.Connecting or ConnectionStatus.Reconnecting or ConnectionStatus.Disconnecting ? Visibility.Visible : Visibility.Collapsed;
    public Visibility IconVisibility => BusyVisibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    public string DownRate => Connection.Status == ConnectionStatus.Connected && Connection.Current is { } c ? Format.Rate(c.InPerSecond) : "";
    public string UpRate => Connection.Status == ConnectionStatus.Connected && Connection.Current is { } c ? Format.Rate(c.OutPerSecond) : "";
    public Visibility RateVisibility => Connection.Status == ConnectionStatus.Connected ? Visibility.Visible : Visibility.Collapsed;

    public bool AutoConnect
    {
        get => App.Current.Connections.Settings.AutoConnect.Contains(Id);
        set => App.Current.Connections.SetAutoConnect(this, value);
    }

    /// <summary>openvpn's state names, in words.</summary>
    public static string StateText(string state) => state switch
    {
        "RESOLVE" => "looking up the server",
        "TCP_CONNECT" or "CONNECTING" => "reaching the server",
        "WAIT" => "waiting for the server",
        "AUTH" => "signing in",
        "AUTH_PENDING" => "waiting for sign-in to complete",
        "GET_CONFIG" => "getting settings",
        "ASSIGN_IP" => "setting up the network adapter",
        "ADD_ROUTES" => "adding routes",
        "Starting" => "starting OpenVPN",
        _ => "starting",
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    private static Brush Res(string key) =>
        Application.Current.Resources.TryGetValue(key, out var v) && v is Brush b ? b : new SolidColorBrush(Microsoft.UI.Colors.Gray);
}
