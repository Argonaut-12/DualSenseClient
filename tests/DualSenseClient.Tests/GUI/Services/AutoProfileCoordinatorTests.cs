using DualSenseClient.Controllers;
using DualSenseClient.Controllers.Devices;
using DualSenseClient.Controllers.DualSense.Output;
using DualSenseClient.Controllers.DualSense.Triggers;
using DualSenseClient.Controllers.Emulation;
using DualSenseClient.Controllers.Profiles;
using DualSenseClient.Core.Foreground;
using DualSenseClient.GUI.Models.Items;
using DualSenseClient.GUI.Services;
using DualSenseClient.Hid;
using DualSenseClient.HidHide;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.GUI.Services;

[TestFixture]
public sealed class AutoProfileCoordinatorTests
{
    private string _tempDir = null!;
    private ProfileService _profiles = null!;
    private ControllerInfoService _controllers = null!;
    private AutoProfileService _rules = null!;
    private ControllerTracker _tracker = null!;
    private DualSenseDevice _device = null!;
    private ProfileActivation _activation = null!;
    private FakeForeground _foreground = null!;
    private FakePopups _popups = null!;
    private FakeEmulation _emulation = null!;
    private SilentHidDevice _hid = null!;
    private AutoProfileCoordinator _coordinator = null!;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AutoProfileCoordinatorTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _profiles = new ProfileService(profilesPath: Path.Combine(_tempDir, "profiles.json"));
        _controllers = new ControllerInfoService(controllersPath: Path.Combine(_tempDir, "controllers.json"));
        _rules = new AutoProfileService(autoProfilesPath: Path.Combine(_tempDir, "auto_profiles.json"));
        _tracker = new ControllerTracker();
        _hid = new SilentHidDevice();
        _device = new DualSenseDevice(_hid, new StubHidDeviceInfo());
        _tracker.TrackController(_device);
        _activation = new ProfileActivation(_profiles, _controllers, _tracker);
        _foreground = new FakeForeground();
        _popups = new FakePopups();
        _emulation = new FakeEmulation();

        // Unsupported during construction: no poll timer, so the tests drive Poll themselves.
        _coordinator = new AutoProfileCoordinator(_tracker, _rules, _controllers, _profiles, _activation,
            _emulation, _foreground, _popups, new NoHiding());
        _foreground.IsSupported = true;

