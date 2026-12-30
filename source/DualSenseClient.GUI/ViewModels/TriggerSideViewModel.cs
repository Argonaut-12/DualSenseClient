using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using DualSenseClient.Controllers.DualSense.Triggers;
using DualSenseClient.GUI.Services;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.GUI.ViewModels;

/// <summary>
/// Editor of one trigger's <see cref="TriggerEffectSettings"/>, where <c>null</c> leaves the
/// trigger unchanged. Ranges match the auto profile editor.
/// </summary>
public sealed class TriggerSideViewModel : ObservableObject
{
    /// <summary>
    /// The built-in presets by localization key. Picking one copies its values; the choice itself is not stored.
    /// </summary>
    private static readonly (string Key, TriggerEffectSettings Settings)[] Presets =
    [
        ("CustomizationPage.ProfileTriggers.Preset.Pistol",
            new TriggerEffectSettings
            {
                Mode = AutoProfileTriggerMode.Weapon,
                Start = 2,
                End = 3,
                Force = 2
            }),
        ("CustomizationPage.ProfileTriggers.Preset.HeavyTrigger",
            new TriggerEffectSettings
            {
                Mode = AutoProfileTriggerMode.Weapon,
                Start = 3,
                End = 8,
                Force = 8
            }),
        ("CustomizationPage.ProfileTriggers.Preset.MachineGun",
            new TriggerEffectSettings
            {
                Mode = AutoProfileTriggerMode.Vibration,
                Start = 3,
                Force = 6,
                Frequency = 25
            }),
        ("CustomizationPage.OutputTest.Triggers.Mode.Bow",
            new TriggerEffectSettings
            {
                Mode = AutoProfileTriggerMode.Bow,
                Start = 0,
                End = 8,
                Force = 2,
                SnapForce = 8
            }),
        ("CustomizationPage.ProfileTriggers.Preset.BrakePedal",
            new TriggerEffectSettings
            {
                Mode = AutoProfileTriggerMode.SlopeFeedback,
                Start = 0,
                End = 9,
                Force = 2,
                EndStrength = 8
            }),
        ("CustomizationPage.ProfileTriggers.Preset.GasPedal",
            new TriggerEffectSettings
            {
                Mode = AutoProfileTriggerMode.Feedback,
                Start = 0,
                Force = 2
            })
    ];

    /// <summary>
    /// Invoked after every edit.
    /// </summary>
    private readonly Action _changed;

    /// <summary>
    /// Set while the bindings are refreshed: a slider then clamps its old value to the new range
    /// and writes it back, which is not an edit.
    /// </summary>
    private bool _refreshing;

    /// <summary>
    /// Creates the editor over a stored side.
    /// </summary>
    /// <param name="title">The trigger's name.</param>
    /// <param name="settings">The stored side; edited in place.</param>
    /// <param name="changed">Invoked after every edit.</param>
    public TriggerSideViewModel(string title, TriggerEffectSettings? settings, Action changed)
    {
        Title = title;
        Settings = settings;
        _changed = changed;

        List<string> modes = [LocalizationService.GetText("AutoProfilesPage.Emulation.Unchanged")];
        foreach (AutoProfileTriggerMode mode in new[]
                 {
                     AutoProfileTriggerMode.Off, AutoProfileTriggerMode.Feedback, AutoProfileTriggerMode.Weapon, AutoProfileTriggerMode.Vibration,
                     AutoProfileTriggerMode.Bow, AutoProfileTriggerMode.Galloping, AutoProfileTriggerMode.Machine, AutoProfileTriggerMode.SlopeFeedback
                 })
        {
            modes.Add(LocalizationService.GetText($"CustomizationPage.OutputTest.Triggers.Mode.{mode}"));
        }

        ModeOptions = modes;

        List<string> presets = [LocalizationService.GetText("CustomizationPage.ProfileTriggers.Preset.Custom")];
        foreach ((string key, _) in Presets)
        {
            presets.Add(LocalizationService.GetText(key));
        }

        PresetOptions = presets;
    }

