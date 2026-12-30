using DualSenseClient.Controllers.Devices;
using DualSenseClient.Controllers.DualSense.Output;
using DualSenseClient.Controllers.DualSense.Triggers;
using DualSenseClient.Hid;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.Controllers.DualSense;

/// <summary>
/// Adaptive trigger ownership on the device's output paths.
/// </summary>
[TestFixture]
public sealed class DualSenseDeviceTriggerTests
{
    private const ValidFlags Both = ValidFlags.AllowLeftTriggerFfb | ValidFlags.AllowRightTriggerFfb;

    private static readonly TriggerEffectBlock Rule = TriggerEffectBuilder.Feedback(2, 8);

    private static readonly TriggerEffectBlock Game = TriggerEffectBuilder.Feedback(5, 3);

    private static readonly TriggerEffectBlock Test2 = TriggerEffectBuilder.Feedback(7, 5);

    private static SetStateData State(TriggerEffectBlock block) => new SetStateData
    {
        ValidFlag0 = Both,
        L2TriggerEffect = block,
        R2TriggerEffect = block
    };

    private static byte[] Bytes(TriggerEffectBlock block)
    {
        byte[] raw = new byte[11];
        block.CopyTo(raw, 0);
        return raw;
    }

    /// <summary>Offset of the state block in a written report.</summary>
    private static int StateOffset(byte[] report) => report[0] switch
    {
        0x02 => 1,
        0x31 => 3,
        0x32 => 4,
        _ => 13
    };

    private static void AssertSides(byte[] report, TriggerEffectBlock left, TriggerEffectBlock right)
    {
        int offset = StateOffset(report);
        Assert.Multiple(() =>
        {
            Assert.That(report.AsSpan(offset + 21, 11).ToArray(), Is.EqualTo(Bytes(left)), "L2");
            Assert.That(report.AsSpan(offset + 10, 11).ToArray(), Is.EqualTo(Bytes(right)), "R2");
        });
    }

    private static DualSenseDevice Create(FakeHid hid, ConnectionType bus) => new DualSenseDevice(hid, new FakeInfo(bus));

