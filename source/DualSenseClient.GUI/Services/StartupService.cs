using System;
using System.IO;
using DualSenseClient.Logging;
using Microsoft.Win32;

namespace DualSenseClient.GUI.Services;

/// <summary>
/// "Start with Windows", kept only in the per-user registry: the <c>Run</c> value that starts the
/// application, and the <c>StartupApproved</c> value Task Manager writes to disable it.
/// Does nothing outside Windows.
/// </summary>
public sealed class StartupService
{
    /// <summary>
    /// Argument of a launch made by Windows at sign-in.
    /// </summary>
    public const string StartupArgument = "--startup";

    /// <summary>
    /// Name of both registry values.
    /// </summary>
    internal const string ValueName = "DualSenseClient";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private static readonly DualSenseClientLogger _log = DualSenseClientLogger.For("Startup");

    private readonly string _runKey;

    private readonly string _approvedKey;

    private readonly string? _executablePath;

    /// <summary>
    /// Creates the service for the current user and this executable.
    /// </summary>
    public StartupService() : this(RunKey, ApprovedKey, Environment.ProcessPath)
    {
    }

    /// <summary>
    /// Creates the service over other keys below <c>HKEY_CURRENT_USER</c>, for tests.
    /// </summary>
    internal StartupService(string runKey, string approvedKey, string? executablePath)
    {
        _runKey = runKey;
        _approvedKey = approvedKey;
        _executablePath = executablePath;
    }

    /// <summary>
    /// Whether the platform has a startup registration.
    /// </summary>
    public bool IsSupported
    {
        get
        {
            return OperatingSystem.IsWindows();
        }
    }

    /// <summary>
    /// Whether Windows will start the application at sign-in: registered, and not disabled in
    /// Task Manager.
    /// </summary>
    public bool IsEnabled
    {
        get
        {
            if (!OperatingSystem.IsWindows())
            {
                return false;
            }

            try
            {
                using RegistryKey? run = Registry.CurrentUser.OpenSubKey(_runKey);
                if (run?.GetValue(ValueName) is not string)
                {
                    return false;
                }

                using RegistryKey? approved = Registry.CurrentUser.OpenSubKey(_approvedKey);

                // Task Manager marks a disabled entry with an odd first byte.
                return approved?.GetValue(ValueName) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
            }
            catch (Exception ex)
            {
                _log.Warning("Failed to read the startup registration", ex);
                return false;
            }
        }
    }

    /// <summary>
    /// Registers or removes the application. Either way a Task Manager decision is cleared, since
    /// the user has just made a newer one.
    /// </summary>
    /// <returns><c>false</c> when the registry could not be changed; never throws.</returns>
    public bool TrySetEnabled(bool enabled)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            if (enabled)
            {
                if (string.IsNullOrEmpty(_executablePath))
                {
                    _log.Warning("Cannot register for startup: the executable path is unknown");
                    return false;
                }

                using RegistryKey run = Registry.CurrentUser.CreateSubKey(_runKey);
                run.SetValue(ValueName, Command(_executablePath), RegistryValueKind.String);
            }
            else
            {
                using RegistryKey? run = Registry.CurrentUser.OpenSubKey(_runKey, true);
                run?.DeleteValue(ValueName, false);
            }

            using RegistryKey? approved = Registry.CurrentUser.OpenSubKey(_approvedKey, true);
            approved?.DeleteValue(ValueName, false);
            return true;
        }
        catch (Exception ex)
        {
            _log.Warning($"Failed to {(enabled ? "register for" : "remove from")} startup", ex);
            return false;
        }
    }

    /// <summary>
    /// Points an existing registration at this executable when the registered one is gone (the
    /// folder was moved). A registration of another copy that still exists is left alone.
    /// </summary>
    public void RefreshPath()
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(_executablePath))
        {
            return;
        }

        try
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey(_runKey, true);
            if (run?.GetValue(ValueName) is not string command
                || string.Equals(command, Command(_executablePath), StringComparison.OrdinalIgnoreCase)
                || File.Exists(RegisteredPath(command)))
            {
                return;
            }

            run.SetValue(ValueName, Command(_executablePath), RegistryValueKind.String);
            _log.Info("Updated the startup registration to the current location");
        }
        catch (Exception ex)
        {
            _log.Warning("Failed to refresh the startup registration", ex);
        }
    }

    /// <summary>
    /// The <c>Run</c> value data for an executable.
    /// </summary>
    internal static string Command(string executablePath) => $"\"{executablePath}\" {StartupArgument}";

    /// <summary>
    /// The executable of a <c>Run</c> value: the quoted part, or everything before the argument.
    /// </summary>
    private static string RegisteredPath(string command)
    {
        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            return end > 0 ? command.Substring(1, end - 1) : command.Substring(1);
        }

        int argument = command.IndexOf(" " + StartupArgument, StringComparison.OrdinalIgnoreCase);
        return argument > 0 ? command.Substring(0, argument) : command;
    }
}