    /// <summary>
    /// The trigger's name.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// The edited side, or <c>null</c> to leave the trigger unchanged.
    /// </summary>
    public TriggerEffectSettings? Settings { get; private set; }

    /// <summary>
    /// "Leave unchanged" followed by every effect mode.
    /// </summary>
    public IReadOnlyList<string> ModeOptions { get; }

    /// <summary>
    /// "Custom" followed by the built-in presets.
    /// </summary>
    public IReadOnlyList<string> PresetOptions { get; }

    /// <summary>
    /// The effective mode; an unknown stored value acts as off.
    /// </summary>
    private AutoProfileTriggerMode Mode
    {
        get
        {
            return Settings is { } settings && Enum.IsDefined(settings.Mode) ? settings.Mode : AutoProfileTriggerMode.Off;
        }
    }

    /// <summary>
    /// Selected entry of <see cref="ModeOptions"/>.
    /// </summary>
    public int ModeIndex
    {
        get
        {
            return Settings is null ? 0 : (int)Mode + 1;
        }
        set
        {
            if (_refreshing || value < 0 || value >= ModeOptions.Count || value == ModeIndex)
            {
                return;
            }

            if (value == 0)
            {
                Settings = null;
            }
            else
            {
                Settings ??= new TriggerEffectSettings();
                Settings.Mode = (AutoProfileTriggerMode)(value - 1);
            }

            Refresh();
        }
    }

    /// <summary>
    /// Selected entry of <see cref="PresetOptions"/>: the preset producing the same effect, else "Custom".
    /// </summary>
    public int PresetIndex
    {
        get
        {
            for (int i = 0; i < Presets.Length; i++)
            {
                if (SameEffect(Settings, Presets[i].Settings))
                {
                    return i + 1;
                }
            }

            return 0;
        }
        set
        {
            if (_refreshing || value <= 0 || value > Presets.Length || value == PresetIndex)
            {
                return;
            }

            Settings = Presets[value - 1].Settings.Clone();
            Refresh();
        }
    }

    /// <summary>
    /// Start position.
    /// </summary>
    public int Start
    {
        get
        {
            return Settings?.Start ?? 0;
        }
        set
        {
            if (CanEdit(Start, ref value, 0, 9))
            {
                Settings!.Start = value;
                Edited(nameof(Start), nameof(EndMinimum));
            }
        }
    }

    /// <summary>
    /// End position.
    /// </summary>
    public int End
    {
        get
        {
            return Settings?.End ?? 8;
        }
        set
        {
            if (CanEdit(End, ref value, 0, 9))
            {
                Settings!.End = value;
                Edited(nameof(End));
            }
        }
    }

    /// <summary>
    /// Force, or start strength in slope mode.
    /// </summary>
    public int Force
    {
        get
        {
            return Settings?.Force ?? 8;
        }
        set
        {
            if (CanEdit(Force, ref value, 0, 8))
            {
                Settings!.Force = value;
                Edited(nameof(Force));
            }
        }
    }

    /// <summary>
    /// Frequency.
    /// </summary>
    public int Frequency
    {
        get
        {
            return Settings?.Frequency ?? 10;
        }
        set
        {
            if (CanEdit(Frequency, ref value, 0, 255))
            {
                Settings!.Frequency = value;
                Edited(nameof(Frequency));
            }
        }
    }

    /// <summary>
    /// Bow snap force.
    /// </summary>
    public int SnapForce
    {
        get
        {
            return Settings?.SnapForce ?? 8;
        }
        set
        {
            if (CanEdit(SnapForce, ref value, 0, 8))
            {
                Settings!.SnapForce = value;
                Edited(nameof(SnapForce));
            }
        }
    }

