using Conduit.App.Services;
using Conduit.App.ViewModels;
using Conduit.Core.OpenVpn;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Conduit.App.Views;

public sealed partial class ConnectionsPage : Page
{
    private static ConnectionManager Connections => App.Current.Connections;

    public ConnectionsPage()
    {
        InitializeComponent();
        List.ItemsSource = Connections.Profiles;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        Connections.Changed += Update;
        Connections.Profiles.CollectionChanged += OnProfilesChanged;
        OpenVpnSetup.StateChanged += OnSetupStateChanged;
        App.Current.Updates.Changed += ShowUpdate;
        App.Current.Updates.OpenVpn.Changed += ShowOpenVpnUpdate;
        Update();
        ShowUpdate();
        ShowOpenVpnUpdate();
        _ = CheckSetupAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        Connections.Changed -= Update;
        Connections.Profiles.CollectionChanged -= OnProfilesChanged;
        OpenVpnSetup.StateChanged -= OnSetupStateChanged;
        App.Current.Updates.Changed -= ShowUpdate;
        App.Current.Updates.OpenVpn.Changed -= ShowOpenVpnUpdate;
    }

    private void ShowUpdate()
    {
        var updates = App.Current.Updates;
        if (updates.Available is { } version) UpdateInfo.Title = $"Conduit {version} is available";
        UpdateInfo.IsOpen = updates.ShowMessage;
    }

