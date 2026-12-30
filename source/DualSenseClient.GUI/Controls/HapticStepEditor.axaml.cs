using Avalonia.Controls;

namespace DualSenseClient.GUI.Controls;

/// <summary>
/// The sliders of one haptic step; the data context is a <see cref="ViewModels.HapticStepViewModel"/>.
/// </summary>
public partial class HapticStepEditor : UserControl
{
    /// <summary>
    /// Creates the editor.
    /// </summary>
    public HapticStepEditor()
    {
        InitializeComponent();
    }
}