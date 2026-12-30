using System.Buffers.Binary;
using DualSenseClient.Controllers.DualSense.Input;
using DualSenseClient.Controllers.Emulation;
using DualSenseClient.Emulation.Devices.DualShock4;
using DualSenseClient.Emulation.Devices.Xbox360;
using DualSenseClient.Hid;
using DualSenseClient.Settings.Sections;
using PhysicalDevice = DualSenseClient.Controllers.Devices.DualSenseDevice;
using VirtualDevice = DualSenseClient.Emulation.Devices.DualSense.DualSenseDevice;
using VirtualIdentity = DualSenseClient.Emulation.Devices.DualSense.DualSenseIdentity;

namespace DualSenseClient.Tests.Controllers.Emulation;

/// <summary>
/// Every persona receives the sticks as adjusted by the slot.
/// </summary>
[TestFixture]
public sealed class StickAdjustmentPersonaTests
{
    private PhysicalDevice _physical = null!;

    private VirtualControllerSlot _slot = null!;

    private byte[] _raw = null!;

    private InputReport _report;

    [SetUp]
    public void Setup()
    {
        _physical = new PhysicalDevice(new SilentHid(), new Info());
        Profile profile = new Profile();
        profile.Sticks.Left.Deadzone = 50;
        _physical.ApplyProfile(profile);
        _slot = new VirtualControllerSlot(_physical);

        // Left stick just off centre, well inside the deadzone.
        byte[] payload = EmulationAdapterTestSupport.NeutralPayload();
        payload[0] = 150;
        payload[2] = 150;
        _raw = EmulationAdapterTestSupport.RawReport(0);
        payload.AsSpan(0, 8).CopyTo(_raw.AsSpan(1));
        _report = EmulationAdapterTestSupport.Report(payload, _raw);
    }

    [TearDown]
    public void TearDown() => _physical.Dispose();

    [TestCase(false)]
    [TestCase(true)]
    public void DualSense_ReceivesAdjustedSticks(bool remapped)
    {
        VirtualDevice persona = new VirtualDevice(new VirtualIdentity());
        VirtualDualSenseController controller = new VirtualDualSenseController(persona, new RecordingDualSenseOutputs(), false);
        if (remapped)
        {
            controller.ButtonMappings = VirtualInputMapper.DualSenseTable([
                new ButtonMappingEntry
                {
                    Keys = ["Cross"],
                    Targets = ["Square"]
                }
            ]);
        }

        Assert.That(controller.ShouldUseRaw, Is.EqualTo(!remapped));
        _slot.Virtual = controller;

        _slot.PushInput(_report);
        byte[] served = EmulationAdapterTestSupport.Pull(persona, 64);

        Assert.That(served[1], Is.EqualTo(128));
        Assert.That(served[3], Is.EqualTo(150));
        Assert.That(_raw[1], Is.EqualTo(150));
    }

    [Test]
    public void DualShock4_ReceivesAdjustedSticks()
    {
        DualShock4Device persona = new DualShock4Device(new DualShock4Identity());
        _slot.Virtual = new VirtualDualShock4Controller(persona, new RecordingDualSenseOutputs());

        _slot.PushInput(_report);
        byte[] served = EmulationAdapterTestSupport.Pull(persona, 64);

        Assert.That(served[1], Is.EqualTo(128));
        Assert.That(served[3], Is.EqualTo(150));
    }

    [Test]
    public void Xbox360_ReceivesAdjustedSticks()
    {
        Xbox360Device persona = new Xbox360Device(new Xbox360Identity());
        _slot.Virtual = new VirtualXbox360Controller(persona, new RecordingDualSenseOutputs());

        _slot.PushInput(_report);
        byte[] served = EmulationAdapterTestSupport.Pull(persona, 20);

        Assert.That(BinaryPrimitives.ReadInt16LittleEndian(served.AsSpan(6)), Is.EqualTo(VirtualInputMapper.X360Axis(128)));
        Assert.That(BinaryPrimitives.ReadInt16LittleEndian(served.AsSpan(10)), Is.EqualTo(VirtualInputMapper.X360Axis(150)));
    }

    // Gyro aiming uses the same slot: every persona gets the moved right stick.
    [TestCase("DualSense")]
    [TestCase("DualShock4")]
    [TestCase("Xbox360")]
    public void Persona_ReceivesGyroAiming_UntilItIsSwitchedOff(string kind)
    {
        Profile aim = new Profile
        {
            Gyro = new GyroSettings
            {
                Mode = GyroAimingMode.Always,
                Sensitivity = 100
            }
        };
        _physical.ApplyProfile(aim);
        byte[] payload = EmulationAdapterTestSupport.NeutralPayload();
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(17), -2000);
        InputReport turning = EmulationAdapterTestSupport.Report(payload);

        VirtualDevice dualSense = new VirtualDevice(new VirtualIdentity());
        DualShock4Device ds4 = new DualShock4Device(new DualShock4Identity());
        Xbox360Device xbox = new Xbox360Device(new Xbox360Identity());
        _slot.Virtual = kind switch
        {
            "DualSense" => new VirtualDualSenseController(dualSense, new RecordingDualSenseOutputs(), false),
            "DualShock4" => new VirtualDualShock4Controller(ds4, new RecordingDualSenseOutputs()),
            _ => new VirtualXbox360Controller(xbox, new RecordingDualSenseOutputs())
        };

        int RightX()
        {
            _slot.PushInput(turning);
            return kind switch
            {
                "DualSense" => EmulationAdapterTestSupport.Pull(dualSense, 64)[3],
                "DualShock4" => EmulationAdapterTestSupport.Pull(ds4, 64)[3],
                _ => BinaryPrimitives.ReadInt16LittleEndian(EmulationAdapterTestSupport.Pull(xbox, 20).AsSpan(10))
            };
        }

        int moved = RightX();
        _physical.ApplyProfile(new Profile());
        int released = RightX();

        Assert.That(moved, Is.EqualTo(kind == "Xbox360" ? VirtualInputMapper.X360Axis(255) : 255));
        Assert.That(released, Is.EqualTo(kind == "Xbox360" ? VirtualInputMapper.X360Axis(128) : 128));
        Assert.That(turning.Motion.GyroY, Is.EqualTo(-2000));
    }

    private sealed class SilentHid : IHidDevice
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
                return ConnectionType.Bluetooth;
            }
        }
    }
}