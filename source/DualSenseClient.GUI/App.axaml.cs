using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using DualSenseClient.Controllers;
using DualSenseClient.Controllers.Emulation;
using DualSenseClient.GUI.Services;
using DualSenseClient.GUI.ViewModels;
using DualSenseClient.GUI.Views;
using DualSenseClient.HidHide;
using DualSenseClient.Logging;
using DualSenseClient.Settings;
using LogLevel = DualSenseClient.Logging.LogLevel;

namespace DualSenseClient.GUI;

public partial class App : Application
{
    /// <summary>
    /// Gets the desktop application lifetime, or <c>null</c> if not running as a desktop app.
    /// </summary>
    /// <remarks>
    /// Provides access to desktop-specific functionality such as the main window and
    /// shutdown modes. Initialized during <see cref="OnFrameworkInitializationCompleted"/>.
    /// </remarks>
    public static readonly IClassicDesktopStyleApplicationLifetime? Desktop = Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;

    /// <summary>
    /// Gets the main application window, or <c>null</c> if not running as a desktop app.
    /// </summary>
    public static Window? MainWindow
    {
        get
        {
            return Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop ? desktop.MainWindow : null;
        }
    }

    /// <summary>
    /// Gets the dependency injection service provider for the application.
    /// </summary>
    /// <remarks>
    /// Configured once at static initialization time via <see cref="ServiceConfigurator.ConfigureServices"/>.
    /// All application services should be resolved from this provider.
    /// </remarks>
    public static IServiceProvider Services { get; private set; } = ServiceConfigurator.ConfigureServices();

    /// <summary>
    /// Whether the application is shutting down via the tray menu's Exit item.
    /// Set so the main window's close handler stops intercepting window closes
    /// and lets the shutdown proceed.
    /// </summary>
    public static bool IsExiting { get; set; }

    /// <summary>
    /// Logger instance for application-level events.
    /// </summary>
    private static readonly DualSenseClientLogger _log = DualSenseClientLogger.For("App");

