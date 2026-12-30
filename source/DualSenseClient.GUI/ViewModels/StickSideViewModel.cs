using System;
using CommunityToolkit.Mvvm.ComponentModel;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.GUI.ViewModels;

/// <summary>
/// Editor of one stick's <see cref="StickSettings"/> in a profile.
/// </summary>
public sealed class StickSideViewModel : ObservableObject
{
    /// <summary>
    /// The stored settings, edited in place.
    /// </summary>
    private readonly StickSettings _settings;

    /// <summary>
    /// Invoked after every edit.
    /// </summary>
    private readonly Action _changed;

    /// <summary>
    /// Creates the editor.
    /// </summary>
    /// <param name="title">The stick's name.</param>
    /// <param name="settings">The stored settings.</param>
    /// <param name="changed">Invoked after every edit.</param>
    public StickSideViewModel(string title, StickSettings settings, Action changed)
    {
        Title = title;
        _settings = settings;
        _changed = changed;
    }

    /// <summary>
    /// The stick's name.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// Deadzone in percent.
    /// </summary>
    public int Deadzone
    {
        get
        {
            return _settings.Deadzone;
        }
        set
        {
            int clamped = Math.Clamp(value, 0, StickSettings.MaxDeadzone);
            if (clamped == _settings.Deadzone)
            {
                return;
            }

            _settings.Deadzone = clamped;
            OnPropertyChanged();
            _changed();
        }
    }

    /// <summary>
    /// Response curve.
    /// </summary>
    public int Sensitivity
    {
        get
        {
            return _settings.Sensitivity;
        }
        set
        {
            int clamped = Math.Clamp(value, -StickSettings.MaxSensitivity, StickSettings.MaxSensitivity);
            if (clamped == _settings.Sensitivity)
            {
                return;
            }

            _settings.Sensitivity = clamped;
            OnPropertyChanged();
            _changed();
        }
    }
}