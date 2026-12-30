using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.Settings;

[TestFixture]
public sealed class HapticPatternServiceTests
{
    private string _tempDir = null!;

    private string _path = null!;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"HapticPatterns_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _path = Path.Combine(_tempDir, "haptic_patterns.json");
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

    private HapticPatternService Service() => new HapticPatternService(_path);

    private static int BuiltIns
    {
        get
        {
            return BuiltInHapticPatterns.All.Count;
        }
    }

    [Test]
    public void MissingFile_GivesTheBuiltIns_AndCreatesNothing()
    {
        Assert.That(Service().GetAll(), Has.Count.EqualTo(BuiltIns));
        Assert.That(File.Exists(_path), Is.False);
    }

    [Test]
    public void BuiltIns_AreValidAndDistinct()
    {
        Assert.Multiple(() =>
        {
            Assert.That(BuiltInHapticPatterns.All, Has.Count.EqualTo(8));
            Assert.That(BuiltInHapticPatterns.All.Select(p => p.Id), Is.Unique);
            Assert.That(BuiltInHapticPatterns.All.Select(p => p.TotalMs), Is.Unique);
            foreach (HapticPattern pattern in BuiltInHapticPatterns.All)
            {
                Assert.That(pattern.TotalMs, Is.InRange(10, HapticPattern.MaxTotalMs), pattern.Name);
                Assert.That(pattern.Steps, Has.Count.InRange(1, HapticPattern.MaxSteps), pattern.Name);
                Assert.That(pattern.Repeat, Is.InRange(1, HapticPattern.MaxRepeat), pattern.Name);
                foreach (HapticStep step in pattern.Steps)
                {
                    Assert.That(step.DurationMs, Is.InRange(HapticStep.MinDurationMs, HapticStep.MaxDurationMs));
                    Assert.That(step.Frequency, Is.InRange(HapticStep.MinFrequency, HapticStep.MaxFrequency));
                    Assert.That(step.Left, Is.InRange(0, 100));
                    Assert.That(step.Right, Is.InRange(0, 100));
                }
            }
        });
    }

    [Test]
    public void Malformed_SkipsOnlyTheBadParts_AndClamps()
    {
        File.WriteAllText(_path, """
                                 { "patterns": [
                                     5,
                                     { "name": "no steps" },
                                     { "name": "only bad steps", "steps": [ 1, { "left": "x" } ] },
                                     { "id": "nonsense", "name": "Good", "repeat": 99, "steps": [
                                         { "duration_ms": 1, "left": 500, "right": -3, "frequency": 9999, "shape": "Wobble" },
                                         { "duration_ms": "long" },
                                         { "shape": "FadeOut" } ] }
                                 ] }
                                 """);

        HapticPattern pattern = Service().GetAll().Skip(BuiltIns).Single();

        Assert.Multiple(() =>
        {
            Assert.That(pattern.Name, Is.EqualTo("Good"));
            Assert.That(pattern.Repeat, Is.EqualTo(20));
            Assert.That(pattern.Steps, Has.Count.EqualTo(2));
            Assert.That(pattern.Steps[0].DurationMs, Is.EqualTo(10));
            Assert.That(pattern.Steps[0].Left, Is.EqualTo(100));
            Assert.That(pattern.Steps[0].Right, Is.Zero);
            Assert.That(pattern.Steps[0].Frequency, Is.EqualTo(250));
            Assert.That(pattern.Steps[0].Shape, Is.EqualTo(HapticShape.Constant));
            Assert.That(pattern.Steps[1].DurationMs, Is.EqualTo(100));
            Assert.That(pattern.Steps[1].Shape, Is.EqualTo(HapticShape.FadeOut));
        });
    }

    [Test]
    public void Put_And_Delete_RoundTrip_WithoutWritingBuiltIns()
    {
        HapticPattern mine = new HapticPattern
        {
            Name = "Mine",
            Steps =
            [
                new HapticStep
                {
                    Shape = HapticShape.FadeIn
                }
            ]
        };
        HapticPatternService service = Service();

        service.Put(BuiltInHapticPatterns.All[0]);
        service.Put(mine);
        mine.Name = "changed afterwards";

        Assert.Multiple(() =>
        {
            Assert.That(Service().Find(mine.Id)?.Name, Is.EqualTo("Mine"));
            Assert.That(Service().Find(mine.Id)?.Steps[0].Shape, Is.EqualTo(HapticShape.FadeIn));
            Assert.That(File.ReadAllText(_path), Does.Not.Contain("BuiltIn").And.Contain("\"FadeIn\""));
            Assert.That(service.Delete(BuiltInHapticPatterns.All[0].Id), Is.False);
            Assert.That(service.Delete(mine.Id), Is.True);
            Assert.That(Service().GetAll(), Has.Count.EqualTo(BuiltIns));
        });
    }

    [TestCase("")]
    [TestCase(", \"pattern\": null")]
    [TestCase(", \"pattern\": \"nonsense\"")]
    [TestCase(", \"pattern\": 7")]
    public void SpecialActions_OldOrMalformedPattern_StillLoad(string member)
    {
        string path = Path.Combine(_tempDir, "special_actions.json");
        File.WriteAllText(path,
            $$"""{ "actions": [ { "name": "Old", "effects": [ { "type": "PlaySound", "haptics": { "feedback": true, "strength": 60{{member}} } } ] } ] }""");

        SpecialActionEffect effect = new SpecialActionService(actionsPath: path).Settings.Actions.Single().Effects.Single();

        Assert.That(effect.Haptics.Strength, Is.EqualTo(60));
        Assert.That(effect.Haptics.Pattern, Is.Null);
    }
}