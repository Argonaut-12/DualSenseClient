using DualSenseClient.GUI.Models.Items;
using DualSenseClient.GUI.ViewModels;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.GUI.Models.Items;

/// <summary>
/// The adaptive trigger part of the profile editor.
/// </summary>
[TestFixture]
public sealed class ProfileEditorItemTriggerTests
{
    private string _tempDir = null!;

    private ProfileService _profiles = null!;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ProfileEditorTriggers_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _profiles = new ProfileService(profilesPath: Path.Combine(_tempDir, "profiles.json"));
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

    [Test]
    public void Preset_FillsTheSide_AndPersists()
    {
        Profile profile = _profiles.CreateProfile("P");
        using ProfileEditorItem item = new ProfileEditorItem(profile, _profiles);
        int changes = 0;
        item.ProfileChanged += (_, _) => changes++;

        item.LeftTrigger.PresetIndex = 1;

        Assert.Multiple(() =>
        {
            Assert.That(profile.Triggers.Left?.Mode, Is.EqualTo(AutoProfileTriggerMode.Weapon));
            Assert.That(profile.Triggers.Left?.Start, Is.EqualTo(2));
            Assert.That(profile.Triggers.Left?.End, Is.EqualTo(3));
            Assert.That(profile.Triggers.Left?.Force, Is.EqualTo(2));
            Assert.That(profile.Triggers.Right, Is.Null);
            Assert.That(item.LeftTrigger.PresetIndex, Is.EqualTo(1));
            Assert.That(item.LeftTrigger.ModeIndex, Is.EqualTo(3));
            Assert.That(changes, Is.Positive, "reaches the controller");
        });
    }

    [TestCase(1, AutoProfileTriggerMode.Weapon)]
    [TestCase(2, AutoProfileTriggerMode.Weapon)]
    [TestCase(3, AutoProfileTriggerMode.Vibration)]
    [TestCase(4, AutoProfileTriggerMode.Bow)]
    [TestCase(5, AutoProfileTriggerMode.SlopeFeedback)]
    [TestCase(6, AutoProfileTriggerMode.Feedback)]
    public void EveryPreset_IsRecognisedAfterFilling(int preset, AutoProfileTriggerMode mode)
    {
        TriggerSideViewModel side = new TriggerSideViewModel("L2", null, () => { });

        side.PresetIndex = preset;

        Assert.That(side.Settings?.Mode, Is.EqualTo(mode));
        Assert.That(side.PresetIndex, Is.EqualTo(preset));
    }

    [Test]
    public void EditingAPresetValue_ShowsCustom_AndOverrideSwitchPersists()
    {
        Profile profile = _profiles.CreateProfile("P");
        using ProfileEditorItem item = new ProfileEditorItem(profile, _profiles);
        item.RightTrigger.PresetIndex = 2;

        item.RightTrigger.Force = 3;
        item.OverrideGameTriggers = true;

        Assert.Multiple(() =>
        {
            Assert.That(item.RightTrigger.PresetIndex, Is.Zero);
            Assert.That(profile.Triggers.Right?.Force, Is.EqualTo(3));
            Assert.That(profile.Triggers.OverrideGame, Is.True);
        });
    }

    [Test]
    public void LeaveUnchanged_StoresNull_AndOffIsExplicit()
    {
        Profile profile = _profiles.CreateProfile("P");
        using ProfileEditorItem item = new ProfileEditorItem(profile, _profiles);

        item.LeftTrigger.ModeIndex = 1;
        Assert.That(profile.Triggers.Left?.Mode, Is.EqualTo(AutoProfileTriggerMode.Off));

        item.LeftTrigger.ModeIndex = 0;
        Assert.That(profile.Triggers.Left, Is.Null);
    }

    [Test]
    public void Ranges_FollowTheMode_AndValuesAreClamped()
    {
        TriggerSideViewModel side = new TriggerSideViewModel("L2", null, () => { });
        side.ModeIndex = 1 + (int)AutoProfileTriggerMode.Weapon;
        side.Start = 4;
        side.End = 100;

        Assert.Multiple(() =>
        {
            Assert.That((side.StartMinimum, side.StartMaximum), Is.EqualTo((2, 7)));
            Assert.That((side.EndMinimum, side.EndMaximum), Is.EqualTo((5, 8)));
            Assert.That(side.End, Is.EqualTo(9), "the stored range, as in the auto profile editor");
            Assert.That(side.ForceMaximum, Is.EqualTo(8));
            Assert.That(side.EndVisible, Is.True);
            Assert.That(side.SnapForceVisible, Is.False);
        });
    }

    [Test]
    public void UnknownStoredMode_ShowsAsOff()
    {
        TriggerSideViewModel side = new TriggerSideViewModel("L2", new TriggerEffectSettings
        {
            Mode = (AutoProfileTriggerMode)99
        }, () => { });

        Assert.That(side.ModeIndex, Is.EqualTo(1));
    }
}