using Avalonia.Media;
using DualSenseClient.GUI.Models.Items;
using DualSenseClient.GUI.ViewModels;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.GUI.Models.Items;

/// <summary>
/// The lightbar presets of the profile editor.
/// </summary>
[TestFixture]
public sealed class ProfileEditorItemLightbarPresetTests
{
    private string _tempDir = null!;

    private ProfileService _profiles = null!;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ProfileEditorPresets_{Guid.NewGuid():N}");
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
    public void EveryPreset_MatchesItsOwnIndex_AndReportsOneChange()
    {
        using ProfileEditorItem item = new ProfileEditorItem(_profiles.CreateProfile("P"), _profiles);
        int changes = 0;
        item.ProfileChanged += (_, _) => changes++;

        // Start from Night so that every pick, including the first, is a change.
        item.LightbarPresetIndex = 2;
        for (int i = 1; i <= LightbarPresets.All.Count; i++)
        {
            changes = 0;
            item.LightbarPresetIndex = i;

            Assert.That(item.LightbarPresetIndex, Is.EqualTo(i), LightbarPresets.All[i - 1].Key);
            Assert.That(changes, Is.EqualTo(1), LightbarPresets.All[i - 1].Key);
            Assert.That((int)item.Profile.Lightbar.Mode, Is.EqualTo(item.LightbarModeIndex));
        }
    }

    [Test]
    public void Preset_LeavesTheRestOfTheProfileAlone()
    {
        Profile profile = _profiles.CreateProfile("P");
        profile.MicLed.Mode = 1;
        profile.PlayerLeds.Mask = 0x15;
        profile.OverrideVirtualLights = true;
        profile.Triggers.Left = new TriggerEffectSettings();
        using ProfileEditorItem item = new ProfileEditorItem(profile, _profiles);
        TriggerEffectSettings trigger = profile.Triggers.Left;

        for (int i = 1; i <= LightbarPresets.All.Count; i++)
        {
            item.LightbarPresetIndex = i;
        }

        Assert.Multiple(() =>
        {
            Assert.That(profile.Name, Is.EqualTo("P"));
            Assert.That(profile.MicLed.Mode, Is.EqualTo(1));
            Assert.That(profile.PlayerLeds.Mask, Is.EqualTo(0x15));
            Assert.That(profile.OverrideVirtualLights, Is.True);
            Assert.That(profile.Triggers.Left, Is.SameAs(trigger));
            Assert.That(profile.Triggers.Right, Is.Null);
        });
    }

    [Test]
    public void SingleColorPreset_KeepsTheUsersPalette()
    {
        using ProfileEditorItem item = new ProfileEditorItem(_profiles.CreateProfile("P"), _profiles);
        item.Palette[0].Color = Colors.White;

        item.LightbarPresetIndex = 1;

        Assert.That(item.Profile.Lightbar.Colors[0].Green, Is.EqualTo(255));
    }

    [Test]
    public void ManualEdit_GoesToCustom_AndAnIrrelevantOneDoesNot()
    {
        using ProfileEditorItem item = new ProfileEditorItem(_profiles.CreateProfile("P"), _profiles);
        item.LightbarPresetIndex = 1;

        item.LightbarSpeed = 7;
        Assert.That(item.LightbarPresetIndex, Is.EqualTo(1), "a single color has no speed");

        List<string?> raised = [];
        item.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        item.LedGreen = 9;

        Assert.That(item.LightbarPresetIndex, Is.Zero);
        Assert.That(raised, Does.Contain(nameof(ProfileEditorItem.LightbarPresetIndex)));
    }

    [Test]
    public void EditingThePaletteAfterRainbow_DoesNotAlterThePreset()
    {
        using ProfileEditorItem item = new ProfileEditorItem(_profiles.CreateProfile("P"), _profiles);
        const int rainbow = 5;
        item.LightbarPresetIndex = rainbow;

        item.Palette[0].Color = Colors.White;

        Assert.That(item.LightbarPresetIndex, Is.Zero);
        Assert.That(LightbarPresets.All[rainbow - 1].Settings.Colors[0].Green, Is.EqualTo(40));
        item.LightbarPresetIndex = rainbow;
        Assert.That(item.Palette[0].Color, Is.EqualTo(Color.FromRgb(255, 40, 40)));
    }

    [Test]
    public void NoTwoPresets_MatchEachOther()
    {
        for (int i = 0; i < LightbarPresets.All.Count; i++)
        {
            Assert.That(LightbarPresets.IndexOf(LightbarPresets.All[i].Settings), Is.EqualTo(i + 1),
                LightbarPresets.All[i].Key);
        }
    }
}