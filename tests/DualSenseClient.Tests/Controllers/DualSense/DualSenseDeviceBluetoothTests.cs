using DualSenseClient.Controllers.Devices;
using DualSenseClient.Controllers.DualSense.Output;
using DualSenseClient.Controllers.DualSense.Triggers;
using DualSenseClient.Controllers.DualSense.Utilities;
using DualSenseClient.Hid;
using DualSenseClient.Logging;
using DualSenseClient.Tests.Emulation.TestSupport;

namespace DualSenseClient.Tests.Controllers.DualSense;

/// <summary>
/// Bluetooth duplicate filter, simple-mode recovery and input report validation.
/// </summary>
[TestFixture]
public sealed class DualSenseDeviceBluetoothTests
{
    private static SetStateData Trigger(byte strength)
    {
        byte[] block = new byte[11];
        block[0] = 0x01;
        block[1] = strength;
        return new SetStateData
        {
            ValidFlag0 = ValidFlags.AllowRightTriggerFfb | ValidFlags.AllowLeftTriggerFfb,
            R2TriggerEffect = new TriggerEffectBlock(block, 0),
            L2TriggerEffect = new TriggerEffectBlock(block, 0)
        };
    }

    private static SetStateData Lightbar(byte red) => new SetStateData
    {
        ValidFlag1 = ValidFlags.AllowLedColor,
        LedRed = red
    };

    private static SetStateData PlayerLeds(PlayerLedMask mask) => new SetStateData
    {
        ValidFlag1 = ValidFlags.AllowPlayerIndicators,
        PlayerLeds = mask
    };

    private static IEnumerable<TestCaseData> ConflictingAudioStates()
    {
        yield return new TestCaseData(Trigger(5), Trigger(0)).SetArgDisplayNames("trigger");
        yield return new TestCaseData(Lightbar(10), Lightbar(20)).SetArgDisplayNames("lightbar");
        yield return new TestCaseData(PlayerLeds(PlayerLedMask.All), PlayerLeds(0)).SetArgDisplayNames("player leds");
        yield return new TestCaseData(Lightbar(10), new SetStateData
        {
            ValidFlag1 = ValidFlags.ResetLights
        }).SetArgDisplayNames("reset lights");
    }

