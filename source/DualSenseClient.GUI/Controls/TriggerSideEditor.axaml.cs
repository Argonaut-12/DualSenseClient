using Avalonia.Controls;

namespace DualSenseClient.GUI.Controls;

/// <summary>
/// Preset, mode and sliders of one trigger; the data context is a
/// <see cref="ViewModels.TriggerSideViewModel"/>.
/// </summary>
public partial class TriggerSideEditor : UserControl
{
    /// <summary>
    /// Creates the editor.
    /// </summary>
    public TriggerSideEditor()
    {
        InitializeComponent();
    }
}