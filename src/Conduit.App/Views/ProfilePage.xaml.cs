using System.Collections.ObjectModel;
using Conduit.App.Controls;
using Conduit.App.Services;
using Conduit.App.ViewModels;
using Conduit.Core.OpenVpn;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;

namespace Conduit.App.Views;

/// <summary>One profile: live statistics, the throughput chart and the connection log.</summary>
public sealed partial class ProfilePage : Page
{
    private ProfileViewModel? _vm;
    private readonly ObservableCollection<string> _log = [];

    public ProfilePage()
    {
        InitializeComponent();
        LogList.ItemsSource = _log;
    }

    private VpnConnection? Connection => _vm?.Connection;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _vm = e.Parameter is string id ? App.Current.Connections.Find(id) : null;
        if (_vm is null) return;
        NameText.Text = _vm.Name;
        foreach (string line in _vm.Connection.Log) _log.Add(line);
        _vm.PropertyChanged += OnChanged;
        _vm.Connection.LogAdded += OnLog;
        Update();
        ScrollLogToEnd();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        if (_vm is null) return;
        _vm.PropertyChanged -= OnChanged;
        _vm.Connection.LogAdded -= OnLog;
    }

    private void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Update();

    private void OnLog(VpnConnection c, string line)
    {
        if (c.Log.Count == 1) _log.Clear();   // a new connection started a new log
        _log.Add(line);
        while (_log.Count > VpnConnection.MaxLogLines) _log.RemoveAt(0);
        ScrollLogToEnd();
    }

    private void ScrollLogToEnd()
    {
        if (_log.Count > 0) LogList.ScrollIntoView(_log[^1]);
    }

    private void Update()
    {
        if (_vm is not { } vm || Connection is not { } c) return;
        StatusText.Text = vm.StatusText;
        StatusIcon.Glyph = vm.StatusGlyph;
        StatusIcon.Foreground = vm.StatusBrush;
        StatusIcon.Visibility = vm.IconVisibility;
        StatusRing.Visibility = vm.BusyVisibility;
        ToggleButton.Content = vm.ActionText;
        ToggleButton.IsEnabled = vm.CanAct;
        ToggleButton.Style = (Style)Application.Current.Resources[c.Status == ConnectionStatus.Disconnected ? "AccentButtonStyle" : "DefaultButtonStyle"];
        ReconnectButton.Visibility = c.Status is ConnectionStatus.Connected or ConnectionStatus.Reconnecting ? Visibility.Visible : Visibility.Collapsed;

        bool connected = c.Status == ConnectionStatus.Connected;
        DurationValue.Text = c.ConnectedSince is { } since ? Format.Duration(DateTimeOffset.Now - since) : "–";
        DownValue.Text = c.SessionStart is null ? "–" : Format.Bytes(c.SessionIn);
        UpValue.Text = c.SessionStart is null ? "–" : Format.Bytes(c.SessionOut);
        PeakDownValue.Text = c.PeakIn > 0 ? $"Peak {Format.Rate(c.PeakIn)}" : "";
        PeakUpValue.Text = c.PeakOut > 0 ? $"Peak {Format.Rate(c.PeakOut)}" : "";
        IpValue.Text = connected && c.LocalIp.Length > 0 ? c.LocalIp : "–";
        ServerValue.Text = connected ? $"Server {c.RemoteIp}{(c.RemotePort.Length > 0 ? ":" + c.RemotePort : "")}{(c.LocalIpv6.Length > 0 ? " · " + c.LocalIpv6 : "")}" : "";

        // Legend with the current values: the series are identified by name, not by colour alone.
        var now = c.Current;
        Legend.Children.Clear();
        Legend.Children.Add(ThroughputChart.LegendRow("SeriesDownloadBrush", "Download", connected && now is { } d ? Format.Rate(d.InPerSecond) : "–"));
        Legend.Children.Add(ThroughputChart.LegendRow("SeriesUploadBrush", "Upload", connected && now is { } u ? Format.Rate(u.OutPerSecond) : "–"));
        Chart.Update(c.Samples);
    }

    private async void OnToggle(object sender, RoutedEventArgs e)
    {
        if (_vm is not null) await App.Current.Connections.ToggleAsync(_vm);
    }

    private async void OnReconnect(object sender, RoutedEventArgs e)
    {
        if (Connection is { } c) await c.ReconnectAsync();
    }

    private void OnCopyLog(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText(string.Join(Environment.NewLine, _log));
        Clipboard.SetContent(package);
    }

    private void OnOpenLogFile(object sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        if (File.Exists(_vm.Profile.LogPath)) Shell.Edit(_vm.Profile.LogPath);
        else Shell.OpenFolder(OpenVpnInstall.UserLogDir);
    }
}