    /// <summary>
    /// Galloping first foot.
    /// </summary>
    public int FirstFoot
    {
        get
        {
            return Settings?.FirstFoot ?? 0;
        }
        set
        {
            if (CanEdit(FirstFoot, ref value, 0, 6))
            {
                Settings!.FirstFoot = value;
                Edited(nameof(FirstFoot), nameof(SecondFootMinimum));
            }
        }
    }

    /// <summary>
    /// Galloping second foot.
    /// </summary>
    public int SecondFoot
    {
        get
        {
            return Settings?.SecondFoot ?? 1;
        }
        set
        {
            if (CanEdit(SecondFoot, ref value, 0, 7))
            {
                Settings!.SecondFoot = value;
                Edited(nameof(SecondFoot));
            }
        }
    }

    /// <summary>
    /// Machine second amplitude.
    /// </summary>
    public int AmplitudeB
    {
        get
        {
            return Settings?.AmplitudeB ?? 4;
        }
        set
        {
            if (CanEdit(AmplitudeB, ref value, 0, 7))
            {
                Settings!.AmplitudeB = value;
                Edited(nameof(AmplitudeB));
            }
        }
    }

    /// <summary>
    /// Machine period.
    /// </summary>
    public int Period
    {
        get
        {
            return Settings?.Period ?? 5;
        }
        set
        {
            if (CanEdit(Period, ref value, 0, 255))
            {
                Settings!.Period = value;
                Edited(nameof(Period));
            }
        }
    }

    /// <summary>
    /// Slope end strength.
    /// </summary>
    public int EndStrength
    {
        get
        {
            return Settings?.EndStrength ?? 8;
        }
        set
        {
            if (CanEdit(EndStrength, ref value, 0, 8))
            {
                Settings!.EndStrength = value;
                Edited(nameof(EndStrength));
            }
        }
    }

    /// <summary>
    /// Lowest start position of the mode.
    /// </summary>
    public int StartMinimum
    {
        get
        {
            return Mode == AutoProfileTriggerMode.Weapon ? 2 : 0;
        }
    }

    /// <summary>
    /// Highest start position of the mode.
    /// </summary>
    public int StartMaximum
    {
        get
        {
            return Mode switch
            {
                AutoProfileTriggerMode.Feedback or AutoProfileTriggerMode.Vibration => 9,
                AutoProfileTriggerMode.Weapon or AutoProfileTriggerMode.Bow => 7,
                _ => 8
            };
        }
    }

    /// <summary>
    /// Lowest end position.
    /// </summary>
    public int EndMinimum
    {
        get
        {
            return Math.Min(Start + 1, EndMaximum);
        }
    }

    /// <summary>
    /// Highest end position of the mode.
    /// </summary>
    public int EndMaximum
    {
        get
        {
            return Mode is AutoProfileTriggerMode.Weapon or AutoProfileTriggerMode.Bow ? 8 : 9;
        }
    }

    /// <summary>
    /// Highest force of the mode.
    /// </summary>
    public int ForceMaximum
    {
        get
        {
            return Mode == AutoProfileTriggerMode.Machine ? 7 : 8;
        }
    }

    /// <summary>
    /// Lowest second foot position.
    /// </summary>
    public int SecondFootMinimum
    {
        get
        {
            return Math.Min(FirstFoot + 1, 7);
        }
    }

    /// <summary>
    /// Whether the mode has parameters.
    /// </summary>
    public bool StartVisible
    {
        get
        {
            return Mode != AutoProfileTriggerMode.Off;
        }
    }

    /// <summary>
    /// Whether the mode has an end position.
    /// </summary>
    public bool EndVisible
    {
        get
        {
            return Mode is AutoProfileTriggerMode.Weapon
                or AutoProfileTriggerMode.Bow
                or AutoProfileTriggerMode.Galloping
                or AutoProfileTriggerMode.Machine
                or AutoProfileTriggerMode.SlopeFeedback;
        }
    }