        _activation.Bind(_device, AddProfile("Night", 40, 50, 60));
        AddProfile("Game", 1, 2, 3);
        _rules.AddRule(new AutoProfileRule
        {
            ExePattern = "game.exe",
            ProfileName = "Game"
        });
    }

    [TearDown]
    public void TearDown()
    {
        _popups.Release.Set();
        _coordinator.Dispose();
        _activation.Dispose();
        _tracker.Dispose();
        _device.Dispose();
        _hid.Dispose();
        _emulation.Dispose();
        _popups.Release.Dispose();
        _popups.Entered.Dispose();
        try
        {
            Directory.Delete(_tempDir, true);
        }
        catch
        {
            // best-effort cleanup
        }
    }

    [Test]
    public void MatchingRule_SurvivesProfileSaveAndActivate_AndRevertsWhenItStops()
    {
        _foreground.ExePath = "C:/games/game.exe";
        _coordinator.Poll();
        Assert.That(_device.CurrentLightbarColor, Is.EqualTo(((byte)1, (byte)2, (byte)3)));

        _profiles.Save();
        Assert.That(_device.CurrentLightbarColor, Is.EqualTo(((byte)1, (byte)2, (byte)3)), "after a profile save");

        _activation.Activate(_device);
        Assert.That(_device.CurrentLightbarColor, Is.EqualTo(((byte)1, (byte)2, (byte)3)), "after a re-activation");

        _foreground.ExePath = "C:/other.exe";
        _coordinator.Poll();
        Assert.That(_device.CurrentLightbarColor, Is.EqualTo(((byte)40, (byte)50, (byte)60)));

        _profiles.Save();
        Assert.That(_device.CurrentLightbarColor, Is.EqualTo(((byte)40, (byte)50, (byte)60)), "no temporary profile left");
    }

    [Test]
    public void ShowingNotification_DoesNotHoldTheLock()
    {
        _coordinator.Poll();
        _foreground.ExePath = "C:/games/game.exe";
        _popups.Block = true;
        Task poll = Task.Run(_coordinator.Poll);
        Assert.That(_popups.Entered.Wait(TimeSpan.FromSeconds(5)), Is.True, "the profile change must notify");

        Task dispose = Task.Run(_coordinator.Dispose);
        bool completed = dispose.Wait(TimeSpan.FromSeconds(2));
        _popups.Release.Set();

        Assert.That(completed, Is.True);
        Assert.That(Task.WaitAll([poll, dispose], TimeSpan.FromSeconds(5)), Is.True);
    }

    [Test]
    public void OneSidedRule_SurvivesTheOutputTest_LeavesTheOtherSideToTheGame_AndReleases()
    {
        _rules.Settings.Rules[0].RightTrigger = new TriggerEffectSettings
        {
            Mode = AutoProfileTriggerMode.Feedback,
            Start = 2,
            Force = 8
        };
        TriggerEffectBlock rule = TriggerEffectBuilder.Feedback(2, 8);
        TriggerEffectBlock game = TriggerEffectBuilder.Feedback(5, 3);
        _device.SendOutputState(new SetStateData
        {
            ValidFlag0 = ValidFlags.AllowLeftTriggerFfb | ValidFlags.AllowRightTriggerFfb,
            L2TriggerEffect = game,
            R2TriggerEffect = game
        });
        _foreground.ExePath = "C:/games/game.exe";
        _coordinator.Poll();
        AssertTriggers(game, rule);

        using (InputMonitorItem item = new InputMonitorItem(new ControllerItem(_device, "Test")))
        {
            item.RightTriggerModeIndex = 1;
            item.ResetTestOutputs();
            AssertTriggers(game, rule);
        }

        _foreground.ExePath = "C:/other.exe";
        _coordinator.Poll();
        AssertTriggers(game, game);
    }

    [Test]
    public void Rule_SwitchesTheSticks_AndRestoresThem()
    {
        _profiles.Settings.Profiles.Single(p => p.Name == "Game").Sticks.Left.Deadzone = 20;
        _profiles.Save();
        _device.ApplyStickCalibration(null);

        _foreground.ExePath = "C:/games/game.exe";
        _coordinator.Poll();
        Assert.That(_device.StickAdjustment.Left.Apply(140, 128), Is.EqualTo(((byte)128, (byte)128)));

        _foreground.ExePath = "C:/other.exe";
        _coordinator.Poll();
        Assert.That(_device.StickAdjustment.Left.IsNeutral, Is.True);
    }

    [Test]
    public void AudioOnlyRule_RefreshesWhenItStartsAndWhenItStops_NotInBetween()
    {
        _rules.Settings.Rules[0].AudioSource = EmulationAudioSource.SystemOutput;
        _coordinator.Poll();
        Assert.That(_emulation.RefreshCount, Is.Zero, "first poll, no rule matches");

        _foreground.ExePath = "C:/games/game.exe";
        _coordinator.Poll();
        Assert.That(_emulation.RefreshCount, Is.EqualTo(1), "rule starts");

        _coordinator.Poll();
        Assert.That(_emulation.RefreshCount, Is.EqualTo(1), "unchanged");

        _foreground.ExePath = "C:/other.exe";
        _coordinator.Poll();
        Assert.That(_emulation.RefreshCount, Is.EqualTo(2), "rule stops");
    }

    [Test]
    public void AudioRule_MatchingOnTheFirstPoll_Refreshes()
    {
        _rules.Settings.Rules[0].AudioSource = EmulationAudioSource.SystemOutput;
        _foreground.ExePath = "C:/games/game.exe";
        _coordinator.Poll();

        Assert.That(_emulation.RefreshCount, Is.EqualTo(1));
    }

    [Test]
    public void AudioAppOnlyChange_Refreshes()
    {
        _rules.Settings.Rules[0].AudioSource = EmulationAudioSource.Application;
        _rules.Settings.Rules[0].AudioApp = "C:/apps/first.exe";
        _foreground.ExePath = "C:/games/game.exe";
        _coordinator.Poll();

        _rules.Settings.Rules[0].AudioApp = "C:/apps/second.exe";
        _coordinator.Poll();

        Assert.That(_emulation.RefreshCount, Is.EqualTo(2));
    }

    [Test]
    public void ProfileOnlyRule_DoesNotRefresh()
    {
        _coordinator.Poll();
        _foreground.ExePath = "C:/games/game.exe";
        _coordinator.Poll();
        _foreground.ExePath = "C:/other.exe";
        _coordinator.Poll();

        Assert.That(_emulation.RefreshCount, Is.Zero);
    }

    private void AssertTriggers(TriggerEffectBlock left, TriggerEffectBlock right)
    {
        byte[] expectedLeft = new byte[11];
        byte[] expectedRight = new byte[11];
        left.CopyTo(expectedLeft, 0);
        right.CopyTo(expectedRight, 0);
        Assert.Multiple(() =>
        {
            Assert.That(_hid.LastWrite.AsSpan(1 + 21, 11).ToArray(), Is.EqualTo(expectedLeft), "L2");
            Assert.That(_hid.LastWrite.AsSpan(1 + 10, 11).ToArray(), Is.EqualTo(expectedRight), "R2");
        });
    }

    private Profile AddProfile(string name, byte red, byte green, byte blue)
    {
        Profile profile = new Profile
        {
            Name = name,
            Lightbar =
            {
                Red = red,
                Green = green,
                Blue = blue
            }
        };
        _profiles.Settings.Profiles.Add(profile);
        _profiles.Save();
        return profile;
    }

    private sealed class FakeForeground : IForegroundAppProvider
    {
        public bool IsSupported { get; set; }

        public string ExePath { get; set; } = "C:/other.exe";

        public ForegroundApp? GetForegroundApp() => new ForegroundApp(ExePath, string.Empty);
    }

    private sealed class FakePopups : INotificationPopupService
    {
        public bool Block { get; set; }

        public ManualResetEventSlim Entered { get; } = new ManualResetEventSlim();

        public ManualResetEventSlim Release { get; } = new ManualResetEventSlim();

        public void ShowConnection(string displayName, string connectionType, bool connected)
        {
        }

        public void ShowLowBattery(string displayName, int percentage)
        {
        }

        public void ShowChargeComplete(string displayName, int percentage)
        {
        }

        public void ShowMessage(string title, string message, TimeSpan? duration = null, string? url = null)
        {
            if (!Block)
            {
                return;
            }

            Entered.Set();
            Release.Wait(TimeSpan.FromSeconds(10));
        }

        public Guid ShowStickyNotification(string title, string message) => Guid.Empty;

        public void DismissStickyNotification(Guid id)
        {
        }
    }

    private sealed class NoHiding : IControllerHidingService
    {
        public bool IsAvailable
        {
            get
            {
                return false;
            }
        }

        public bool TryGetInstanceId(string devicePath, out string instanceId)
        {
            instanceId = string.Empty;
            return false;
        }

        public bool IsControllerHidden(string instanceId) => false;

        public void SetControllerHidden(string instanceId, bool hidden)
        {
        }

        public void EnsureSelfVisible()
        {
        }
    }

    private sealed class FakeEmulation : IEmulationService
    {
        public EmulationStatus GetStatus(DualSenseDevice device) => new EmulationStatus(EmulationMode.Off, false, null, null, false);

        public event EventHandler? StateChanged
        {
            add { }
            remove { }
        }

        public void Start()
        {
        }

        public int RefreshCount { get; private set; }

        public void Refresh() => RefreshCount++;

        public void ApplyButtonMappings(DualSenseDevice device)
        {
        }

        public void SetTemporaryOverride(DualSenseDevice device, EmulationOverride? overrides)
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class SilentHidDevice : IHidDevice
    {
        public ushort VendorId
        {
            get
            {
                return 0x054C;
            }
        }

        public ushort ProductId
        {
            get
            {
                return 0x0CE6;
            }
        }

        public string DevicePath
        {
            get
            {
                return "test";
            }
        }

        public bool IsConnected
        {
            get
            {
                return true;
            }
        }

        public int Read(byte[] buffer, int offset, int count, int timeoutMs) => 0;

        public Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => Task.FromResult(0);

        public byte[] LastWrite { get; private set; } = [];

        public int Write(byte[] buffer, int offset, int count)
        {
            LastWrite = (byte[])buffer.Clone();
            return count;
        }

        public byte[] GetFeatureReport(byte reportId, int bufferSize = 64) => [];

        public void SendFeatureReport(byte[] buffer, int offset, int count)
        {
        }

        public string GetProductName() => "Test";

        public void Dispose()
        {
        }
    }

    private sealed class StubHidDeviceInfo : IHidDeviceInfo
    {
        public string Path
        {
            get
            {
                return "test";
            }
        }

        public ushort VendorId
        {
            get
            {
                return 0x054C;
            }
        }

        public ushort ProductId
        {
            get
            {
                return 0x0CE6;
            }
        }

        public string ProductName
        {
            get
            {
                return "DualSense Test";
            }
        }

        public string Manufacturer
        {
            get
            {
                return "Sony";
            }
        }

        public int InterfaceNumber
        {
            get
            {
                return 0;
            }
        }

        public ushort UsagePage
        {
            get
            {
                return 1;
            }
        }

        public HidUsageId Usage
        {
            get
            {
                return HidUsageId.GamePad;
            }
        }

        public ConnectionType BusType
        {
            get
            {
                return ConnectionType.Usb;
            }
        }
    }
}