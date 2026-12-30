using System.Collections.Concurrent;
using DualSenseClient.Controllers;
using DualSenseClient.Controllers.Devices;
using DualSenseClient.Hid;

namespace DualSenseClient.Tests.Controllers;

[TestFixture]
public sealed class ControllerScannerRetryTests
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Long enough for several watcher polls, for asserting that nothing happens.
    /// </summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(250);

    private const int PollMs = 20;

    private FakeEnumerator _enumerator = null!;
    private ManualTimeProvider _time = null!;
    private ControllerScanner _scanner = null!;
    private ConcurrentQueue<IControllerDevice> _connected = null!;

    [SetUp]
    public void Setup()
    {
        _enumerator = new FakeEnumerator();
        _time = new ManualTimeProvider();
        _scanner = new ControllerScanner(_enumerator, _time);
        _connected = new ConcurrentQueue<IControllerDevice>();
        _scanner.ControllerConnected += (_, e) => _connected.Enqueue(e.Controller!);
    }

    [TearDown]
    public void TearDown()
    {
        _scanner.Dispose();
        _enumerator.Dispose();
        foreach (IControllerDevice device in _connected)
        {
            device.Dispose();
        }
    }

    [Test]
    public void FailedOpen_IsRetriedAfterTheBackOff()
    {
        _enumerator.OpenFailures = 1;
        _scanner.StartWatching(PollMs);
        _enumerator.Add("pad");

        WaitForTimers(1);
        Thread.Sleep(Quiet);
        Assert.That(_connected, Is.Empty);
        Assert.That(_time.Timers[0].Due, Is.EqualTo(TimeSpan.FromSeconds(1)));

        _time.Timers[0].Fire();

        Assert.That(SpinWait.SpinUntil(() => !_connected.IsEmpty, WaitLimit), Is.True);
        Thread.Sleep(Quiet);
        Assert.That(_connected, Has.Count.EqualTo(1));
    }

    [Test]
    public void RepeatedFailure_BacksOffUpToThirtySeconds()
    {
        _enumerator.OpenFailures = int.MaxValue;
        _scanner.StartWatching(PollMs);
        _enumerator.Add("pad");
        int[] expected = [1, 2, 4, 8, 16, 30, 30];

        for (int i = 0; i < expected.Length; i++)
        {
            WaitForTimers(i + 1);
            Thread.Sleep(Quiet);
            Assert.That(_enumerator.Opens, Is.EqualTo(i + 1), "no retry before the timer fires");
            Assert.That(_time.Timers[i].Due, Is.EqualTo(TimeSpan.FromSeconds(expected[i])));
            _time.Timers[i].Fire();
        }
    }

    [Test]
    public void FailureInInitialScan_IsRetriedOnceWatching()
    {
        _enumerator.OpenFailures = 1;
        _enumerator.Add("pad");
        Assert.That(_scanner.Scan(), Is.Empty);

        _scanner.StartWatching(PollMs);

        Assert.That(SpinWait.SpinUntil(() => !_connected.IsEmpty, WaitLimit), Is.True);
    }

    [Test]
    public void DeviceAppearingBetweenScanAndWatching_IsReported()
    {
        Assert.That(_scanner.Scan(), Is.Empty);
        _enumerator.Add("pad");

        _scanner.StartWatching(PollMs);

        Assert.That(SpinWait.SpinUntil(() => !_connected.IsEmpty, WaitLimit), Is.True);
    }

    [Test]
    public void OpenController_IsNotReportedAgain()
    {
        _enumerator.Add("scanned");
        using IControllerDevice scanned = _scanner.Scan().Single();
        _scanner.StartWatching(PollMs);
        _enumerator.Add("watched");
        Assert.That(SpinWait.SpinUntil(() => !_connected.IsEmpty, WaitLimit), Is.True);

        _scanner.StopWatching();
        _scanner.StartWatching(PollMs);
        Thread.Sleep(Quiet);

        Assert.That(_connected.Select(device => device.Info.Path), Is.EqualTo(new[]
        {
            "watched"
        }));
    }

    [Test]
    public void StopWatching_CancelsTheRetry()
    {
        _enumerator.OpenFailures = int.MaxValue;
        _scanner.StartWatching(PollMs);
        _enumerator.Add("pad");
        WaitForTimers(1);

        _scanner.StopWatching();

        Assert.That(_time.Timers[0].Disposed, Is.True);
        _time.Timers[0].Fire();
        Assert.That(_enumerator.Invalidations, Is.Zero);
    }

    private void WaitForTimers(int count) =>
        Assert.That(SpinWait.SpinUntil(() => _time.Timers.Count >= count, WaitLimit), Is.True, $"retry {count} was never scheduled");

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly ConcurrentQueue<ManualTimer> _timers = new ConcurrentQueue<ManualTimer>();

        public IReadOnlyList<ManualTimer> Timers
        {
            get
            {
                return _timers.ToArray();
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ManualTimer timer = new ManualTimer(() => callback(state), dueTime);
            _timers.Enqueue(timer);
            return timer;
        }
    }

    private sealed class ManualTimer(Action callback, TimeSpan due) : ITimer
    {
        public TimeSpan Due
        {
            get
            {
                return due;
            }
        }

        public bool Disposed { get; private set; }

        public void Fire()
        {
            if (!Disposed)
            {
                callback();
            }
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => false;

        public void Dispose() => Disposed = true;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// The real watcher over an in-memory device list, with opens that can be made to fail.
    /// </summary>
    private sealed class FakeEnumerator : IHidDeviceEnumerator
    {
        private readonly ConcurrentDictionary<string, IHidDeviceInfo> _present = new ConcurrentDictionary<string, IHidDeviceInfo>();
        private readonly HidDeviceEnumerator _inner;
        private int _opens;
        private int _invalidations;

        public FakeEnumerator()
        {
            _inner = new HidDeviceEnumerator((_, _) => _present.Values.ToList());
        }

        public int OpenFailures { get; set; }

        public int Opens
        {
            get
            {
                return Volatile.Read(ref _opens);
            }
        }

        public int Invalidations
        {
            get
            {
                return Volatile.Read(ref _invalidations);
            }
        }

        public void Add(string path) => _present[path] = new FakeHidDeviceInfo(path);

        public IHidDevice OpenDevice(string path) =>
            Interlocked.Increment(ref _opens) <= OpenFailures ? throw new HidException("test open failure") : new SilentHidDevice();

        public IReadOnlyList<IHidDeviceInfo> Enumerate(ushort? vendorId = null, ushort? productId = null) => _inner.Enumerate(vendorId, productId);

        public IReadOnlyList<IHidDeviceInfo> Enumerate(IEnumerable<(ushort VendorId, ushort ProductId)> deviceIds) => _present.Values.ToList();

        public IReadOnlyList<IHidDeviceInfo> EnumerateIncludingExcluded(ushort? vendorId = null, ushort? productId = null) =>
            Enumerate(vendorId, productId);

        public void StartWatching(int intervalMs = 1000) => _inner.StartWatching(intervalMs);

        public void StartWatching(IEnumerable<(ushort VendorId, ushort ProductId)> deviceIds, int intervalMs = 1000,
            IReadOnlyCollection<string>? handledPaths = null) => _inner.StartWatching(deviceIds, intervalMs, handledPaths);

        public void StopWatching() => _inner.StopWatching();

        public void InvalidateDevice(string devicePath)
        {
            Interlocked.Increment(ref _invalidations);
            _inner.InvalidateDevice(devicePath);
        }

        public void ExcludeDevice(string path) => _inner.ExcludeDevice(path);

        public void RemoveExcludedDevice(string path) => _inner.RemoveExcludedDevice(path);

        public event EventHandler<DeviceConnectionEventArgs>? DeviceConnected
        {
            add
            {
                _inner.DeviceConnected += value;
            }
            remove
            {
                _inner.DeviceConnected -= value;
            }
        }

        public event EventHandler<DeviceConnectionEventArgs>? DeviceDisconnected
        {
            add
            {
                _inner.DeviceDisconnected += value;
            }
            remove
            {
                _inner.DeviceDisconnected -= value;
            }
        }

        public void Dispose() => _inner.Dispose();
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

        public int Read(byte[] buffer, int offset, int count, int timeoutMs)
        {
            Thread.Sleep(5);
            return 0;
        }

        public Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => Task.FromResult(0);

        public int Write(byte[] buffer, int offset, int count) => count;

        public byte[] GetFeatureReport(byte reportId, int bufferSize = 64) => [];

        public void SendFeatureReport(byte[] buffer, int offset, int count)
        {
        }

        public string GetProductName() => "DualSense Test";

        public void Dispose()
        {
        }
    }

    private sealed class FakeHidDeviceInfo(string path) : IHidDeviceInfo
    {
        public string Path
        {
            get
            {
                return path;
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
                return ConnectionType.Usb;
            }
        }
    }
}