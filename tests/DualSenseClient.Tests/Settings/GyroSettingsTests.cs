using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.Settings;

[TestFixture]
public sealed class GyroSettingsTests
{
    private string _tempDir = null!;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"GyroSettings_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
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

    private ProfileService Profiles(string? json = null)
    {
        string path = Path.Combine(_tempDir, "profiles.json");
        if (json is not null)
        {
            File.WriteAllText(path, json);
        }

        return new ProfileService(profilesPath: path);
    }

    private static Profile Aiming() => new Profile
    {
        Name = "Aim",
        Gyro = new GyroSettings
        {
            Mode = GyroAimingMode.WhileTouchpad,
            Sensitivity = 80,
            InvertX = true,
            InvertY = true,
            GameDeadzone = 5
        }
    };

    private static void AssertAiming(GyroSettings gyro)
    {
        Assert.That(gyro.Mode, Is.EqualTo(GyroAimingMode.WhileTouchpad));
        Assert.That(gyro.Sensitivity, Is.EqualTo(80));
        Assert.That(gyro.InvertX, Is.True);
        Assert.That(gyro.InvertY, Is.True);
        Assert.That(gyro.GameDeadzone, Is.EqualTo(5));
    }

    private static void AssertDefaults(GyroSettings gyro)
    {
        Assert.That(gyro.Mode, Is.EqualTo(GyroAimingMode.Off));
        Assert.That(gyro.Sensitivity, Is.EqualTo(50));
        Assert.That(gyro.InvertX, Is.False);
        Assert.That(gyro.InvertY, Is.False);
        Assert.That(gyro.GameDeadzone, Is.EqualTo(15));
    }

    [TestCase("")]
    [TestCase(", \"gyro\": null")]
    [TestCase(", \"gyro\": 5")]
    [TestCase(", \"gyro\": \"always\"")]
    [TestCase(", \"gyro\": { \"mode\": \"sideways\", \"sensitivity\": \"x\", \"invert_x\": 1, \"game_deadzone\": [] }")]
    public void Load_MissingOrMalformed_IsDefaultAndKeepsTheProfile(string gyro)
    {
        ProfileService service = Profiles($$"""{ "profiles": [ { "name": "Old"{{gyro}} }, { "name": "Other" } ] }""");

        Assert.That(service.Settings.Profiles.Select(p => p.Name), Is.SupersetOf(new[]
        {
            "Old", "Other"
        }));
        AssertDefaults(service.Settings.Profiles.Single(p => p.Name == "Old").Gyro);
    }

    [Test]
    public void Load_OutOfRange_IsClamped()
    {
        ProfileService service = Profiles(
            """{ "profiles": [ { "name": "A", "gyro": { "mode": "while_l2", "sensitivity": 500, "game_deadzone": -3 } } ] }""");

        GyroSettings gyro = service.Settings.Profiles.Single(p => p.Name == "A").Gyro;

        Assert.That(gyro.Mode, Is.EqualTo(GyroAimingMode.WhileL2));
        Assert.That(gyro.Sensitivity, Is.EqualTo(100));
        Assert.That(gyro.GameDeadzone, Is.Zero);
    }

    [Test]
    public void SaveAndDuplicate_KeepTheGyro()
    {
        ProfileService service = Profiles();
        Profile source = service.CreateProfile("Aim");
        source.Gyro = Aiming().Gyro;
        service.Save();

        Profile copy = service.DuplicateProfile("Aim")!;
        source.Gyro.Sensitivity = 1;

        AssertAiming(copy.Gyro);
        Assert.That(File.ReadAllText(Path.Combine(_tempDir, "profiles.json")), Does.Contain("while_touchpad"));
    }

    [Test]
    public void ExportThenImport_KeepsTheGyro()
    {
        string file = Path.Combine(_tempDir, "export.json");
        ProfileFile.Export(file, Aiming(), []);

        AssertAiming(ProfileFile.Read(file).Profile!.Gyro);
    }

    [Test]
    public void Import_FileWithoutGyro_IsOff()
    {
        string file = Path.Combine(_tempDir, "old.json");
        File.WriteAllText(file, """{"format":"dualsense-profile","version":1,"profile":{"name":"Old"}}""");

        ProfileFileResult result = ProfileFile.Read(file);

        Assert.That(result.Error, Is.EqualTo(ProfileFileError.None));
        AssertDefaults(result.Profile!.Gyro);
    }
}