    private static IEnumerable<TestCaseData> HarmlessAudioStates()
    {
        yield return new TestCaseData(Trigger(5), Trigger(5)).SetArgDisplayNames("same values");
        yield return new TestCaseData(Lightbar(10), new SetStateData
        {
            LedRed = 99
        }).SetArgDisplayNames("disabled flags");
        yield return new TestCaseData(Lightbar(10), new SetStateData
        {
            ValidFlag0 = ValidFlags.AllowSpeakerVolume | ValidFlags.AllowAudioControl | ValidFlags.UseRumbleNotHaptics,
            SpeakerVolume = 0x50,
            AudioControl = AudioControl.OutputPathSpeaker,
            RumbleLeft = 40
        }).SetArgDisplayNames("audio fields only");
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

    private static int StateWritesAround(SetStateData remembered, SetStateData audio, bool combined, bool failAudioWrite = false)
    {
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = CreateDevice(hid);
        device.SendOutputState(remembered);
        hid.FailWrites = failAudioWrite;
        SendAudio(device, audio, combined);
        hid.FailWrites = false;
        device.SendOutputState(remembered);
        return hid.StateWrites;
    }

    [TestCaseSource(nameof(ConflictingAudioStates))]
    public void ConflictingAudioState_SameStandaloneReportIsSentAgain(SetStateData remembered, SetStateData audio)
    {
        Assert.Multiple(() =>
        {
            Assert.That(StateWritesAround(remembered, audio, false), Is.EqualTo(2), "prime");
            Assert.That(StateWritesAround(remembered, audio, true), Is.EqualTo(2), "combined");
        });
    }

    [TestCaseSource(nameof(HarmlessAudioStates))]
    public void HarmlessAudioState_DuplicateIsStillSkipped(SetStateData remembered, SetStateData audio)
    {
        Assert.Multiple(() =>
        {
            Assert.That(StateWritesAround(remembered, audio, false), Is.EqualTo(1), "prime");
            Assert.That(StateWritesAround(remembered, audio, true), Is.EqualTo(1), "combined");
        });
    }

    [Test]
    public void FailedAudioWrite_DuplicateIsStillSkipped()
    {
        Assert.Multiple(() =>
        {
            Assert.That(StateWritesAround(Trigger(5), Trigger(0), false, true), Is.EqualTo(1), "prime");
            Assert.That(StateWritesAround(Trigger(5), Trigger(0), true, true), Is.EqualTo(1), "combined");
        });
    }

    [Test]
    public void SimpleMode_RequestsCalibrationAgain_AndAcceptsTheFullReport()
    {
        FakeHid hid = new FakeHid
        {
            FailingCalibrationReads = 1
        };
        using DualSenseDevice device = CreateDevice(hid);
        Assert.That(device.CalibrationInfo, Is.Null);

        Feed(device, SimpleReport());

        Assert.Multiple(() =>
        {
            Assert.That(hid.CalibrationReads, Is.EqualTo(2));
            Assert.That(device.CalibrationInfo, Is.Not.Null);
        });
        Feed(device, FullReport());
        Assert.That(device.InputReport, Is.Not.Null);
    }

    [Test]
    public void SimpleMode_Repeated_BacksOffAndWarnsOncePerEpisode()
    {
        ManualTimeProvider time = new ManualTimeProvider();
        FakeHid hid = new FakeHid
        {
            FailingCalibrationReads = int.MaxValue
        };
        using DualSenseDevice device = CreateDevice(hid);
        device.Clock = time;
        List<LogEntry> logs = Capture(() =>
        {
            // Reads at 0 s, 1 s, 3 s, 7 s, 15 s, 31 s, 61 s, 91 s (the constructor's read comes first).
            for (int second = 0; second <= 91; second++)
            {
                Feed(device, SimpleReport());
                Feed(device, SimpleReport());
                time.Advance(TimeSpan.FromSeconds(1));
            }
        });

        Assert.Multiple(() =>
        {
            Assert.That(hid.CalibrationReads, Is.EqualTo(1 + 8));
            Assert.That(logs.Count(entry => entry.Level == LogLevel.Warning && entry.Message.Contains("simple Bluetooth mode")),
                Is.EqualTo(1));
            Assert.That(logs.Count(entry => entry.Level >= LogLevel.Warning), Is.LessThanOrEqualTo(3),
                "retries must not log a warning or an error each");
        });

        // A full report ends the episode: the next simple report is handled at once.
        Feed(device, FullReport());
        Feed(device, SimpleReport());
        Assert.That(hid.CalibrationReads, Is.EqualTo(1 + 9));
    }

    [Test]
    public void SimpleMode_FailedRetry_KeepsTheValidCalibration()
    {
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = CreateDevice(hid);
        hid.FailingCalibrationReads = int.MaxValue;

        Feed(device, SimpleReport());

        Assert.Multiple(() =>
        {
            Assert.That(hid.CalibrationReads, Is.EqualTo(2));
            Assert.That(device.CalibrationInfo, Is.Not.Null);
        });
    }

    [Test]
    public void Dispose_DuringAPendingCalibrationRequest_Returns()
    {
        FakeHid hid = new FakeHid
        {
            BlockFromCalibrationRead = 2,
            QueuedInput = SimpleReport()
        };
        DualSenseDevice device = CreateDevice(hid);
        Task dispose;
        try
        {
            Assert.That(hid.Blocked.Wait(TimeSpan.FromSeconds(5)), Is.True, "the read loop must request calibration");
            dispose = Task.Run(device.Dispose);
            Assert.That(dispose.Wait(TimeSpan.FromSeconds(4)), Is.True);
        }
        finally
        {
            hid.Release.Set();
        }
    }

    [Test]
    public void BluetoothStateReport_Of77Bytes_IsDropped()
    {
        using DualSenseDevice device = CreateDevice(new FakeHid());

        device.ProcessInputReport(FullReport(), 77);

        Assert.That(device.InputReport, Is.Null);
    }

    [Test]
    public void BluetoothStateReport_WithBadCrc_IsDropped()
    {
        using DualSenseDevice device = CreateDevice(new FakeHid());
        byte[] report = FullReport();
        report[77] ^= 0xFF;

        Feed(device, report);

        Assert.That(device.InputReport, Is.Null);
    }

    [Test]
    public void BluetoothStateReport_Valid78Bytes_IsAccepted()
    {
        using DualSenseDevice device = CreateDevice(new FakeHid());

        Feed(device, FullReport());

        Assert.That(device.InputReport, Is.Not.Null);
    }

    [Test]
    public void DroppedReports_DoNotLogOneWarningEach()
    {
        using DualSenseDevice device = CreateDevice(new FakeHid());
        device.Clock = new ManualTimeProvider();

        List<LogEntry> logs = Capture(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                device.ProcessInputReport(FullReport(), 77);
            }
        });

