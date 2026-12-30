using DualSenseClient.Core.Models;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.Settings;

[TestFixture]
public sealed class StickSettingsTests
{
    private string _tempDir = null!;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"StickSettings_{Guid.NewGuid():N}");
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

    private ControllerInfoService Controllers() => new ControllerInfoService(controllersPath: Path.Combine(_tempDir, "controllers.json"));

    [Test]
    public void Profiles_OldAndMalformedSticks_KeepEveryProfile()
    {
        ProfileService service = Profiles("""
                                          { "profiles": [
                                              { "name": "Old" },
                                              { "name": "Null", "sticks": null },
                                              { "name": "Number", "sticks": 5 },
                                              { "name": "Partial", "sticks": { "left": { "deadzone": "x", "sensitivity": 40 }, "right": { "deadzone": 90 } } }
                                          ] }
                                          """);

        List<Profile> profiles = service.Settings.Profiles;

        Assert.Multiple(() =>
        {
            Assert.That(profiles.Select(p => p.Name), Is.SupersetOf(new[]
            {
                "Old", "Null", "Number", "Partial"
            }));
            Profile partial = profiles.Single(p => p.Name == "Partial");
            Assert.That(partial.Sticks.Left.Deadzone, Is.Zero);
            Assert.That(partial.Sticks.Left.Sensitivity, Is.EqualTo(40));
            Assert.That(partial.Sticks.Right.Deadzone, Is.EqualTo(50));
            Assert.That(profiles.Where(p => p.Name != "Partial").Select(p => p.Sticks.Left.Deadzone), Is.All.Zero);
        });
    }

    [Test]
    public void Duplicate_CopiesTheSticks()
    {
        ProfileService service = Profiles();
        Profile source = service.CreateProfile("A");
        source.Sticks.Left.Deadzone = 12;
        source.Sticks.Right.Sensitivity = -30;

        Profile copy = service.DuplicateProfile("A")!;
        source.Sticks.Left.Deadzone = 1;

        Assert.That(copy.Sticks.Left.Deadzone, Is.EqualTo(12));
        Assert.That(copy.Sticks.Right.Sensitivity, Is.EqualTo(-30));
    }

    [Test]
    public void Calibration_RoundTripsAndResets()
    {
        ControllerKey key = ControllerKey.From("AA:BB:CC:DD:EE:FF", "path");
        Controllers().SaveStickCalibration(key, new StickCalibrationSettings
        {
            Left = new StickCalibrationSide
            {
                CenterX = 130,
                MaxY = 250
            }
        });

        StickCalibrationSettings loaded = Controllers().GetStickCalibration(key)!;
        Assert.That(loaded.Left!.CenterX, Is.EqualTo(130));
        Assert.That(loaded.Left.MaxY, Is.EqualTo(250));
        Assert.That(loaded.Right, Is.Null);

        Controllers().SaveStickCalibration(key, null);
        Assert.That(Controllers().GetStickCalibration(key), Is.Null);
    }

    [TestCase("5")]
    [TestCase("null")]
    [TestCase("{ \"left\": { \"center_x\": 999 }, \"right\": [] }")]
    public void Calibration_Malformed_KeepsTheController(string value)
    {
        File.WriteAllText(Path.Combine(_tempDir, "controllers.json"),
            $$"""{ "controllers": [ { "name": "Mine", "mac_address": "AA:BB:CC:DD:EE:FF", "stick_calibration": {{value}} } ] }""");

        ControllerInfoService service = Controllers();

        Assert.That(service.Settings.Controllers.Single().Name, Is.EqualTo("Mine"));
        Assert.That(service.Settings.Controllers.Single().StickCalibration?.Left, Is.Null);
    }
}