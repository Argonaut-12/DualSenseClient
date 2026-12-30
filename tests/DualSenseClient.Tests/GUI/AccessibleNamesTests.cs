using System.Xml;
using System.Xml.Linq;
using DualSenseClient.GUI.Models.Items;
using DualSenseClient.GUI.ViewModels;
using DualSenseClient.GUI.ViewModels.Dialogs;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.GUI;

/// <summary>
/// Every interactive control in the views needs something a screen reader can announce.
/// </summary>
[TestFixture]
public sealed class AccessibleNamesTests
{
    // Announced by their own text when they have some.
    private static readonly string[] Buttons =
    [
        "Button", "RepeatButton", "ToggleButton", "RadioButton", "CheckBox", "SplitButton", "FASplitButton",
        "DropDownButton", "FADropDownButton", "HyperlinkButton", "FAHyperlinkButton", "ToggleSwitch", "FANavigationViewItem",
        "MenuItem", "TabItem"
    ];

    // Their content is a value, not a label.
    private static readonly string[] Inputs =
    [
        "ComboBox", "FAComboBox", "NumericUpDown", "FANumberBox", "TextBox", "AutoCompleteBox", "Slider", "SliderInput",
        "ColorView", "ColorPicker", "ListBox"
    ];

    private static string ViewsRoot()
    {
        DirectoryInfo? directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DualSenseClient.sln")))
        {
            directory = directory.Parent;
        }

        Assert.That(directory, Is.Not.Null, "the repository root");
        return Path.Combine(directory!.FullName, "source", "DualSenseClient.GUI");
    }

    private static bool HasValue(XElement element, string attribute) => !string.IsNullOrWhiteSpace(element.Attribute(attribute)?.Value);

    private static bool IsNamed(XElement element)
    {
        string type = element.Name.LocalName;
        if (HasValue(element, "AutomationProperties.Name") || HasValue(element, "Header")
                                                           || element.Elements().Any(c => c.Name.LocalName == "AutomationProperties.Name"))
        {
            return true;
        }

        if (!Buttons.Contains(type))
        {
            return false;
        }

        return HasValue(element, "Content")
               || element.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value))
               || element.Descendants().Any(d => d.Name.LocalName == "TextBlock" && HasValue(d, "Text"));
    }

    // Without a ToString of its own, a list item is announced by its type name.
    [TestCase(typeof(ControllerItem))]
    [TestCase(typeof(ProfileEditorItem))]
    [TestCase(typeof(LightbarPaletteItem))]
    [TestCase(typeof(SpecialActionItem))]
    [TestCase(typeof(BatteryLevelItem))]
    [TestCase(typeof(AssignedProfileOption))]
    [TestCase(typeof(DongleVolumeChoice))]
    [TestCase(typeof(AutoProfileRule))]
    [TestCase(typeof(LanguageItem))]
    [TestCase(typeof(ThemeDisplayItem))]
    [TestCase(typeof(TriggerEffectModeItem))]
    [TestCase(typeof(VibrationModeItem))]
    [TestCase(typeof(HapticPatternOption))]
    public void ComboBoxItems_DescribeThemselves(Type item) => Assert.That(item.GetMethod(nameof(ToString), Type.EmptyTypes)!.DeclaringType, Is.EqualTo(item));

    [Test]
    public void RecordItem_IsAnnouncedByItsLabel() => Assert.That(new DongleVolumeChoice(null!, "RPI-RP2 (E:)").ToString(), Is.EqualTo("RPI-RP2 (E:)"));

    [Test]
    public void EveryInteractiveControl_HasAName()
    {
        string root = ViewsRoot();
        List<string> unnamed = [];
        int checkedControls = 0;
        foreach (string file in Directory.EnumerateFiles(root, "*.axaml", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, file);
            if (relative.StartsWith("bin", StringComparison.Ordinal) || relative.StartsWith("obj", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (XElement element in XDocument.Load(file, LoadOptions.SetLineInfo).Descendants())
            {
                if (!Buttons.Contains(element.Name.LocalName) && !Inputs.Contains(element.Name.LocalName))
                {
                    continue;
                }

                checkedControls++;
                if (!IsNamed(element))
                {
                    unnamed.Add($"{relative}:{((IXmlLineInfo)element).LineNumber} {element.Name.LocalName}");
                }
            }
        }

        Assert.That(checkedControls, Is.GreaterThan(100), "the scan found the views");
        Assert.That(unnamed, Is.Empty, string.Join(Environment.NewLine, unnamed));
    }
}