        Assert.That(logs.Count(entry => entry.Level == LogLevel.Warning), Is.EqualTo(1));
    }

    private static DualSenseDevice CreateDevice(FakeHid hid) => new DualSenseDevice(hid, new FakeInfo());

    private static void Feed(DualSenseDevice device, byte[] report) => device.ProcessInputReport(report, report.Length);

    private static byte[] SimpleReport() => [0x01, 128, 128, 128, 128, 0x08, 0, 0, 0, 0];

    private static byte[] FullReport()
    {
        byte[] report = new byte[78];
        report[0] = 0x31;
        report[1] = 0x01;
        uint crc = DualSenseCRC32.Compute(report, 0, 74, DualSenseCRC32.InputReportSeed);
        report[74] = (byte)crc;
        report[75] = (byte)(crc >> 8);
        report[76] = (byte)(crc >> 16);
        report[77] = (byte)(crc >> 24);
        return report;
    }

    private static List<LogEntry> Capture(Action action)
    {
        ListSink sink = new ListSink();
        ILogSink originalSink = DualSenseClientLogger.Sink;
        DualSenseClientLogger.Sink = sink;
        try
        {
            action();
        }
        finally
        {
            DualSenseClientLogger.Sink = originalSink;
        }

        lock (sink.Entries)
        {
            return sink.Entries.Where(entry => entry.Category is "DualSenseDevice" or "FeatureReader").ToList();
        }
    }

    private sealed class ListSink : ILogSink
    {
        public List<LogEntry> Entries { get; } = new List<LogEntry>();

        public void Write(in LogEntry entry)
        {
            lock (Entries)
            {
                Entries.Add(entry);
            }
        }
    }

    private sealed class FakeHid : IHidDevice
    {
        public bool FailWrites { get; set; }

        public int StateWrites { get; private set; }

        public int CalibrationReads { get; private set; }

        public int FailingCalibrationReads { get; set; }

        public int BlockFromCalibrationRead { get; set; } = int.MaxValue;

        public byte[]? QueuedInput { get; set; }

        public ManualResetEventSlim Blocked { get; } = new ManualResetEventSlim();

        public ManualResetEventSlim Release { get; } = new ManualResetEventSlim();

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
                return "test-bt";
            }
        }

        public bool IsConnected
        {
            get
            {
                return true;
            }
        }

        public int Read(byte[] buffer, int offset, int count, int timeoutMs)
        {
            byte[]? input = QueuedInput;
            if (input is null)
            {
                return 0;
            }

            QueuedInput = null;
            input.CopyTo(buffer, offset);
            return input.Length;
        }

        public Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => Task.FromResult(0);

        public int Write(byte[] buffer, int offset, int count)
        {
            if (FailWrites)
            {
                throw new HidException("test write failure");
            }

            if (buffer[offset] == 0x31)
            {
                StateWrites++;
            }

            return count;
        }

        public byte[] GetFeatureReport(byte reportId, int bufferSize = 64)
        {
            if (reportId != 0x05)
            {
                return [];
            }

            CalibrationReads++;
            if (CalibrationReads >= BlockFromCalibrationRead)
            {
                Blocked.Set();
                Release.Wait(TimeSpan.FromSeconds(10));
            }

            if (CalibrationReads <= FailingCalibrationReads)
            {
                throw new HidException("test feature failure");
            }

            byte[] report = new byte[41];
            report[0] = 0x05;
            return report;
        }

        public void SendFeatureReport(byte[] buffer, int offset, int count)
        {
        }

        public string GetProductName() => "DualSense Test";

        public void Dispose()
        {
        }
    }

    private sealed class FakeInfo : IHidDeviceInfo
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
                return ConnectionType.Bluetooth;
            }
        }
    }
}