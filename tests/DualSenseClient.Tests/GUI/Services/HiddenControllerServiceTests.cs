using DualSenseClient.GUI.Services;
using DualSenseClient.HidHide;
using DualSenseClient.Settings;

namespace DualSenseClient.Tests.GUI.Services;

[TestFixture]
public sealed class HiddenControllerServiceTests
{
    private string _tempDir = null!;

    private string _settingsPath = null!;

    private FakeHiding _hiding = null!;

    private HiddenControllerService _service = null!;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"HiddenControllers_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _settingsPath = Path.Combine(_tempDir, "config.json");
        _hiding = new FakeHiding();
        _service = new HiddenControllerService(_hiding, Settings());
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

    private SettingsService Settings() => new SettingsService(null, _settingsPath);

    private List<string> Saved() => Settings().Settings.HiddenControllers;

    [Test]
    public void SetHidden_UpdatesBackendAndSavedListWithoutDuplicates()
    {
        _service.SetHidden("HID\\A", true);
        _service.SetHidden("hid\\a", true);

        Assert.That(Saved(), Is.EqualTo(new[]
        {
            "hid\\a"
        }));
        Assert.That(_hiding.Hidden, Is.EquivalentTo(new[]
        {
            "HID\\A"
        }));

        _service.SetHidden("HID\\A", false);

        Assert.That(Saved(), Is.Empty);
        Assert.That(_hiding.Hidden, Is.Empty);
    }

    [Test]
    public void ShowRemembered_ShowsOnlyRememberedAndKeepsTheList()
    {
        _service.SetHidden("A", true);
        _hiding.Hidden.Add("Foreign");

        _service.ShowRemembered();

        Assert.That(_hiding.Hidden, Is.EquivalentTo(new[]
        {
            "Foreign"
        }));
        Assert.That(Saved(), Is.EqualTo(new[]
        {
            "A"
        }));
    }

    [Test]
    public void HideRemembered_HidesAgainAfterExit()
    {
        _service.SetHidden("A", true);
        _service.ShowRemembered();

        new HiddenControllerService(_hiding, Settings()).HideRemembered();

        Assert.That(_hiding.Hidden, Is.EquivalentTo(new[]
        {
            "A"
        }));
    }

    [Test]
    public void UnavailableBackend_IsNotCalledAndKeepsTheList()
    {
        _service.SetHidden("A", true);
        _hiding.IsAvailable = false;
        _hiding.Calls = 0;

        _service.ShowRemembered();
        _service.HideRemembered();

        Assert.That(_hiding.Calls, Is.Zero);
        Assert.That(Saved(), Is.EqualTo(new[]
        {
            "A"
        }));
    }

    [Test]
    public void OneFailingController_DoesNotStopTheRest()
    {
        _service.SetHidden("A", true);
        _service.SetHidden("B", true);
        _hiding.FailFor = "A";

        _service.ShowRemembered();

        Assert.That(_hiding.Hidden, Is.EquivalentTo(new[]
        {
            "A"
        }));
    }

    [TestCase("{}", 0)]
    [TestCase("{ \"hiddenControllers\": null }", 0)]
    [TestCase("{ \"hiddenControllers\": \"A\" }", 0)]
    [TestCase("{ \"hiddenControllers\": [ 1 ] }", 0)]
    [TestCase("{ \"hiddenControllers\": [ \"A\", null ] }", 2)]
    public void Settings_MissingOrMalformedValue_Loads(string json, int count)
    {
        File.WriteAllText(_settingsPath, json);

        Assert.That(Saved(), Has.Count.EqualTo(count));
        Assert.DoesNotThrow(() => new HiddenControllerService(_hiding, Settings()).HideRemembered());
    }

    private sealed class FakeHiding : IControllerHidingService
    {
        public HashSet<string> Hidden { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public bool IsAvailable { get; set; } = true;

        public string? FailFor { get; set; }

        public int Calls { get; set; }

        public bool TryGetInstanceId(string devicePath, out string instanceId)
        {
            instanceId = devicePath;
            return true;
        }

        public bool IsControllerHidden(string instanceId)
        {
            Calls++;
            return Hidden.Contains(instanceId);
        }

        public void SetControllerHidden(string instanceId, bool hidden)
        {
            Calls++;
            if (instanceId == FailFor)
            {
                throw new InvalidOperationException("Synthetic failure");
            }

            if (hidden)
            {
                Hidden.Add(instanceId);
            }
            else
            {
                Hidden.Remove(instanceId);
            }
        }

        public void EnsureSelfVisible()
        {
        }
    }
}