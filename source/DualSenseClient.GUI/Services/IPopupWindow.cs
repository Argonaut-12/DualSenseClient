using System;

namespace DualSenseClient.GUI.Services;

/// <summary>
/// The window operations <see cref="NotificationPopupService"/> needs, so tests can run its
/// queue without a UI. Implemented by <see cref="Views.NotificationPopupWindow"/>.
/// </summary>
internal interface IPopupWindow
{
    /// <summary>Raised once the window has closed.</summary>
    event EventHandler? Closed;

    /// <summary>Whether the window is on screen.</summary>
    bool IsVisible { get; }

    /// <summary>Shows the window without activating it.</summary>
    void Show();

    /// <summary>Takes the window off screen at once, without the closing animation.</summary>
    void Hide();

    /// <summary>Closes the window.</summary>
    void Close();
}