using Conduit.App.Services;
using Conduit.App.Views;
using Conduit.Core.Storage;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Windows.Graphics;

namespace Conduit.App;

public sealed partial class MainWindow : Window
{
    private static readonly Dictionary<string, Type> Pages = new()
    {
        ["connections"] = typeof(ConnectionsPage),
        ["statistics"] = typeof(StatisticsPage),
        ["settings"] = typeof(SettingsPage),
    };

    private RectInt32 _normalBounds;
    private bool _startMaximized;

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(App.IconPath);
        SetInitialSize();
        Nav.SelectedItem = Nav.MenuItems[0];
    }

    /// <summary>Opens a profile's detail page (live chart and log).</summary>
    public void ShowProfile(string id) =>
        ContentFrame.Navigate(typeof(ProfilePage), id, new SlideNavigationTransitionInfo { Effect = SlideNavigationTransitionEffect.FromRight });

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        string tag = args.IsSettingsSelected ? "settings" : (string)((NavigationViewItem)args.SelectedItem).Tag;
        if (ContentFrame.CurrentSourcePageType != Pages[tag])
            ContentFrame.Navigate(Pages[tag], null, new EntranceNavigationTransitionInfo());
    }

    private void OnFrameNavigated(object sender, NavigationEventArgs e)
    {
        // Keep the selection in sync when going back; a profile page belongs to Connections.
        string? tag = e.SourcePageType == typeof(ProfilePage) ? "connections" : Pages.FirstOrDefault(p => p.Value == e.SourcePageType).Key;
        if (tag is null) return;
        object? item = tag == "settings" ? Nav.SettingsItem : Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag);
        if (item is not null && !ReferenceEquals(Nav.SelectedItem, item)) Nav.SelectedItem = item;
    }

    private void OnBackRequested(TitleBar sender, object args)
    {
        if (ContentFrame.CanGoBack) ContentFrame.GoBack();
    }

    private void OnPaneToggleRequested(TitleBar sender, object args) => Nav.IsPaneOpen = !Nav.IsPaneOpen;

    public void ShowInfo(InfoBarSeverity severity, string title, string message)
    {
        GlobalInfo.Severity = severity;
        GlobalInfo.Title = title;
        GlobalInfo.Message = message;
        GlobalInfo.IsOpen = true;
    }

    public void ShowError(string title, string message) => ShowInfo(InfoBarSeverity.Error, title, message);

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Native.User32.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    /// <summary>Restores the remembered placement (clamped to a monitor that is present now), or uses the design size.</summary>
    private void SetInitialSize()
    {
        double scale = Native.User32.GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        if (scale <= 0) scale = 1;
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.PreferredMinimumWidth = (int)(720 * scale);
            p.PreferredMinimumHeight = (int)(520 * scale);
        }

        if (WindowPlacement.Load() is { } saved)
        {
            var rect = new RectInt32(saved.X, saved.Y, saved.Width, saved.Height);
            var area = DisplayArea.GetFromRect(rect, DisplayAreaFallback.Nearest).WorkArea;
            int w = Math.Min(saved.Width, area.Width), h = Math.Min(saved.Height, area.Height);
            AppWindow.MoveAndResize(new RectInt32(
                Math.Clamp(saved.X, area.X, area.X + area.Width - w), Math.Clamp(saved.Y, area.Y, area.Y + area.Height - h), w, h));
            _startMaximized = saved.Maximized;
        }
        else
        {
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            AppWindow.Resize(new SizeInt32(Math.Min((int)(1100 * scale), (int)(area.Width * 0.92)), Math.Min((int)(780 * scale), (int)(area.Height * 0.92))));
            var size = AppWindow.Size;
            AppWindow.Move(new PointInt32(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2));
        }
        _normalBounds = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);

        AppWindow.Changed += (sender, args) =>
        {
            if ((args.DidPositionChange || args.DidSizeChange) && sender.IsVisible
                && sender.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
                _normalBounds = new RectInt32(sender.Position.X, sender.Position.Y, sender.Size.Width, sender.Size.Height);
        };
    }

    public void ApplyStartupState()
    {
        if (!_startMaximized) return;
        _startMaximized = false;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (AppWindow.Presenter is OverlappedPresenter p) p.Maximize();
        });
    }

    public void SavePlacement() => WindowPlacement.Save(new WindowPlacementData(
        _normalBounds.X, _normalBounds.Y, _normalBounds.Width, _normalBounds.Height,
        AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized }));

    // ------------------------------------------------------------ donation prompt

    private static readonly TimeSpan DonateWaitAfterOpen = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DonateRetry = TimeSpan.FromSeconds(5);
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _donateTimer;

    /// <summary>
    /// Asks <see cref="DonatePrompt"/> 20 s after the window opens and shows the card when it says so, but not
    /// while the window is minimized or a dialog is open: then it tries again every 5 s.
    /// </summary>
    public void ScheduleDonatePrompt()
    {
        if (_donateTimer is not null || DonateCard.Visibility == Visibility.Visible) return;
        bool? due = null;
        _donateTimer = DispatcherQueue.CreateTimer();
        _donateTimer.IsRepeating = false;
        _donateTimer.Interval = DonateWaitAfterOpen;
        _donateTimer.Tick += async (timer, _) =>
        {
            if (!AppWindow.IsVisible) { _donateTimer = null; return; }   // closed to the tray: ask next time
            due ??= await Task.Run(() => DonatePrompt.Default.ShouldShow());
            if (due != true) { _donateTimer = null; return; }

            bool minimized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
            bool dialogOpen = Content.XamlRoot is { } root
                && Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Any(p => p.Child is ContentDialog);
            if (minimized || dialogOpen)
            {
                timer.Interval = DonateRetry;
                timer.Start();
                return;
            }
            _donateTimer = null;
            DonateCard.Visibility = Visibility.Visible;
        };
        _donateTimer.Start();
    }

    private void FinishDonate(DonateAnswer answer)
    {
        DonateCard.Visibility = Visibility.Collapsed;
        _ = Task.Run(() => DonatePrompt.Default.Answer(answer));
    }

    private void OnDonatePayPal(object sender, RoutedEventArgs e)
    {
        Shell.Open(Links.PayPal);
        FinishDonate(DonateAnswer.Donated);
    }

    private void OnDonateGitHub(object sender, RoutedEventArgs e)
    {
        Shell.Open(Links.GitHubSponsors);
        FinishDonate(DonateAnswer.Donated);
    }

    private void OnDonateLater(object sender, RoutedEventArgs e) => FinishDonate(DonateAnswer.Later);
    private void OnDonateNever(object sender, RoutedEventArgs e) => FinishDonate(DonateAnswer.Never);
}

/// <summary>The project's web links, in one place.</summary>
internal static class Links
{
    public const string Repository = "https://github.com/cyberjunky/conduit";
    public const string Issues = Repository + "/issues";
    public const string PayPal = "https://www.paypal.me/cyberjunkynl/";
    public const string GitHubSponsors = "https://github.com/sponsors/cyberjunky";
}
