using DualSenseClient.GUI.Models.Items;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.GUI.Models.Items;

/// <summary>
/// The gyro aiming group of the profile editor.
/// </summary>
[TestFixture]
public sealed class ProfileEditorItemGyroTests
{
    private string _tempDir = null!;

    private ProfileService _profiles = null!;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ProfileEditorGyro_{Guid.NewGuid():N}");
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
    public void Edits_ReachTheProfile()
    {
        Profile profile = _profiles.CreateProfile("P");
        using ProfileEditorItem item = new ProfileEditorItem(profile, _profiles);
        Assert.That(item.IsGyroEnabled, Is.False);

        item.GyroModeIndex = 1;
        item.GyroSensitivity = 70;
        item.GyroGameDeadzone = 8;
        item.GyroInvertX = true;
        item.GyroInvertY = true;

        Assert.That(item.IsGyroEnabled, Is.True);
        Assert.That(profile.Gyro.Mode, Is.EqualTo(GyroAimingMode.WhileL2));
        Assert.That(profile.Gyro.Sensitivity, Is.EqualTo(70));
        Assert.That(profile.Gyro.GameDeadzone, Is.EqualTo(8));
        Assert.That(profile.Gyro.InvertX && profile.Gyro.InvertY, Is.True);
    }
}