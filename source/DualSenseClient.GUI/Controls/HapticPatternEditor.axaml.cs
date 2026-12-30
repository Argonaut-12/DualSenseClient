using Avalonia.Controls;
using Avalonia.Controls.Templates;
using DualSenseClient.GUI.ViewModels;

namespace DualSenseClient.GUI.Controls;

/// <summary>
/// The editor of one haptic pattern; the data context is a
/// <see cref="HapticPatternEditorViewModel"/>.
/// </summary>
public partial class HapticPatternEditor : UserControl
{
    /// <summary>
    /// Creates the editor.
    /// </summary>
    public HapticPatternEditor()
    {
        InitializeComponent();

        // Not recycled: a reused slider could clamp and write one step's value into another.
        StepList.ItemTemplate = new FuncDataTemplate<HapticStepViewModel>((_, _) => new HapticStepEditor(), false);
    }
}