    /// <summary>
    /// Whether the mode has a force.
    /// </summary>
    public bool ForceVisible
    {
        get
        {
            return Mode is AutoProfileTriggerMode.Feedback
                or AutoProfileTriggerMode.Weapon
                or AutoProfileTriggerMode.Vibration
                or AutoProfileTriggerMode.Bow
                or AutoProfileTriggerMode.Machine
                or AutoProfileTriggerMode.SlopeFeedback;
        }
    }

    /// <summary>
    /// Whether the mode has a frequency.
    /// </summary>
    public bool FrequencyVisible
    {
        get
        {
            return Mode is AutoProfileTriggerMode.Vibration
                or AutoProfileTriggerMode.Galloping
                or AutoProfileTriggerMode.Machine;
        }
    }

    /// <summary>
    /// Whether the mode has a snap force.
    /// </summary>
    public bool SnapForceVisible
    {
        get
        {
            return Mode == AutoProfileTriggerMode.Bow;
        }
    }

    /// <summary>
    /// Whether the mode has feet positions.
    /// </summary>
    public bool FootVisible
    {
        get
        {
            return Mode == AutoProfileTriggerMode.Galloping;
        }
    }

    /// <summary>
    /// Whether the mode has a second amplitude and a period.
    /// </summary>
    public bool MachineVisible
    {
        get
        {
            return Mode == AutoProfileTriggerMode.Machine;
        }
    }

    /// <summary>
    /// Whether the mode has an end strength.
    /// </summary>
    public bool EndStrengthVisible
    {
        get
        {
            return Mode == AutoProfileTriggerMode.SlopeFeedback;
        }
    }

    /// <summary>
    /// Whether two settings produce the same effect; parameters the mode ignores do not count.
    /// </summary>
    private static bool SameEffect(TriggerEffectSettings? settings, TriggerEffectSettings preset)
    {
        if (settings?.Mode != preset.Mode)
        {
            return false;
        }

        byte[] first = new byte[11];
        byte[] second = new byte[11];
        TriggerEffectBuilder.FromSettings(settings)?.CopyTo(first, 0);
        TriggerEffectBuilder.FromSettings(preset)?.CopyTo(second, 0);
        return first.AsSpan().SequenceEqual(second);
    }

    /// <summary>
    /// Clamps a slider value and reports whether it is a real edit.
    /// </summary>
    private bool CanEdit(int current, ref int value, int minimum, int maximum)
    {
        value = Math.Clamp(value, minimum, maximum);
        return !_refreshing && Settings is not null && value != current;
    }

    /// <summary>
    /// Publishes a slider edit.
    /// </summary>
    private void Edited(params string[] properties)
    {
        foreach (string property in properties)
        {
            OnPropertyChanged(property);
        }

        OnPropertyChanged(nameof(PresetIndex));
        _changed();
    }

    /// <summary>
    /// Republishes everything after the mode or preset changed. Ranges go before the values.
    /// </summary>
    private void Refresh()
    {
        _refreshing = true;
        try
        {
            foreach (string property in new[]
                     {
                         nameof(StartMinimum), nameof(StartMaximum), nameof(EndMinimum), nameof(EndMaximum), nameof(ForceMaximum), nameof(SecondFootMinimum),
                         nameof(StartVisible), nameof(EndVisible), nameof(ForceVisible), nameof(FrequencyVisible), nameof(SnapForceVisible),
                         nameof(FootVisible), nameof(MachineVisible), nameof(EndStrengthVisible), nameof(Start), nameof(End), nameof(Force), nameof(Frequency),
                         nameof(SnapForce), nameof(FirstFoot), nameof(SecondFoot), nameof(AmplitudeB), nameof(Period), nameof(EndStrength), nameof(ModeIndex),
                         nameof(PresetIndex)
                     })
            {
                OnPropertyChanged(property);
            }
        }
        finally
        {
            _refreshing = false;
        }

        _changed();
    }
}