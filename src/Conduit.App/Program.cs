using Conduit.App.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Conduit.App;

public static class Program
{
    /// <summary>Started at sign-in: stay in the notification area.</summary>
    public static bool StartInTray { get; private set; }

    [STAThread]
    private static int Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        // --tray from the Run key; the MSIX startup task starts the app without arguments, as a StartupTask activation.
        StartInTray = args.Contains("--tray", StringComparer.OrdinalIgnoreCase)
                      || AppInstance.GetCurrent().GetActivatedEventArgs().Kind == ExtendedActivationKind.StartupTask;

        // One instance per user: a second start brings the running one to the front (and hands over a file to import).
        var instance = AppInstance.FindOrRegisterForKey("Conduit.App");
        if (!instance.IsCurrent)
        {
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            Task.Run(() => instance.RedirectActivationToAsync(activation).AsTask()).Wait();
            return 0;
        }

        Application.Start(p =>
        {
            SynchronizationContext.SetSynchronizationContext(new SafeSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
        return 0;
    }
}