    private void OnUpdateInfoClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton) App.Current.Updates.Dismiss();
    }

    private async void OnShowUpdate(object sender, RoutedEventArgs e) => await App.Current.Updates.CheckAndShowAsync();

    private void ShowOpenVpnUpdate()
    {
        var updates = App.Current.Updates.OpenVpn;
        bool show = updates.ShowMessage;
        if (show && updates.Available is { } update)
        {
            OpenVpnUpdateInfo.Title = $"OpenVPN {update.To} is available";
            OpenVpnUpdateInfo.Message = $"You have {update.From}.";
        }
        OpenVpnUpdateInfo.IsOpen = show;
    }

    private void OnOpenVpnUpdateInfoClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton) App.Current.Updates.OpenVpn.Dismiss();
    }

    private async void OnUpdateOpenVpn(object sender, RoutedEventArgs e) => await App.Current.Updates.OpenVpn.UpdateAsync();

    private void OnSetupStateChanged()
    {
        ShowOpenVpnUpdate();
        _ = CheckSetupAsync();
    }

    private async void OnInstallOpenVpn(object sender, RoutedEventArgs e)
    {
        await Connections.InstallOpenVpnAsync();
        await CheckSetupAsync();
    }

    private void OnProfilesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => Update();

    private void Update()
    {
        int n = Connections.Profiles.Count, connected = Connections.ConnectedCount;
        Summary.Text = n == 0 ? "Import a profile to get started."
            : $"{n} profile{(n == 1 ? "" : "s")} · {(connected == 0 ? "not connected" : $"{connected} connected")}";
        EmptyState.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Shows what is missing for connections to work: OpenVPN itself or its Interactive Service.</summary>
    private async Task CheckSetupAsync()
    {
        var install = Connections.Install;
        var service = await Task.Run(OpenVpnInstall.QueryInteractiveService);
        bool installing = OpenVpnSetup.IsRunning;
        InstallButton.Visibility = !install.IsInstalled && !installing ? Visibility.Visible : Visibility.Collapsed;
        InstallProgress.Visibility = installing ? Visibility.Visible : Visibility.Collapsed;
        if (installing)
        {
            SetupInfo.Severity = InfoBarSeverity.Informational;
            SetupInfo.Title = OpenVpnSetup.IsUpdating ? "Updating OpenVPN…" : "Installing OpenVPN…";
            SetupInfo.Message = "Accept the Windows prompt for administrator rights. This takes about a minute.";
        }
        else if (!install.IsInstalled)
        {
            SetupInfo.Severity = InfoBarSeverity.Warning;
            SetupInfo.Title = "OpenVPN is not installed";
            SetupInfo.Message = ConnectionManager.InstallExplanation;
        }
        else if (service is not (ServiceStatus.Running or ServiceStatus.Starting))
        {
            SetupInfo.Severity = InfoBarSeverity.Warning;
            SetupInfo.Title = "The OpenVPN Interactive Service is not running";
            SetupInfo.Message = service == ServiceStatus.NotInstalled
                ? "Reinstall OpenVPN with the Interactive Service component."
                : "Start “OpenVPN Interactive Service” in Services (services.msc).";
        }
        SetupInfo.IsOpen = installing || !install.IsInstalled || service is not (ServiceStatus.Running or ServiceStatus.Starting);
    }

    private static ProfileViewModel? FromTag(object sender) =>
        (sender as FrameworkElement)?.Tag is string id ? Connections.Find(id) : null;

    private async void OnToggle(object sender, RoutedEventArgs e)
    {
        if (FromTag(sender) is { } p) await Connections.ToggleAsync(p);
    }

    private void OnCardTapped(object sender, TappedRoutedEventArgs e)
    {
        // Buttons on the card handle their own taps.
        if (e.OriginalSource is DependencyObject d && FindParent<ButtonBase>(d) is not null) return;
        if (FromTag(sender) is { } p) App.Current.MainWindow?.ShowProfile(p.Id);
    }

    /// <summary>Clicks in the log are for selecting text, not for opening the details page.</summary>
    private void OnConsoleTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null and not T) d = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d);
        return d as T;
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        if (FromTag(sender) is not { } p) return;
        var menu = new MenuFlyout();
        menu.Items.Add(Item("Details", "", () => App.Current.MainWindow?.ShowProfile(p.Id)));
        var auto = new ToggleMenuFlyoutItem { Text = "Connect when Conduit starts", IsChecked = p.AutoConnect };
        auto.Click += (_, _) => p.AutoConnect = auto.IsChecked;
        menu.Items.Add(auto);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Edit configuration", "", () => Shell.Edit(p.Profile.ConfigPath)));
        menu.Items.Add(Item("Show in Explorer", "", () => Shell.ShowInExplorer(p.Profile.ConfigPath)));
        if (File.Exists(p.Profile.LogPath)) menu.Items.Add(Item("Open log file", "", () => Shell.Edit(p.Profile.LogPath)));
        if (Connections.HasSavedCredentials(p))
            menu.Items.Add(Item("Forget saved password", "", () => Connections.ForgetCredentials(p)));
        if (p.Profile.IsUserProfile)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Item("Delete", "", () => _ = DeleteAsync(p)));
        }
        menu.ShowAt((FrameworkElement)sender);
    }

    private static MenuFlyoutItem Item(string text, string glyph, Action action)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        item.Click += (_, _) => action();
        return item;
    }

    private static async Task DeleteAsync(ProfileViewModel p)
    {
        if (p.IsActive)
        {
            await Ui.MessageAsync("Disconnect first", $"“{p.Name}” is connected. Disconnect it before deleting the profile.");
            return;
        }
        if (!await Ui.ConfirmAsync($"Delete “{p.Name}”?", "The profile and its key files are moved to the Recycle Bin, and a saved password is removed.", "Delete", destructive: true))
            return;
        try
        {
            Connections.ForgetCredentials(p);
            Connections.SetAutoConnect(p, false);
            ProfileStore.Delete(p.Profile);
            Connections.Rescan();
        }
        catch (Exception ex) { await Ui.MessageAsync("The profile could not be deleted", ex.Message); }
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Current.MainWindow!));
        picker.FileTypeFilter.Add("." + Connections.Install.ConfigExtension);
        if (Connections.Install.ConfigExtension != "conf") picker.FileTypeFilter.Add(".conf");
        var files = await picker.PickMultipleFilesAsync();
        foreach (var f in files) await ImportAsync(f.Path);
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e) => Shell.OpenFolder(OpenVpnInstall.UserConfigDir);

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Import profile";
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        foreach (var item in await e.DataView.GetStorageItemsAsync())
            if (item is StorageFile f && (f.FileType.Equals("." + Connections.Install.ConfigExtension, StringComparison.OrdinalIgnoreCase) || f.FileType.Equals(".conf", StringComparison.OrdinalIgnoreCase)))
                await ImportAsync(f.Path);
    }

    /// <summary>Copies a profile (and the key files next to it) into the user's profiles folder.</summary>
    public static async Task ImportAsync(string path)
    {
        try
        {
            string target = await Task.Run(() => ProfileStore.Import(path, Connections.Install));
            Connections.Rescan();
            App.Current.MainWindow?.ShowInfo(InfoBarSeverity.Success, "", $"Imported “{Path.GetFileNameWithoutExtension(target)}”.");
        }
        catch (Exception ex) { await Ui.MessageAsync("The profile could not be imported", ex.Message); }
    }
}
