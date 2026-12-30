using System.Buffers.Binary;
using DualSenseClient.Controllers.DualSense.Feature;
using DualSenseClient.Controllers.DualSense.Input;
using DualSenseClient.Settings.Sections;
using DualSenseClient.Tests.Controllers.Emulation;

namespace DualSenseClient.Tests.Controllers.DualSense.Input;

[TestFixture]
public sealed class GyroAimingTests
{
    // Raw counts per deg/s without calibration.
    private const double Counts = 16.384;

    private static GyroAiming Aiming(GyroAimingMode mode = GyroAimingMode.Always, int sensitivity = 100,
        int deadzone = 0, bool invertX = false, bool invertY = false, CalibrationInfo? calibration = null) =>
        new GyroAiming(new GyroSettings
        {
            Mode = mode,
            Sensitivity = sensitivity,
            GameDeadzone = deadzone,
            InvertX = invertX,
            InvertY = invertY
        }, calibration);

    private static InputReport Report(double pitchDps = 0, double yawDps = 0, byte rightX = 128, byte rightY = 128,
        byte l2 = 0, bool touching = false)
    {
        byte[] payload = EmulationAdapterTestSupport.NeutralPayload();
        payload[2] = rightX;
        payload[3] = rightY;
        payload[4] = l2;
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(15), (short)Math.Round(pitchDps * Counts));
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(17), (short)Math.Round(yawDps * Counts));
        payload[32] = touching ? (byte)0x01 : (byte)0x80;
        payload[36] = 0x80;
        return EmulationAdapterTestSupport.Report(payload);
    }

    private static (byte X, byte Y) Stick(GyroAiming aiming, InputReport report)
    {
        InputState input = aiming.Apply(report).Input;
        return (input.RightStickX, input.RightStickY);
    }

    // A calibration as a real controller reports it: about 0.061 deg/s per count.
    private static CalibrationInfo Calibration(short speed, short range)
    {
        byte[] raw = new byte[41];
        raw[0] = 0x05;
        foreach (int offset in new[]
                 {
                     7, 11, 15
                 })
        {
            BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(offset), range);
            BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(offset + 2), (short)-range);
        }

        BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(19), speed);
        BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(21), speed);
        return new CalibrationInfo(raw);
    }

    // Turning right is a negative yaw rate, raising the front a positive pitch rate.
    [TestCase(0, -60, 255, 128)]
    [TestCase(0, 60, 0, 128)]
    [TestCase(60, 0, 128, 0)]
    [TestCase(-60, 0, 128, 255)]
    public void Apply_Signs(double pitch, double yaw, int expectedX, int expectedY) =>
        Assert.That(Stick(Aiming(), Report(pitch, yaw)), Is.EqualTo(((byte)expectedX, (byte)expectedY)));

    [Test]
    public void Apply_Inverted_SwapsBothAxes()
    {
        GyroAiming aiming = Aiming(invertX: true, invertY: true);

        Assert.That(Stick(aiming, Report(yawDps: -60)).X, Is.Zero);
        Assert.That(Stick(aiming, Report(60)).Y, Is.EqualTo(255));
    }

    [TestCase(1, 720)]
    [TestCase(100, 60)]
    public void FullDeflectionDps_Ends(int sensitivity, double expected)
    {
        Assert.That(GyroAiming.FullDeflectionDps(sensitivity), Is.EqualTo(expected).Within(1e-9));
        Assert.That(Stick(Aiming(sensitivity: sensitivity), Report(yawDps: -expected)).X, Is.EqualTo(255));
        Assert.That(Stick(Aiming(sensitivity: sensitivity), Report(yawDps: -expected * 0.9)).X, Is.LessThan(255));
    }

    [Test]
    public void FullDeflectionDps_IsGeometric()
    {
        double first = GyroAiming.FullDeflectionDps(10) / GyroAiming.FullDeflectionDps(11);
        double second = GyroAiming.FullDeflectionDps(80) / GyroAiming.FullDeflectionDps(81);

        Assert.That(first, Is.GreaterThan(1).And.EqualTo(second).Within(1e-9));
    }

    [Test]
    public void Apply_IsMonotonicAndStartsSmoothly()
    {
        GyroAiming aiming = Aiming();
        List<int> values = Enumerable.Range(0, 80).Select(dps => (int)Stick(aiming, Report(yawDps: -dps)).X).ToList();

        Assert.That(values, Is.Ordered);
        Assert.That(values[2], Is.InRange(128, 130));
        Assert.That(values[^1], Is.EqualTo(255));
    }

    [TestCase(1.4)]
    [TestCase(0)]
    public void Apply_BelowTheThreshold_ReturnsTheSameReport(double dps)
    {
        InputReport report = Report(yawDps: dps);

        Assert.That(Aiming(deadzone: 30).Apply(report).Input, Is.EqualTo(report.Input));
    }

    [Test]
    public void Apply_WhenMoving_StartsAtTheGameDeadzone()
    {
        (byte x, byte y) = Stick(Aiming(deadzone: 20), Report(yawDps: -2));

        Assert.That(x, Is.InRange(128 + 25, 128 + 28));
        Assert.That(y, Is.EqualTo(128));
    }

    [Test]
    public void Apply_IsRadial()
    {
        (byte x, byte y) = Stick(Aiming(sensitivity: 100), Report(100, -100));

        double radius = Math.Sqrt(Math.Pow((x - 128) / 127.0, 2) + Math.Pow((128 - y) / 128.0, 2));
        Assert.That(radius, Is.EqualTo(1).Within(0.01));
        Assert.That(x - 128, Is.EqualTo(128 - y).Within(1));
    }

    [Test]
    public void Apply_AddsToTheStickAndClampsToTheCircle()
    {
        Assert.That(Stick(Aiming(), Report(yawDps: -15, rightX: 160)).X, Is.GreaterThan(160));

        (byte x, byte y) = Stick(Aiming(), Report(60, rightX: 230));
        Assert.That(Math.Sqrt(Math.Pow((x - 128) / 127.0, 2) + Math.Pow((128 - y) / 128.0, 2)), Is.EqualTo(1).Within(0.01));
    }

    [TestCase(255, 128)]
    [TestCase(0, 128)]
    [TestCase(128, 0)]
    [TestCase(255, 255)]
    public void Apply_StickAtFullDeflection_StaysThere(int x, int y)
    {
        InputReport report = Report(200, 200, (byte)x, (byte)y);

        Assert.That(Stick(Aiming(), report), Is.EqualTo(((byte)x, (byte)y)));
    }

    [Test]
    public void Apply_Off_ReturnsTheSameReport()
    {
        InputReport report = Report(200, 200, l2: 255, touching: true);

        Assert.That(Aiming(GyroAimingMode.Off).Apply(report).Input, Is.EqualTo(report.Input));
        Assert.That(GyroAiming.None.Apply(report).Input, Is.EqualTo(report.Input));
    }

    [TestCase(GyroAimingMode.WhileL2, 25, false, false)]
    [TestCase(GyroAimingMode.WhileL2, 26, false, true)]
    [TestCase(GyroAimingMode.WhileTouchpad, 255, false, false)]
    [TestCase(GyroAimingMode.WhileTouchpad, 0, true, true)]
    [TestCase(GyroAimingMode.Always, 0, false, true)]
    public void Apply_ActivationModes(GyroAimingMode mode, int l2, bool touching, bool moves)
    {
        GyroAiming aiming = Aiming(mode);

        byte x = Stick(aiming, Report(yawDps: -30, l2: (byte)l2, touching: touching)).X;

        Assert.That(x > 128, Is.EqualTo(moves));
        // Stateless: the next report without the activation is neutral again.
        if (mode != GyroAimingMode.Always)
        {
            Assert.That(Stick(aiming, Report(yawDps: -30)).X, Is.EqualTo(128));
        }
    }

    [Test]
    public void Apply_MotionValuesAreUntouched()
    {
        InputReport report = Report(30, -30);

        Assert.That(Aiming().Apply(report).Motion, Is.EqualTo(report.Motion));
    }

    [Test]
    public void Calibration_ChangesTheScale()
    {
        InputReport report = Report(yawDps: -30);

        // 540 / 8850 is nominal; a fifth more speed is a fifth more movement.
        int nominal = Stick(Aiming(calibration: Calibration(540, 8847)), report).X;
        int faster = Stick(Aiming(calibration: Calibration(648, 8847)), report).X;

        Assert.That(nominal, Is.EqualTo(Stick(Aiming(), report).X).Within(1));
        Assert.That(faster, Is.GreaterThan(nominal + 8));
    }

    [TestCase(540, 0)]
    [TestCase(540, 100)]
    [TestCase(10, 8847)]
    [TestCase(0, 8847)]
    public void Calibration_Implausible_FallsBackToNominal(int speed, int range)
    {
        InputReport report = Report(yawDps: -30);

        Assert.That(Stick(Aiming(calibration: Calibration((short)speed, (short)range)), report),
            Is.EqualTo(Stick(Aiming(), report)));
    }

    [Test]
    public void Calibration_Invalid_FallsBackToNominal()
    {
        InputReport report = Report(yawDps: -30);

        Assert.That(Stick(Aiming(calibration: new CalibrationInfo([])), report), Is.EqualTo(Stick(Aiming(), report)));
    }
}