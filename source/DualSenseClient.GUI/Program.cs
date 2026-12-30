using System;
using System.Diagnostics;
using System.Linq;
using Avalonia;
using DualSenseClient.GUI.Services;
using DualSenseClient.Logging;

namespace DualSenseClient.GUI;

/// <summary>
/// Application entry point. Configures Avalonia and starts the desktop lifetime.
/// </summary>
/// <remarks>
/// Do not use any Avalonia or third-party APIs before <see cref="Main"/> is called,
/// as the framework has not been initialized yet.
/// </remarks>
internal sealed class Program
{
    /// <summary>
    /// Name shared by every launch of the application.
    /// </summary>
    private const string SingleInstanceName = "DualSenseClient";

    /// <summary>
    /// The guard held by this process, or <c>null</c> when not started through <see cref="Main"/>.
    /// </summary>
    internal static SingleInstance? Instance { get; private set; }

    /// <summary>
    /// Executable to start once this process has shut down, set by the updater.
    /// </summary>
    internal static string? RestartPath { get; set; }

    /// <summary>
    /// Whether Windows started this process at sign-in, so the window starts hidden in the tray.
    /// </summary>
    internal static bool StartedWithWindows { get; private set; }

    /// <summary>
    /// Whether the arguments mark a launch made at sign-in.
    /// </summary>
    internal static bool IsStartupLaunch(string[] args) => args.Contains(StartupService.StartupArgument, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The application entry point. Returns at once when another instance is running; otherwise
    /// configures bootstrap logging and starts the Avalonia classic desktop lifetime.
    /// </summary>
    /// <param name="args">Command-line arguments passed to the application.</param>
    [STAThread]
    public static void Main(string[] args)
    {
        // Before anything touches App: its static initializer builds the whole service provider.
        SingleInstance instance = new SingleInstance(SingleInstanceName);
        StartedWithWindows = IsStartupLaunch(args);

        // A sign-in launch must not bring a running instance's window forward.
        if (!instance.TryAcquire(!StartedWithWindows))
        {
            return;
        }

        Instance = instance;
        LoggingSetup.Initialize();
        if (instance.UnavailableReason is { } reason)
        {
            DualSenseClientLogger.For("Program").Warning("Single-instance protection is unavailable", reason);
        }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            DualSenseClientLogger.For("Program")
                .LogExceptionDetails(ex, true, LogLevel.Critical);
            DualSenseClientLogger.Shutdown();
            instance.Dispose();
            throw;
        }

        instance.Dispose();
        Restart();
    }

    /// <summary>
    /// Starts <see cref="RestartPath"/>, after shutdown so the new process finds the controllers,
    /// ports, files and instance mutex free.
    /// </summary>
    private static void Restart()
    {
        if (RestartPath is not { } path)
        {
            return;
        }

        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            // The session log is already closed; reopen it (it appends) to record the failure.
            DualSenseClientLogger.Configure(sink: new FileLogSink(LoggingSetup.LogPath));
            DualSenseClientLogger.For("Program").Error("Failed to restart after the update; start the application manually", ex);
            DualSenseClientLogger.Shutdown();
        }
    }

    /// <summary>
    /// Configures the Avalonia application builder with platform detection, developer tools (in debug mode),
    /// Inter font, and trace logging.
    /// </summary>
    /// <returns>The configured <see cref="AppBuilder"/> instance.</returns>
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
#if DEBUG
            .WithDeveloperTools()
#endif
            .LogToTrace();
}