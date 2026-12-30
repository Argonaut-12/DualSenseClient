using System.Collections.Generic;
using System.Linq;
using DualSenseClient.GUI.Services;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.GUI.ViewModels;

/// <summary>
/// The built-in lightbar presets. A preset only stands for the settings that matter in its mode,
/// so picking one leaves everything else in the profile alone.
/// </summary>
internal static class LightbarPresets
{
    /// <summary>
    /// The presets with their localization keys. No preset flashes: the slowest-safe effects only.
    /// </summary>
    public static IReadOnlyList<(string Key, LightbarSettings Settings)> All { get; } =
    [
        ("CustomizationPage.Lightbar.Preset.PlayStationBlue", Single(0, 0, 255, 100)),
        ("CustomizationPage.Lightbar.Preset.Night", Single(255, 90, 20, 15)),
        ("CustomizationPage.Lightbar.Preset.Ocean", Breathing(0, 110, 255, 25, 15)),
        ("CustomizationPage.Lightbar.Preset.Ember", Breathing(255, 60, 0, 30, 20)),
        ("CustomizationPage.Lightbar.Preset.Rainbow", new LightbarSettings
        {
            Mode = LightbarMode.MultiColor,
            Speed = 40
        }),
        // Two colors at speed 60 crossfade over 4.6 seconds each.
        ("CustomizationPage.Lightbar.Preset.Police", new LightbarSettings
        {
            Mode = LightbarMode.MultiColor,
            Speed = 60,
            Colors =
            [
                new LightbarColorSetting
                {
                    Red = 255
                },
                new LightbarColorSetting
                {
                    Blue = 255
                }
            ]
        }),
        ("CustomizationPage.Lightbar.Preset.Battery", new LightbarSettings
        {
            Mode = LightbarMode.Battery
        }),
        ("CustomizationPage.Lightbar.Preset.Music", new LightbarSettings
        {
            Mode = LightbarMode.AudioReactive,
            AudioSensitivity = 60
        }),
        ("CustomizationPage.Lightbar.Preset.Off", Single(0, 0, 0, 100))
    ];

    /// <summary>
    /// "Custom" followed by the preset names, in <see cref="All"/> order.
    /// </summary>
    /// <returns>The localized names.</returns>
    public static IReadOnlyList<string> Names()
    {
        List<string> names = [LocalizationService.GetText("CustomizationPage.Lightbar.Preset.Custom")];
        names.AddRange(All.Select(p => LocalizationService.GetText(p.Key)));
        return names;
    }

    /// <summary>
    /// Finds the preset that looks the same as the given settings.
    /// </summary>
    /// <param name="settings">The current settings.</param>
    /// <returns>The index into <see cref="Names"/>: 0 for "Custom".</returns>
    public static int IndexOf(LightbarSettings settings)
    {
        for (int i = 0; i < All.Count; i++)
        {
            if (Matches(settings, All[i].Settings))
            {
                return i + 1;
            }
        }

        return 0;
    }

    /// <summary>
    /// Compares only the settings the preset's mode reads.
    /// </summary>
    private static bool Matches(LightbarSettings current, LightbarSettings preset)
    {
        if (current.Mode != preset.Mode || current.Brightness != preset.Brightness)
        {
            return false;
        }

        switch (preset.Mode)
        {
            case LightbarMode.SingleColor:
                return SameColor(current.Red, current.Green, current.Blue, preset.Red, preset.Green, preset.Blue);
            case LightbarMode.Breathing:
                return SameColor(current.Red, current.Green, current.Blue, preset.Red, preset.Green, preset.Blue)
                       && !current.RandomColor
                       && current.Speed == preset.Speed
                       && current.BreathMin == preset.BreathMin
                       && current.BreathMax == preset.BreathMax;
            case LightbarMode.MultiColor:
                return !current.RandomColor
                       && current.Speed == preset.Speed
                       && current.Colors.Count == preset.Colors.Count
                       && current.Colors.Zip(preset.Colors).All(pair => SameColor(pair.First, pair.Second));
            case LightbarMode.Battery:
                return current.BatteryChargingAnimation == preset.BatteryChargingAnimation
                       && current.Speed == preset.Speed
                       && current.BatteryPlayerLeds == preset.BatteryPlayerLeds
                       && current.BatteryLevelPlayerLeds == preset.BatteryLevelPlayerLeds;
            case LightbarMode.AudioReactive:
                return SameColor(current.AudioLowColor, preset.AudioLowColor)
                       && SameColor(current.AudioMidColor, preset.AudioMidColor)
                       && SameColor(current.AudioHighColor, preset.AudioHighColor)
                       && current.AudioSensitivity == preset.AudioSensitivity
                       && current.AudioPlayerLeds == preset.AudioPlayerLeds;
            default:
                return false;
        }
    }

    private static bool SameColor(LightbarColorSetting first, LightbarColorSetting second) =>
        SameColor(first.Red, first.Green, first.Blue, second.Red, second.Green, second.Blue);

    private static bool SameColor(byte red, byte green, byte blue, byte otherRed, byte otherGreen, byte otherBlue) =>
        red == otherRed && green == otherGreen && blue == otherBlue;

    private static LightbarSettings Single(byte red, byte green, byte blue, int brightness)
    {
        return new LightbarSettings
        {
            Red = red,
            Green = green,
            Blue = blue,
            Brightness = brightness
        };
    }

    private static LightbarSettings Breathing(byte red, byte green, byte blue, int speed, int minimum)
    {
        return new LightbarSettings
        {
            Mode = LightbarMode.Breathing,
            Red = red,
            Green = green,
            Blue = blue,
            Speed = speed,
            BreathMin = minimum
        };
    }
}