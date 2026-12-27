using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Conduit.App.Services;

public static class Ui
{
    private static readonly SemaphoreSlim DialogGate = new(1, 1);

    /// <summary>
    /// The one way to show a ContentDialog: brings the window up, waits for its XamlRoot, shows dialogs one at a time
    /// (WinUI allows one), and closes the dialog when <paramref name="ct"/> fires. Returns None if it could not be shown.
    /// </summary>
    public static async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog, CancellationToken ct = default)
    {
        App.Current.ShowMainWindow();
        var window = App.Current.MainWindow;
        if (window is null) return ContentDialogResult.None;
        try { await DialogGate.WaitAsync(ct); }
        catch (OperationCanceledException) { return ContentDialogResult.None; }
        try
        {
            XamlRoot? root = null;
            for (int i = 0; i < 100 && root is null; i++)
            {
                if (window.Content is FrameworkElement { XamlRoot: { } r, IsLoaded: true }) root = r;
                else await Task.Delay(20);
            }
            if (root is null || ct.IsCancellationRequested) return ContentDialogResult.None;
            dialog.XamlRoot = root;
            dialog.Style ??= Application.Current.Resources["DefaultContentDialogStyle"] as Style;
            using var reg = ct.Register(() => window.DispatcherQueue.TryEnqueue(() => dialog.Hide()));
            return await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Write("Dialog", ex);
            return ContentDialogResult.None;
        }
        finally { DialogGate.Release(); }
    }

    public static async Task MessageAsync(string title, string message) =>
        await ShowDialogAsync(new ContentDialog
        {
            Title = title, CloseButtonText = "OK", DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
        });

    public static async Task<bool> ConfirmAsync(string title, string message, string primary, bool destructive = false, CancellationToken ct = default) =>
        await ShowDialogAsync(new ContentDialog
        {
            Title = title, PrimaryButtonText = primary, CloseButtonText = "Cancel",
            DefaultButton = destructive ? ContentDialogButton.Close : ContentDialogButton.Primary,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
        }, ct) == ContentDialogResult.Primary;
}
