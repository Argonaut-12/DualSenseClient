using Avalonia.Controls;

namespace DualSenseClient.GUI.Controls;

/// <summary>
/// Deadzone and sensitivity sliders of one stick; the data context is a
/// <see cref="ViewModels.StickSideViewModel"/>.
/// </summary>
public partial class StickSideEditor : UserControl
{
    /// <summary>
    /// Creates the editor.
    /// </summary>
    public StickSideEditor()
    {
        InitializeComponent();
    }
}