    /// <summary>
    /// Loads the XAML resources for this application.
    /// </summary>
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <summary>
    /// Called when the Avalonia framework has completed initialization.
    /// Configures logging, localization, theme, global exception handlers, and creates the main window.
    /// </summary>
    public override void OnFrameworkInitializationCompleted()
    {
        if (Desktop is { } desktop)
        {
            SettingsService settingsService = Services.GetRequiredService<SettingsService>();
            _ = settingsService.Settings;

            LogLevel logLevel = settingsService.Settings.Debug.LogLevel;
            LoggingSetup.SetLevel(logLevel);

            // Release the controllers, then flush and close the file sink when the app exits.
            desktop.Exit += (_, _) => ShutDown();

            _log.Info($"===== DualSense Client session started (PID {Environment.ProcessId}) =====");
            _log.Info($"Log level: {logLevel}");
            BuildInfo.LogStartupBanner(_log);
            string logStatus = LoggingSetup.CurrentLogFilePath is { } logFilePath
                ? logFilePath
                : $"unavailable ({LoggingSetup.LogPath})";
            _log.Info($"Log file: {logStatus}");
            RegisterGlobalExceptionHandlers();

            LocalizationService.LoadLanguage(settingsService.Settings.Ui.Language);

            ThemeService themeService = Services.GetRequiredService<ThemeService>();
            themeService.SetTheme(settingsService.Settings.Ui.Theme);

            MainWindow mainWindow = Services.GetRequiredService<MainWindow>();
            desktop.MainWindow = mainWindow;

            // A later launch asks this instance to show itself. The request can run before the
            // window has opened, so it also cancels the start-in-tray hide subscribed below.
            Program.Instance?.StartListening(() => Dispatcher.UIThread.Post(() =>
            {
                if (!IsExiting)
                {
                    mainWindow.Opened -= HideStartupWindow;
                    ShowWindow(mainWindow);
                }
            }));

            // The registered startup command follows the application when its folder moves.
            Services.GetRequiredService<StartupService>().RefreshPath();

            // When "start in tray" is enabled or Windows started us, hide the window once it opens.
            // The lifetime's ShowMainWindow call runs after this method, so the
            // window must be hidden in its Opened handler instead of here.
            if (settingsService.Settings.Ui.StartInTray || Program.StartedWithWindows)
            {
                mainWindow.Opened += HideStartupWindow;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Shows and activates a window, restoring it if it was minimized.
    /// </summary>
    /// <param name="window">The window to bring up.</param>
    internal static void ShowWindow(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Show();
        window.Activate();
    }

    /// <summary>
    /// Stops the background services and resets the controllers in dependency order, then
    /// saves controller info and closes the log. Every step is bounded and isolated.
    /// </summary>
    private static void ShutDown()
    {
        // First, so a launch during exit waits for this process instead of being swallowed.
        Program.Instance?.StopListening();

        TimeSpan timeout = TimeSpan.FromSeconds(5);

        // No new controllers may arrive. The enumerator joins its thread for up to 5 s.
        ShutdownSequence.RunStep("stop watching for controllers",
            () => Services.GetRequiredService<IControllerScanner>().StopWatching(), TimeSpan.FromSeconds(6));

        // Restores hide state, so it needs the devices and the hiding service alive.
        ShutdownSequence.RunStep("stop auto profiles",
            () => Services.GetRequiredService<AutoProfileCoordinator>().Dispose(), timeout);
        ShutdownSequence.RunStep("release touchpad mouse",
            () => Services.GetRequiredService<TouchpadMouseCoordinator>().Dispose(), timeout);

        // May still write an audio route reset to the device.
        ShutdownSequence.RunStep("stop special actions",
            () => Services.GetRequiredService<SpecialActionCoordinator>().Dispose(), timeout);

        // After special actions, which dismiss their sticky popups.
        ShutdownSequence.RunStep("stop notification popups",
            () => (Services.GetRequiredService<INotificationPopupService>() as NotificationPopupService)?.Dispose(), timeout);

        // Can wait about 6 s for a virtual controller creation in flight.
        ShutdownSequence.RunStep("stop emulation",
            () => Services.GetRequiredService<IEmulationService>().Dispose(), TimeSpan.FromSeconds(8));

        IControllerDevice[] devices = [];
        ShutdownSequence.RunStep("list controllers",
            () => devices = Services.GetRequiredService<IControllerTracker>().Controllers.ToArray(), timeout);
        foreach (IControllerDevice device in devices)
        {
            // One step per device, so one bad device cannot skip the rest.
            ShutdownSequence.RunStep($"reset {device.Info.ProductName}", device.Dispose, timeout);
        }

        // Controllers disconnected just before exit are no longer tracked but may still be resetting.
        ShutdownSequence.RunStep("finish releasing disconnected controllers",
            () => Services.GetRequiredService<MainViewModel>().PendingDisposals.Wait(), timeout);

        // Shown only now, after the virtual controllers are gone, so a game never sees both.
        // After "stop auto profiles", which restores what its rules changed.
        if (OperatingSystem.IsWindows())
        {
            ShutdownSequence.RunStep("show hidden controllers",
                () => Services.GetRequiredService<HiddenControllerService>().ShowRemembered(), timeout);
        }

        // The Linux hiding service owns a helper socket that should be closed before shutdown.
        if (OperatingSystem.IsLinux())
        {
            ShutdownSequence.RunStep("close the hiding service", () =>
            {
                if (Services.GetRequiredService<IControllerHidingService>() is LinuxControllerHidingService hidingService)
                {
                    hidingService.Dispose();
                }
            }, timeout);
        }

        // MainViewModel (mutates UI-bound collections), the service provider, the audio engine and
        // the HID enumerator are left to the OS: HidApi.Exit is unsafe if a read thread was abandoned.

        // Saving is a separate best-effort step: a failing coordinator must not
        // discard the settings persisted on exit.
        try
        {
            Services.GetRequiredService<ControllerInfoService>().Save();
        }
        catch (Exception ex)
        {
            _log.Error("Failed to save controller info on exit", ex);
        }

        _log.Info("Closing DualSense Client");
        _log.Info("DualSense Client session ended");
        DualSenseClientLogger.Shutdown();
    }

    /// <summary>
    /// Hides the main window on its first opening when the "start in tray" setting
    /// is enabled, leaving the application running in the system tray.
    /// </summary>
    private static void HideStartupWindow(object? sender, EventArgs e)
    {
        if (sender is not MainWindow mainWindow)
        {
            return;
        }

        mainWindow.Opened -= HideStartupWindow;
        mainWindow.Hide();
    }

    /// <summary>
    /// Registers global exception handlers for <see cref="TaskScheduler.UnobservedTaskException"/>,
    /// <see cref="AppDomain.UnhandledException"/>, and <see cref="Dispatcher.UIThread.UnhandledException"/>.
    /// Every caught exception is logged with its exception object so the stack trace is preserved.
    /// </summary>
    private void RegisterGlobalExceptionHandlers()
    {
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            args.SetObserved();
            _log.Error("Unobserved task exception occurred", args.Exception);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            bool isTerminating = args.IsTerminating;
            if (args.ExceptionObject is Exception ex)
            {
                _log.Critical($"Unhandled exception in AppDomain (Terminating: {isTerminating})", ex);
            }
            else
            {
                _log.Critical($"Non-exception object thrown in AppDomain (Terminating: {isTerminating}): {args.ExceptionObject.GetType().FullName ?? "null"}");
            }

            // The process is about to die, so the background flush timer can no longer be
            // relied on. Flush all buffered entries and close the file sink before exit.
            if (args.IsTerminating)
            {
                DualSenseClientLogger.Shutdown();
            }
        };

        Dispatcher.UIThread.UnhandledException += (_, args) =>
        {
            args.Handled = true;
            _log.Error("Unhandled exception on UI thread", args.Exception);
        };
    }
}