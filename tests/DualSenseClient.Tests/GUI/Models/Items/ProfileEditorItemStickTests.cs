using DualSenseClient.GUI.Models.Items;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.GUI.Models.Items;

/// <summary>
/// The stick part of the profile editor.
/// </summary>
[TestFixture]
public sealed class ProfileEditorItemStickTests
{
    [Test]
    public void SwitchingEditors_KeepsEachProfilesValues()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"ProfileEditorSticks_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            ProfileService profiles = new ProfileService(profilesPath: Path.Combine(directory, "profiles.json"));
            Profile first = profiles.CreateProfile("A");
            Profile second = profiles.CreateProfile("B");
            using (ProfileEditorItem item = new ProfileEditorItem(first, profiles))
            {
                int changes = 0;
                item.ProfileChanged += (_, _) => changes++;
                item.LeftStick.Deadzone = 15;
                item.RightStick.Sensitivity = -200;
                Assert.That(changes, Is.EqualTo(2), "reaches the controller");
            }

            using ProfileEditorItem other = new ProfileEditorItem(second, profiles);
            using ProfileEditorItem again = new ProfileEditorItem(first, profiles);

            Assert.Multiple(() =>
            {
                Assert.That(other.LeftStick.Deadzone, Is.Zero);
                Assert.That(again.LeftStick.Deadzone, Is.EqualTo(15));
                Assert.That(again.RightStick.Sensitivity, Is.EqualTo(-100));
            });
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}