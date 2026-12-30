using System.Collections.Concurrent;
using System.Diagnostics;
using DualSenseClient.Controllers.Devices;
using DualSenseClient.Controllers.DualSense.Audio;
using DualSenseClient.Controllers.DualSense.Output;
using DualSenseClient.Hid;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.Controllers.DualSense.Audio;

/// <summary>
/// Playback over a Bluetooth controller; no audio engine is needed there.
/// </summary>
[TestFixture]
public sealed class HapticPatternPlayerTests
{
    private FakeHid _hid = null!;

    private DualSenseDevice _device = null!;

    private HapticPatternPlayer _player = null!;

    private ManualResetEventSlim _finished = null!;

    [SetUp]
    public void Setup()
    {
        _hid = new FakeHid();
        _device = new DualSenseDevice(_hid, new Info());
        _player = new HapticPatternPlayer(_device, new DualSenseAudioEndpointFinder(null!), null!);
        _finished = new ManualResetEventSlim();
        _player.Finished += (_, _) => _finished.Set();
    }

    [TearDown]
    public void TearDown()
    {
        _player.Dispose();
        _device.Dispose();
        _hid.Dispose();
        _finished.Dispose();
    }

    private static HapticPattern LeftOnly(int durationMs) => new HapticPattern
    {
        Steps =
        [
            new HapticStep
            {
                DurationMs = durationMs,
                Right = 0
            }
        ]
    };

    private List<byte[]> HapticFrames() => _hid.Writes.Where(write => write[0] == 0x32 && write[2] == 0x91).ToList();

    private static void WaitFor(Func<bool> condition)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (!condition() && waited.Elapsed < TimeSpan.FromSeconds(5))
        {
            Thread.Sleep(2);
        }

        Assert.That(condition(), Is.True);
    }

    [Test]
    public void Play_SendsThePattern_EndsInSilence_AndReturnsTheLane()
    {
        object forwarder = new object();
        _device.AudioLane.TryEnter(forwarder, AudioPriority.Forwarder);

        _player.Play(LeftOnly(100), 100);
        Assert.That(_device.AudioLane.ActivePriority, Is.EqualTo(AudioPriority.SpecialAction));
        Assert.That(_finished.Wait(TimeSpan.FromSeconds(5)), Is.True);

        List<byte[]> frames = HapticFrames();
        byte[][] payloads = frames.Select(frame => frame[10..74]).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(payloads.Any(p => p.Where((_, i) => i % 2 == 0).Any(b => Math.Abs((int)(sbyte)b) > 100)), Is.True, "left");
            Assert.That(payloads.SelectMany(p => p.Where((_, i) => i % 2 == 1)), Is.All.Zero, "right");
            Assert.That(payloads[^1], Is.All.Zero);
            Assert.That(_device.AudioLane.IsActive(forwarder), Is.True);
            Assert.That(_player.IsPlaying, Is.False);
        });
    }

    [Test]
    public void Play_LeavesTheAudioRouteAndVolumesAlone()
    {
        const ValidFlags route = ValidFlags.AllowSpeakerVolume | ValidFlags.AllowHeadphoneVolume | ValidFlags.AllowAudioControl;

        _player.Play(LeftOnly(60), 100);
        Assert.That(_finished.Wait(TimeSpan.FromSeconds(5)), Is.True);

        Assert.That(_hid.Writes.Any(write => write[0] == 0x32 && write[2] == 0x90 && write[3] == 0x3F), Is.True, "primed");
        foreach (byte[] write in _hid.Writes)
        {
            int? state = write[0] switch
            {
                0x31 => 3,
                0x32 when write[2] == 0x90 && write[3] == 0x3F => 4,
                _ => null
            };
            if (state is { } offset)
            {
                Assert.That((ValidFlags)write[offset] & route, Is.EqualTo((ValidFlags)0), BitConverter.ToString(write, 0, 8));
            }
        }
    }

    [Test]
    public void Stop_And_Dispose_EndTheWriterAtOnce([Values] bool dispose)
    {
        _player.Play(LeftOnly(5000), 100);
        WaitFor(() => HapticFrames().Count > 10);

        if (dispose)
        {
            _player.Dispose();
        }
        else
        {
            _player.Stop();
        }

        WaitFor(() => !_player.IsWriterActive);
        int frames = HapticFrames().Count;
        Thread.Sleep(50);

        Assert.That(HapticFrames(), Has.Count.EqualTo(frames));
        Assert.That(_device.AudioLane.ActivePriority, Is.Null);
    }

    [Test]
    public void Play_Again_StartsOver()
    {
        _player.Play(LeftOnly(5000), 100);
        WaitFor(() => HapticFrames().Count > 10);

        _player.Play(LeftOnly(100), 100);

        Assert.That(_finished.Wait(TimeSpan.FromSeconds(3)), Is.True);
        Assert.That(_player.IsPlaying, Is.False);
    }

    [Test]
    public void LinkLoss_EndsTheWriter()
    {
        _player.Play(LeftOnly(5000), 100);
        WaitFor(() => HapticFrames().Count > 0);

        _hid.FailReads = true;

        Assert.That(_finished.Wait(TimeSpan.FromSeconds(5)), Is.True);
        WaitFor(() => !_player.IsWriterActive);
    }

    private sealed class FakeHid : IHidDevice
    {
        private readonly ConcurrentQueue<byte[]> _writes = new ConcurrentQueue<byte[]>();

        public volatile bool FailReads;

        public IReadOnlyList<byte[]> Writes
        {
            get
            {
                return _writes.ToArray();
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
                return "test-bt";
            }
        }

        public bool IsConnected
        {
            get
            {
                return !FailReads;
            }
        }

        public int Read(byte[] buffer, int offset, int count, int timeoutMs) =>
            FailReads ? throw new HidException("test link loss") : 0;

        public Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => Task.FromResult(0);

        public int Write(byte[] buffer, int offset, int count)
        {
            _writes.Enqueue(buffer.AsSpan(offset, count).ToArray());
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

    private sealed class Info : IHidDeviceInfo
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
                return ConnectionType.Bluetooth;
            }
        }
    }
}