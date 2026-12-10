using Conduit.App.Controls;
using Conduit.App.Services;
using Conduit.Core.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Conduit.App.Views;

public sealed partial class StatisticsPage : Page
{
    private const string AllProfiles = "";
    private bool _loading;

    public StatisticsPage()
    {
        InitializeComponent();
        Legend.Children.Add(ThroughputChart.LegendRow("SeriesDownloadBrush", "Download", ""));
        Legend.Children.Add(ThroughputChart.LegendRow("SeriesUploadBrush", "Upload", ""));
    }

    private static ConnectionManager Connections => App.Current.Connections;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _loading = true;
        RangeBox.SelectedIndex = 1;
        ProfileBox.Items.Clear();
        ProfileBox.Items.Add(new ComboBoxItem { Content = "All profiles", Tag = AllProfiles });
        // Profiles from the history too, so deleted ones still show their past traffic.
        foreach (var name in Connections.History.Sessions.GroupBy(s => s.ProfileId).Select(g => (Id: g.Key, Name: g.Last().ProfileName))
                     .UnionBy(Connections.Profiles.Select(p => (p.Id, p.Name)), x => x.Id).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
            ProfileBox.Items.Add(new ComboBoxItem { Content = name.Name, Tag = name.Id });
        ProfileBox.SelectedIndex = 0;
        _loading = false;
        Connections.HistoryChanged += Update;
        Update();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => Connections.HistoryChanged -= Update;

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) Update();
    }

    private void Update()
    {
        int days = int.Parse((string)((ComboBoxItem)RangeBox.SelectedItem).Tag);
        string profile = (string)(((ComboBoxItem?)ProfileBox.SelectedItem)?.Tag ?? AllProfiles);
        var from = new DateTimeOffset(DateTime.Today.AddDays(1 - days));
        var sessions = Connections.History.Sessions
            .Where(s => s.End >= from && (profile == AllProfiles || s.ProfileId == profile))
            .ToList();

        DownTotal.Text = Format.Bytes(sessions.Sum(s => s.BytesIn));
        UpTotal.Text = Format.Bytes(sessions.Sum(s => s.BytesOut));
        TimeTotal.Text = sessions.Count == 0 ? "0 s" : Format.Duration(TimeSpan.FromTicks(sessions.Sum(s => s.Duration.Ticks)));
        SessionCount.Text = sessions.Count.ToString();
        Chart.Update(TrafficHistory.Daily(sessions, days));

        // Per profile: the share of all traffic, as a bar and in numbers.
        ByProfile.Items.Clear();
        var groups = sessions.GroupBy(s => s.ProfileId)
            .Select(g => (Name: g.Last().ProfileName, In: g.Sum(s => s.BytesIn), Out: g.Sum(s => s.BytesOut), Time: TimeSpan.FromTicks(g.Sum(s => s.Duration.Ticks)), Count: g.Count()))
            .OrderByDescending(g => g.In + g.Out).ToList();
        long most = groups.Count == 0 ? 1 : Math.Max(1, groups.Max(g => g.In + g.Out));
        foreach (var g in groups) ByProfile.Items.Add(ProfileRow(g.Name, g.In, g.Out, g.Time, g.Count, most));
        ByProfileHeader.Visibility = ByProfile.Visibility = profile == AllProfiles && groups.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

        Sessions.Items.Clear();
        foreach (var s in sessions.OrderByDescending(s => s.End).Take(25)) Sessions.Items.Add(SessionRow(s));
        NoSessions.Visibility = sessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static Border Card(UIElement child) => new() { Style = (Style)Application.Current.Resources["CardStyle"], Child = child };

    private static TextBlock Secondary(string text) => new() { Text = text, Style = (Style)Application.Current.Resources["SecondaryTextStyle"] };

    private static Border ProfileRow(string name, long bytesIn, long bytesOut, TimeSpan time, int count, long most)
    {
        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = name, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        text.Children.Add(Secondary($"{count} session{(count == 1 ? "" : "s")} · {Format.Duration(time)}"));
        grid.Children.Add(text);

        var numbers = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        numbers.Children.Add(ThroughputChart.LegendRow("SeriesDownloadBrush", "", Format.Bytes(bytesIn)));
        numbers.Children.Add(ThroughputChart.LegendRow("SeriesUploadBrush", "", Format.Bytes(bytesOut)));
        Grid.SetColumn(numbers, 1);
        Grid.SetRowSpan(numbers, 2);
        grid.Children.Add(numbers);

        // Share bar: download and upload segments, 2 px apart, scaled to the busiest profile.
        var bar = new Grid { Height = 6, ColumnSpacing = 2 };
        double total = bytesIn + bytesOut, share = total / most;
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(bytesIn / Math.Max(1, total) * share, 0.0001), GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(bytesOut / Math.Max(1, total) * share, 0.0001), GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1 - share, 0.0001), GridUnitType.Star) });
        bar.Children.Add(new Border { Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SeriesDownloadBrush"], CornerRadius = new CornerRadius(3, 0, 0, 3) });
        var upSeg = new Border { Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SeriesUploadBrush"], CornerRadius = new CornerRadius(0, 3, 3, 0) };
        Grid.SetColumn(upSeg, 1);
        bar.Children.Add(upSeg);
        Grid.SetRow(bar, 1);
        grid.Children.Add(bar);
        return Card(grid);
    }

    private static Border SessionRow(SessionRecord s)
    {
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        left.Children.Add(new TextBlock { Text = s.ProfileName, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        left.Children.Add(Secondary($"{Format.When(s.Start)} · {Format.Duration(s.Duration)}"));
        grid.Children.Add(left);
        var right = Secondary($"↓ {Format.Bytes(s.BytesIn)}   ↑ {Format.Bytes(s.BytesOut)}");
        right.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return Card(grid);
    }

    private async void OnClear(object sender, RoutedEventArgs e)
    {
        if (!await Ui.ConfirmAsync("Clear the connection history?", "All statistics are removed. Profiles and passwords are not affected.", "Clear", destructive: true)) return;
        Connections.History.Clear();
        Update();
    }
}