    [TestCase(ConnectionType.Usb)]
    [TestCase(ConnectionType.Bluetooth)]
    public void GameReport_WhileARuleIsActive_KeepsTheRulesBlock(ConnectionType bus)
    {
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = Create(hid, bus);
        device.SetTriggerOverride(TriggerOwner.AutoProfile, Rule, null);

        device.SendOutputState(State(Game) with
        {
            RumbleLeft = 1
        });

        AssertSides(hid.Writes[^1], Rule, Game);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AudioState_WithForwardingOffBlocks_CarriesTheRulesBlock(bool combined)
    {
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = Create(hid, ConnectionType.Bluetooth);
        device.SetTriggerOverride(TriggerOwner.AutoProfile, Rule, Rule);
        SetStateData off = State(TriggerEffectBuilder.Off());

        SendAudio(device, off, combined);

        AssertSides(hid.Writes[^1], Rule, Rule);
        Assert.That(off.L2TriggerEffect.Mode, Is.EqualTo(TriggerEffectType.Off), "the caller's state is not modified");
    }

    private static ValidFlags Sides(byte[] report) => (ValidFlags)report[StateOffset(report)] & Both;

    [Test]
    public void OneSidedOverride_NeverEnablesTheOtherSide()
    {
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = Create(hid, ConnectionType.Usb);

        device.SetTriggerOverride(TriggerOwner.AutoProfile, Rule, null);
        device.SetTriggerOverride(TriggerOwner.AutoProfile, null, null);

        Assert.That(hid.Writes.Select(Sides),
            Is.EqualTo(new[]
            {
                ValidFlags.AllowLeftTriggerFfb, ValidFlags.AllowLeftTriggerFfb
            }));
    }

    [Test]
    public void RuleChangingFromBothSidesToOne_ReleasesTheOtherOnce()
    {
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = Create(hid, ConnectionType.Usb);
        device.SendOutputState(State(Game));
        device.SetTriggerOverride(TriggerOwner.AutoProfile, Rule, Rule);

        device.SetTriggerOverride(TriggerOwner.AutoProfile, Rule, null);
        Assert.That(Sides(hid.Writes[^1]), Is.EqualTo(Both));
        AssertSides(hid.Writes[^1], Rule, Game);

        device.SetTriggerOverride(TriggerOwner.AutoProfile, Rule, null);
        Assert.That(Sides(hid.Writes[^1]), Is.EqualTo(ValidFlags.AllowLeftTriggerFfb));
    }

    [Test]
    public void LightCommit_DoesNotClearTheRule()
    {
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = Create(hid, ConnectionType.Usb);
        device.Lighting.SubmitGameOutput(State(TriggerEffectBuilder.Off()));
        device.SetTriggerOverride(TriggerOwner.AutoProfile, Rule, Rule);

        device.Lighting.Commit();

        AssertSides(hid.Writes[^1], Rule, Rule);
    }

    [Test]
    public void Release_RestoresTheGameEffect_AndManualBeatsTheRule()
    {
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = Create(hid, ConnectionType.Usb);
        device.SendOutputState(State(Game));
        device.SetTriggerOverride(TriggerOwner.AutoProfile, Rule, Rule);
        device.SetTriggerOverride(TriggerOwner.Manual, Test2, null);
        AssertSides(hid.Writes[^1], Test2, Rule);

        device.SetTriggerOverride(TriggerOwner.Manual, null, null);
        AssertSides(hid.Writes[^1], Rule, Rule);
        device.SetTriggerOverride(TriggerOwner.AutoProfile, null, null);
        AssertSides(hid.Writes[^1], Game, Game);

        int writes = hid.Writes.Count;
        device.SetTriggerOverride(TriggerOwner.AutoProfile, null, null);
        Assert.That(hid.Writes, Has.Count.EqualTo(writes), "nothing held, nothing sent");
    }

    [Test]
    public void ResetOutputs_ReleasesTheOutputTest_ButNotTheRule()
    {
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = Create(hid, ConnectionType.Usb);
        device.SetTriggerOverride(TriggerOwner.AutoProfile, Rule, null);
        device.SetTriggerOverride(TriggerOwner.Manual, Test2, Test2);

        device.ResetOutputs();

        AssertSides(hid.Writes[^1], Rule, TriggerEffectBuilder.Off());
    }

    [Test]
    public void OverrideDuringAudio_NoOlderAudioReportFollowsTheUpdate()
    {
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = Create(hid, ConnectionType.Bluetooth);
        hid.BlockReportId = 0x36;
        Task audio = Task.Run(() => SendAudio(device, State(Game), true));
        Assert.That(hid.Blocked.Wait(TimeSpan.FromSeconds(5)), Is.True);

        Task change = Task.Run(() => device.SetTriggerOverride(TriggerOwner.AutoProfile, Rule, Rule));
        Assert.That(change.Wait(TimeSpan.FromMilliseconds(200)), Is.False, "waits for the audio report in flight");
        hid.Release.Set();
        Assert.That(Task.WaitAll([audio, change], TimeSpan.FromSeconds(5)), Is.True);
        hid.BlockReportId = 0;
        SendAudio(device, State(Game), true);

        Assert.That(hid.Writes.Select(report => report[0]), Is.EqualTo(new byte[]
        {
            0x36, 0x31, 0x36
        }));
        AssertSides(hid.Writes[1], Rule, Rule);
        AssertSides(hid.Writes[2], Rule, Rule);
    }

    [TestCase(ConnectionType.Usb)]
    [TestCase(ConnectionType.Bluetooth)]
    public void Dispose_WithOwnersActive_EndsWithOffOnBothSides(ConnectionType bus)
    {
        FakeHid hid = new FakeHid();
        DualSenseDevice device = Create(hid, bus);
        device.SetTriggerOverride(TriggerOwner.AutoProfile, Rule, Rule);
        device.SetTriggerOverride(TriggerOwner.Manual, Test2, Test2);

        device.Dispose();
        device.SetTriggerOverride(TriggerOwner.Manual, Test2, Test2);

        AssertSides(hid.Writes[^1], TriggerEffectBuilder.Off(), TriggerEffectBuilder.Off());
    }

    [Test]
    public void Dispose_RacingAnOverride_EndsWithOffOnBothSides()
    {
        for (int i = 0; i < 50; i++)
        {
            FakeHid hid = new FakeHid();
            DualSenseDevice device = Create(hid, ConnectionType.Usb);
            using ManualResetEventSlim started = new ManualResetEventSlim();
            using CancellationTokenSource stop = new CancellationTokenSource();
            Task writer = Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    device.SetTriggerOverride(TriggerOwner.AutoProfile, Rule, Rule);
                    started.Set();
                }
            });
            Assert.That(started.Wait(TimeSpan.FromSeconds(5)), Is.True);

            device.Dispose();
            stop.Cancel();
            Assert.That(writer.Wait(TimeSpan.FromSeconds(5)), Is.True);

