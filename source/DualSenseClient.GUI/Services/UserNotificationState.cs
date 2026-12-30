using System;
using System.Runtime.InteropServices;

namespace DualSenseClient.GUI.Services;

/// <summary>
/// Asks Windows whether the user can be interrupted right now.
/// </summary>
internal static class UserNotificationState
{
    /// <summary>
    /// Returns the <c>QUERY_USER_NOTIFICATION_STATE</c> value, or <c>null</c> when it cannot be
    /// read (the call failed, or the platform is not Windows).
    /// </summary>
    public static int? Query()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        return SHQueryUserNotificationState(out int state) == 0 ? state : null;
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);
}