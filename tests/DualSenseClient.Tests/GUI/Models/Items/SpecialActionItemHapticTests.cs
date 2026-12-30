using DualSenseClient.GUI.Models.Items;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.GUI.Models.Items;

[TestFixture]
public sealed class SpecialActionItemHapticTests
{
    private string _tempDir = null!;

    private SpecialActionService _actions = null!;

    private HapticPatternService _patterns = null!;

    private HapticPattern _first = null!;

    private HapticPattern _second = null!;

    private SpecialActionEffect _effect = null!;

    private SpecialAction _action = null!;

    private int _saves;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"HapticPicker_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _actions = new SpecialActionService(actionsPath: Path.Combine(_tempDir, "special_actions.json"));
        _patterns = new HapticPatternService(Path.Combine(_tempDir, "haptic_patterns.json"));
        _first = new HapticPattern
        {
            Id = Guid.NewGuid(),
            Name = "First",
            Steps =
            {
                new HapticStep()
            }
        };
        _second = new HapticPattern
        {
            Id = Guid.NewGuid(),
            Name = "Second",
            Steps =
            {
                new HapticStep()
            }
        };
        _patterns.Put(_first);
        _patterns.Put(_second);

        _action = _actions.CreateAction("Action", null);
        _effect = new SpecialActionEffect
        {
            Type = SpecialActionTypes.PlayHaptics
        };
        _effect.Haptics.Pattern = _second.Id;
        _action.Effects.Add(_effect);
        _saves = 0;
        _actions.SpecialActionsChanged += (_, _) => _saves++;
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            Directory.Delete(_tempDir, true);
        }
        catch (IOException)
        {
            // cleanup best-effort
        }
    }

    private SpecialActionItem Item()
    {
        SpecialActionItem item = new SpecialActionItem(_action, _actions, null, patterns: _patterns);
        item.RefreshHapticPatterns();
        return item;
    }

    private static string? Selected(SpecialActionItem item) =>
        item.SelectedHapticPatternIndex < 0 ? null : item.HapticPatternOptions[item.SelectedHapticPatternIndex].Name;

    [Test]
    public void Picker_SelectsById_AndSurvivesARename()
    {
        using SpecialActionItem item = Item();
        Assert.That(Selected(item), Is.EqualTo("Second"));

        _second.Name = "Renamed";
        _patterns.Put(_second);
        item.RefreshHapticPatterns();

        Assert.That(Selected(item), Is.EqualTo("Renamed"));
    }

    [Test]
    public void Picker_DeletedPattern_ShowsNoneAndKeepsTheStoredId()
    {
        using SpecialActionItem item = Item();

        _patterns.Delete(_second.Id);
        item.RefreshHapticPatterns();
        item.SelectedHapticPatternIndex = -1;

        Assert.Multiple(() =>
        {
            Assert.That(item.SelectedHapticPatternIndex, Is.EqualTo(-1));
            Assert.That(_effect.Haptics.Pattern, Is.EqualTo(_second.Id));
        });
    }

    [Test]
    public void Picker_Rebuild_WritesNothing()
    {
        SpecialActionItem item = Item();

        item.RefreshHapticPatterns();
        item.SelectedHapticPatternIndex = -1;
        item.SelectedHapticPatternIndex = item.HapticPatternOptions.ToList().FindIndex(option => option.Id == _second.Id);
        // Dispose flushes a pending debounced save, so any change would show up here.
        item.Dispose();

        Assert.That(_saves, Is.Zero);
    }
}