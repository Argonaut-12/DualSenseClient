using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Avalonia.Threading;
using DualSenseClient.Controllers.Devices;
using DualSenseClient.Core.Models;
using DualSenseClient.GUI.ViewModels;
using DualSenseClient.Hid;
using DualSenseClient.Settings;

namespace DualSenseClient.Tests.GUI.ViewModels;

/// <summary>
/// Stick calibration from the buttons to the saved file, with reports arriving through the
/// device's read loop.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class StickCalibrationViewModelTests
{
    private static readonly ControllerKey Key = ControllerKey.From("AA:BB:CC:DD:EE:FF", "test");

    private string _tempDir = null!;

    private FeedingHid _hid = null!;

    private DualSenseDevice _device = null!;

    private StickCalibrationViewModel _viewModel = null!;

    [SetUp]
    public void Setup()
    {
        // The dispatcher belongs to whichever thread touched it first.
        if (!Dispatcher.UIThread.CheckAccess())
        {
            typeof(Dispatcher).GetMethod("ResetForUnitTests", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        }

        _tempDir = Path.Combine(Path.GetTempPath(), $"StickCalibration_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _hid = new FeedingHid();
        _device = new DualSenseDevice(_hid, new Info());
        _viewModel = new StickCalibrationViewModel(Store());
        _viewModel.Attach(_device, Key);
    }

    [TearDown]
    public void TearDown()
    {
        _viewModel.Cancel();
        _device.Dispose();
        _hid.Dispose();
        try
        {
            Directory.Delete(_tempDir, true);
        }
        catch (IOException)
        {
            // cleanup best-effort
        }
    }

    private ControllerInfoService Store() => new ControllerInfoService(controllersPath: Path.Combine(_tempDir, "controllers.json"));

    [Test]
    public void Finish_AfterRestAndRotation_SavesAppliesAndReloads()
    {
        bool enabled = false;
        _viewModel.FinishCommand.CanExecuteChanged += (_, _) => enabled = _viewModel.FinishCommand.CanExecute(null);

        CaptureFullRange();
        Pump(() => enabled);
        Assert.That(_viewModel.FinishCommand.CanExecute(null), Is.True);

        _viewModel.FinishCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsCapturing, Is.False);
            Assert.That(_viewModel.Instruction, Does.Contain("CustomizationPage.Sticks.Calibration.Saved"));
            Assert.That(_viewModel.ResetCommand.CanExecute(null), Is.True);
            Assert.That(_device.StickAdjustment.Left.IsNeutral, Is.False);
            Assert.That(_device.StickAdjustment.Right.IsNeutral, Is.False);
            Assert.That(Store().GetStickCalibration(Key)?.Left?.CenterX, Is.InRange(128, 129));
            Assert.That(Store().GetStickCalibration(Key)?.Right?.CenterY, Is.InRange(125, 126));
            Assert.That(Store().GetStickCalibration(Key)?.Right?.MaxX, Is.EqualTo(255));
        });
    }

    [Test]
    public void Cancel_And_ControllerLost_SaveNothing([Values] bool lost)
    {
        CaptureFullRange();

        if (lost)
        {
            _viewModel.Attach(null, ControllerKey.From(null, null));
        }
        else
        {
            _viewModel.CancelCommand.Execute(null);
        }

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsCapturing, Is.False);
            Assert.That(_viewModel.FinishCommand.CanExecute(null), Is.False);
            Assert.That(Store().GetStickCalibration(Key), Is.Null);
        });
    }

    [Test]
    public void Attach_SameControllerAgain_CancelsTheCapture()
    {
        CaptureFullRange();

        _viewModel.Attach(_device, Key);

        Assert.That(_viewModel.IsCapturing, Is.False);
        Assert.That(_viewModel.StartCommand.CanExecute(null), Is.True);
    }

    [Test]
    public void Reset_RemovesTheSavedCalibration()
    {
        CaptureFullRange();
        _viewModel.FinishCommand.Execute(null);

        _viewModel.ResetCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(Store().GetStickCalibration(Key), Is.Null);
            Assert.That(_device.StickAdjustment.Left.IsNeutral, Is.True);
            Assert.That(_viewModel.Instruction, Does.Contain("CustomizationPage.Sticks.Calibration.None"));
        });
    }

    /// <summary>
    /// Start, rest with the flicker of a real pad, then both sticks to every end.
    /// </summary>
    private void CaptureFullRange()
    {
        _viewModel.StartCommand.Execute(null);
        for (int i = 0; i < 300; i++)
        {
            _hid.Send((byte)(128 + i % 2), 128, 129, (byte)(125 + i % 2));
        }

        _hid.Send(0, 128, 0, 128);
        _hid.Send(255, 128, 255, 128);
        _hid.Send(128, 0, 128, 0);
        _hid.Send(128, 255, 128, 255);

        Stopwatch waited = Stopwatch.StartNew();
        while (_device.InputReport?.Input.LeftStickY != 255 || !_hid.IsDrained)
        {
            Assert.That(waited.Elapsed, Is.LessThan(TimeSpan.FromSeconds(10)), "reports not read");
            Thread.Sleep(1);
        }

        Thread.Sleep(50);
    }

    private static void Pump(Func<bool> done)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (!done() && waited.Elapsed < TimeSpan.FromSeconds(5))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(1);
        }
    }

    private sealed class FeedingHid : IHidDevice
    {
        private readonly ConcurrentQueue<byte[]> _reports = new ConcurrentQueue<byte[]>();

        public bool IsDrained
        {
            get
            {
                return _reports.IsEmpty;
            }
        }

        public void Send(byte leftX, byte leftY, byte rightX, byte rightY)
        {
            byte[] report = new byte[64];
            report[0] = 0x01;
            report[1] = leftX;
            report[2] = leftY;
            report[3] = rightX;
            report[4] = rightY;
            _reports.Enqueue(report);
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

        public int Read(byte[] buffer, int offset, int count, int timeoutMs)
        {
            if (!_reports.TryDequeue(out byte[]? report))
            {
                return 0;
            }

            report.CopyTo(buffer, offset);
            return report.Length;
        }

        public Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => Task.FromResult(0);

        public int Write(byte[] buffer, int offset, int count) => count;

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