using System.Collections.Concurrent;
using DualSenseClient.Controllers.Devices;
using DualSenseClient.Controllers.DualSense.Audio;
using DualSenseClient.GUI.ViewModels;
using DualSenseClient.Hid;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.GUI.ViewModels;

[TestFixture]
public sealed class HapticPatternsViewModelTests
{
    private string _tempDir = null!;

    private FakePlayer _player = null!;

    private HapticPatternsViewModel _viewModel = null!;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"HapticViewModel_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _player = new FakePlayer();
        _viewModel = new HapticPatternsViewModel(Store(), _ => _player);
    }

    [TearDown]
    public void TearDown()
    {
        _viewModel.Leave();
        _player.Dispose();
        try
        {
            Directory.Delete(_tempDir, true);
        }
        catch (IOException)
        {
            // cleanup best-effort
        }
    }

    private HapticPatternService Store() => new HapticPatternService(Path.Combine(_tempDir, "haptic_patterns.json"));

    [Test]
    public void BuiltIn_CannotBeEditedOrDeleted()
    {
        HapticPatternEditorViewModel editor = _viewModel.Editor;
        int duration = editor.Steps[0].DurationMs;

        editor.Steps[0].DurationMs = 500;
        editor.Steps[0].Left = 1;
        editor.Repeat = 5;

        Assert.Multiple(() =>
        {
            Assert.That(editor.IsReadOnly, Is.True);
            Assert.That(editor.Steps[0].DurationMs, Is.EqualTo(duration));
            Assert.That(editor.Steps[0].Left, Is.EqualTo(100));
            Assert.That(editor.Repeat, Is.EqualTo(1));
            Assert.That(editor.AddStepCommand.CanExecute(null), Is.False);
            Assert.That(editor.Steps[0].RemoveCommand.CanExecute(null), Is.False);
            Assert.That(_viewModel.DeleteCommand.CanExecute(null), Is.False);
        });
    }

    [Test]
    public void Duplicate_SelectsAnEditableCopy_WithAUniqueName()
    {
        _viewModel.DuplicateCommand.Execute(null);
        _viewModel.SelectedOption = _viewModel.Options[0];
        _viewModel.DuplicateCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Editor.IsReadOnly, Is.False);
            Assert.That(_viewModel.Options.Select(o => o.Name), Is.Unique);
            Assert.That(Store().GetAll(), Has.Count.EqualTo(10));
        });
    }

    [Test]
    public void Limits_StopStepsRepeatsAndDurations()
    {
        _viewModel.NewCommand.Execute(null);
        HapticPatternEditorViewModel editor = _viewModel.Editor;
        while (editor.AddStepCommand.CanExecute(null))
        {
            editor.AddStepCommand.Execute(null);
        }

        Assert.That(editor.Steps, Has.Count.EqualTo(16));

        editor.Repeat = 20;
        Assert.That(editor.Repeat, Is.EqualTo(6), "16 steps of 100 ms");

        editor.Steps[0].DurationMs = 5000;
        Assert.Multiple(() =>
        {
            Assert.That(editor.Draft.TotalMs, Is.LessThanOrEqualTo(HapticPattern.MaxTotalMs));
            Assert.That(editor.Steps[0].DurationMs, Is.EqualTo(166));
            Assert.That(editor.Steps[0].DuplicateCommand.CanExecute(null), Is.False);
        });
    }

    [Test]
    public void Switching_KeepsEveryPatternsValues()
    {
        _viewModel.NewCommand.Execute(null);
        HapticPatternOption first = _viewModel.SelectedOption!;
        _viewModel.Editor.Steps[0].DurationMs = 700;
        _viewModel.Editor.Steps[0].ShapeIndex = 2;
        _viewModel.Editor.Steps[0].ShapeIndex = -1;
        _viewModel.NewCommand.Execute(null);
        _viewModel.Editor.Steps[0].DurationMs = 40;

        _viewModel.SelectedOption = first;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Editor.Steps[0].DurationMs, Is.EqualTo(700));
            Assert.That(_viewModel.Editor.Steps[0].ShapeIndex, Is.EqualTo(2));
            Assert.That(Store().Find(first.Id)?.Steps[0].DurationMs, Is.EqualTo(700));
        });
    }

    [Test]
    public void Steps_MoveDuplicateRemove_AndDeleteThePattern()
    {
        _viewModel.NewCommand.Execute(null);
        HapticPatternEditorViewModel editor = _viewModel.Editor;
        editor.Steps[0].DurationMs = 200;
        editor.AddStepCommand.Execute(null);

        editor.Steps[1].MoveUpCommand.Execute(null);
        editor.Steps[1].DuplicateCommand.Execute(null);
        editor.Steps[0].RemoveCommand.Execute(null);
        _viewModel.Flush();

        Assert.That(editor.Draft.Steps.Select(s => s.DurationMs), Is.EqualTo(new[]
        {
            200, 200
        }));
        Assert.That(editor.Steps[1].LeftName, Does.Contain("Step.LeftName"));

        _viewModel.DeleteCommand.Execute(null);
        Assert.That(Store().GetAll(), Has.Count.EqualTo(8));
        Assert.That(_viewModel.SelectedOption, Is.EqualTo(_viewModel.Options[^1]));
    }

    [Test]
    public void Play_NeedsAController_PlaysUnsavedEdits_AndLeavingStops()
    {
        Assert.That(_viewModel.PlayCommand.CanExecute(null), Is.False);
        FakeHid hid = new FakeHid();
        using DualSenseDevice device = new DualSenseDevice(hid, new Info());
        _viewModel.Attach(device);
        _viewModel.NewCommand.Execute(null);
        _viewModel.Editor.Steps[0].DurationMs = 300;

        _viewModel.PlayCommand.Execute(null);

        Assert.That(_player.Played?.Steps[0].DurationMs, Is.EqualTo(300));
        Assert.That(_viewModel.StopCommand.CanExecute(null), Is.True);

        _viewModel.Leave();
        Assert.Multiple(() =>
        {
            Assert.That(_player.IsPlaying, Is.False);
            Assert.That(_viewModel.StopCommand.CanExecute(null), Is.False);
        });

        _viewModel.Attach(null);
        Assert.That(_player.Disposed, Is.True);
        hid.Dispose();
    }

    private sealed class FakePlayer : IHapticPatternPlayer
    {
        public event EventHandler? Finished
        {
            add { }
            remove { }
        }

        public HapticPattern? Played { get; private set; }

        public bool IsPlaying { get; private set; }

        public bool Disposed { get; private set; }

        public void Play(HapticPattern pattern, int strength)
        {
            Played = pattern;
            IsPlaying = true;
        }

        public void Stop() => IsPlaying = false;

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeHid : IHidDevice
    {
        private readonly ConcurrentQueue<byte[]> _writes = new ConcurrentQueue<byte[]>();

        public volatile bool FailReads = false;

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