            AssertSides(hid.Writes[^1], TriggerEffectBuilder.Off(), TriggerEffectBuilder.Off());
        }
    }

    private static Profile TriggerProfile(TriggerEffectSettings? left, TriggerEffectSettings? right, bool overrideGame = false) => new Profile
    {
        Triggers = new ProfileTriggerSettings
        {
            OverrideGame = overrideGame,
            Left = left,
            Right = right
        }
    };

    // Feedback(2, 8) is Rule, Feedback(7, 5) is Test2.
    private static TriggerEffectSettings Feedback(int start, int force) => new TriggerEffectSettings
    {
        Mode = AutoProfileTriggerMode.Feedback,
        Start = start,
        Force = force
    };

    private static List<byte[]> TriggerWrites(FakeHid hid) => hid.Writes.Where(report => report[0] is 0x02 or 0x31 && Sides(report) != 0).ToList();

    [TestCase(ConnectionType.Usb)]
    [TestCase(ConnectionType.Bluetooth)]
    public void ProfileWithoutTriggers_AddsNoTriggerWrite(ConnectionType bus)
    {
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = Create(hid, bus);

        device.ApplyProfile(new Profile());
        device.ApplyProfile(TriggerProfile(null, null, true));

        Assert.That(TriggerWrites(hid), Is.Empty);
    }

    [Test]
    public void SwitchingProfiles_UpdatesAndReleases()
    {
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = Create(hid, ConnectionType.Usb);

        device.ApplyProfile(TriggerProfile(Feedback(2, 8), null));
        Assert.That(Sides(TriggerWrites(hid)[^1]), Is.EqualTo(ValidFlags.AllowLeftTriggerFfb));
        AssertSides(TriggerWrites(hid)[^1], Rule, TriggerEffectBuilder.Off());

        device.ApplyProfile(TriggerProfile(null, Feedback(7, 5)));
        AssertSides(TriggerWrites(hid)[^1], TriggerEffectBuilder.Off(), Test2);

        device.ApplyProfile(new Profile());
        Assert.That(Sides(TriggerWrites(hid)[^1]), Is.EqualTo(ValidFlags.AllowRightTriggerFfb));
        AssertSides(TriggerWrites(hid)[^1], TriggerEffectBuilder.Off(), TriggerEffectBuilder.Off());

        int writes = TriggerWrites(hid).Count;
        device.ApplyProfile(new Profile());
        Assert.That(TriggerWrites(hid), Has.Count.EqualTo(writes));
    }

    [Test]
    public void GameEffect_ReplacesTheProfileWhileItLasts()
    {
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = Create(hid, ConnectionType.Usb);
        device.ApplyProfile(TriggerProfile(Feedback(2, 8), Feedback(2, 8)));

        device.Lighting.SubmitGameOutput(State(Game));
        device.Lighting.Commit();
        AssertSides(hid.Writes[^1], Game, Game);

        // What the end of a session and switched off forwarding write.
        device.Lighting.SubmitGameOutput(State(TriggerEffectBuilder.Off()));
        device.Lighting.Commit();
        AssertSides(hid.Writes[^1], Rule, Rule);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AudioState_CarriesTheProfileOrTheGame(bool overrideGame)
    {
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = Create(hid, ConnectionType.Bluetooth);
        device.ApplyProfile(TriggerProfile(Feedback(2, 8), Feedback(2, 8), overrideGame));

        SendAudio(device, State(Game), true);
        AssertSides(hid.Writes[^1], overrideGame ? Rule : Game, overrideGame ? Rule : Game);

        SendAudio(device, State(TriggerEffectBuilder.Off()), true);
        AssertSides(hid.Writes[^1], Rule, Rule);
    }

    [Test]
    public void Dispose_WithAProfileEffect_EndsWithOffOnBothSides()
    {
        FakeHid hid = new FakeHid();
        DualSenseDevice device = Create(hid, ConnectionType.Usb);
        device.ApplyProfile(TriggerProfile(Feedback(2, 8), Feedback(2, 8), true));

        device.Dispose();

        AssertSides(hid.Writes[^1], TriggerEffectBuilder.Off(), TriggerEffectBuilder.Off());
    }

    private static void SendAudio(DualSenseDevice device, SetStateData state, bool combined)
    {
        if (combined)
        {
            device.SendBluetoothAudioAndHaptics(state, new byte[200], new byte[64], BluetoothAudioRoute.Speaker);
        }
        else
        {
            device.SendBluetoothAudioPrime(state);
        }
    }

    private sealed class FakeHid : IHidDevice
    {
        private readonly List<byte[]> _writes = new List<byte[]>();

        public byte BlockReportId { get; set; }

        public ManualResetEventSlim Blocked { get; } = new ManualResetEventSlim();

        public ManualResetEventSlim Release { get; } = new ManualResetEventSlim();

        public IReadOnlyList<byte[]> Writes
        {
            get
            {
                lock (_writes)
                {
                    return _writes.ToList();
                }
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

        public int Write(byte[] buffer, int offset, int count)
        {
            if (buffer[offset] == BlockReportId)
            {
                Blocked.Set();
                Release.Wait(TimeSpan.FromSeconds(10));
            }

            lock (_writes)
            {
                _writes.Add(buffer.AsSpan(offset, count).ToArray());
            }

            return count;
        }

        public byte[] GetFeatureReport(byte reportId, int bufferSize = 64) => [];

        public void SendFeatureReport(byte[] buffer, int offset, int count)
        {
        }

        public string GetProductName() => "DualSense Test";

        public void Dispose()
        {
        }
    }

    private sealed class FakeInfo(ConnectionType bus) : IHidDeviceInfo
    {
        public string Path
        {
            get
            {
                return "test-bt";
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
                return 3;
            }
        }

        public ushort UsagePage
        {
            get
            {
                return 0x01;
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
                return bus;
            }
        }
    }
}