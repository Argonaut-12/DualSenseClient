using CommunityToolkit.Mvvm.ComponentModel;
using DualSenseClient.GUI.Services;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.GUI.ViewModels;

/// <summary>
/// One entry of a haptic pattern picker.
/// </summary>
public sealed partial class HapticPatternOption : ObservableObject
{
    /// <summary>
    /// The displayed name.
    /// </summary>
    [ObservableProperty] private string _name;

    /// <summary>
    /// Creates the entry of a pattern.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    public HapticPatternOption(HapticPattern pattern)
    {
        Id = pattern.Id;
        _name = DisplayName(pattern);
    }

    /// <summary>
    /// The pattern's identifier.
    /// </summary>
    public System.Guid Id { get; }

    /// <summary>
    /// A built-in pattern's localized name, or the user's.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    public static string DisplayName(HapticPattern pattern) =>
        HapticPatternService.IsBuiltIn(pattern.Id) ? LocalizationService.GetText(pattern.Name) : pattern.Name;

    /// <inheritdoc/>
    public override string ToString() => Name;
}