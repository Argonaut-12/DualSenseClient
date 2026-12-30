using System;
using System.Collections.Generic;
using System.Linq;
using DualSenseClient.HidHide;
using DualSenseClient.Logging;
using DualSenseClient.Settings;

namespace DualSenseClient.GUI.Services;

/// <summary>
/// Remembers the controllers the user chose to hide, so they can be shown to other programs
/// while the application is closed and hidden again at the next start. Only remembered
/// controllers are touched: anything else was hidden by the user or another tool.
/// </summary>
/// <remarks>Instance IDs can contain a Bluetooth address, so they are never logged here.</remarks>
public sealed class HiddenControllerService
{
    /// <summary>
    /// Logger instance.
    /// </summary>
    private static readonly DualSenseClientLogger _log = DualSenseClientLogger.For("HiddenControllers");

    /// <summary>
    /// The hiding backend.
    /// </summary>
    private readonly IControllerHidingService _hiding;

    /// <summary>
    /// Persists the remembered instance IDs.
    /// </summary>
    private readonly SettingsService _settings;

    /// <summary>
    /// Creates the service.
    /// </summary>
    public HiddenControllerService(IControllerHidingService hiding, SettingsService settings)
    {
        _hiding = hiding;
        _settings = settings;
    }

    /// <summary>
    /// Applies the user's choice for a controller and remembers it.
    /// </summary>
    /// <param name="instanceId">The backend's identifier of the controller.</param>
    /// <param name="hidden">Whether the controller is hidden from other programs.</param>
    public void SetHidden(string instanceId, bool hidden)
    {
        _hiding.SetControllerHidden(instanceId, hidden);

        List<string> remembered = _settings.Settings.HiddenControllers;
        remembered.RemoveAll(id => string.Equals(id, instanceId, StringComparison.OrdinalIgnoreCase));
        if (hidden)
        {
            remembered.Add(instanceId);
        }

        _settings.SaveSettings();
    }

    /// <summary>
    /// Hides every remembered controller again. Called at startup.
    /// </summary>
    public void HideRemembered() => ApplyToRemembered(true);

    /// <summary>
    /// Shows every remembered controller to other programs and keeps the list. Called on exit.
    /// </summary>
    public void ShowRemembered() => ApplyToRemembered(false);

    /// <summary>
    /// Brings every remembered controller to the given state. A failure on one does not stop
    /// the others, and an unavailable backend leaves everything as it is.
    /// </summary>
    private void ApplyToRemembered(bool hidden)
    {
        if (!_hiding.IsAvailable)
        {
            return;
        }

        foreach (string instanceId in _settings.Settings.HiddenControllers.Where(id => !string.IsNullOrWhiteSpace(id)).ToArray())
        {
            try
            {
                if (_hiding.IsControllerHidden(instanceId) != hidden)
                {
                    _hiding.SetControllerHidden(instanceId, hidden);
                }
            }
            catch (Exception ex)
            {
                // The exception text may carry the instance ID, so only its type is logged.
                _log.Warning($"Failed to {(hidden ? "hide" : "show")} a remembered controller ({ex.GetType().Name})");
            }
        }
    }
}