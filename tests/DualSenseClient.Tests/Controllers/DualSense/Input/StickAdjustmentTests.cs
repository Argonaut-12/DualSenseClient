using DualSenseClient.Controllers.DualSense.Input;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.Controllers.DualSense.Input;

[TestFixture]
public sealed class StickAdjustmentTests
{
    private static readonly StickCalibrationSide OffCentre = new StickCalibrationSide
    {
        CenterX = 140,
        CenterY = 118,
        MinX = 12,
        MaxX = 240,
        MinY = 6,
        MaxY = 250
    };

    private static StickSideAdjustment Side(int deadzone, int sensitivity, StickCalibrationSide? calibration = null) =>
        new StickSideAdjustment(deadzone, sensitivity, calibration);

    private static InputReport Report(byte stick, byte[]? raw)
    {
        byte[] buffer = new byte[64];
        buffer.AsSpan(0, 4).Fill(stick);
        buffer[4] = 77;
        buffer[7] = 0x28;
        return new InputReport(buffer, 0, raw);
    }

    [Test]
    public void Neutral_PassesTheReportThrough_WithoutAllocation()
    {
        byte[] raw = new byte[64];
        InputReport report = Report(200, raw);
        StickAdjustment none = StickAdjustment.None;
        none.Apply(report);

        long before = GC.GetAllocatedBytesForCurrentThread();
        InputReport result = none.Apply(report);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Multiple(() =>
        {
            Assert.That(allocated, Is.Zero);
            Assert.That(result.UsbRaw64, Is.SameAs(raw));
            Assert.That(result.Input, Is.EqualTo(report.Input));
        });
    }

    [Test]
    public void Apply_CopiesTheRawImage_AndChangesOnlyTheStickBytes()
    {
        byte[] raw = Enumerable.Range(0, 64).Select(i => (byte)(200 + i % 50)).ToArray();
        byte[] original = (byte[])raw.Clone();
        InputReport report = Report(200, raw);

        InputReport result = new StickAdjustment(Side(0, 100), Side(10, 0)).Apply(report);

        Assert.Multiple(() =>
        {
            Assert.That(raw, Is.EqualTo(original), "shared array");
            Assert.That(result.UsbRaw64, Is.Not.SameAs(raw));
            Assert.That(result.UsbRaw64![0], Is.EqualTo(original[0]));
            Assert.That(result.UsbRaw64[5..], Is.EqualTo(original[5..]));
            Assert.That(result.UsbRaw64[1..5], Is.EqualTo(new[]
            {
                result.Input.LeftStickX, result.Input.LeftStickY, result.Input.RightStickX, result.Input.RightStickY
            }));
            Assert.That(result.Input.LeftStickX, Is.Not.EqualTo(200));
            Assert.That(result.Input.L2, Is.EqualTo(77));
            Assert.That(result.Input.DPadNeutral, Is.EqualTo(report.Input.DPadNeutral));
            Assert.That(result.Input.Cross, Is.EqualTo(report.Input.Cross));
        });
    }

    [Test]
    public void Deadzone_CentresInside_AndStartsSmoothlyOutside()
    {
        StickSideAdjustment side = Side(20, 0);

        Assert.Multiple(() =>
        {
            Assert.That(side.Apply(153, 128), Is.EqualTo(((byte)128, (byte)128)));
            Assert.That(side.Apply(154, 128), Is.EqualTo(((byte)129, (byte)128)));
        });
    }

    [Test]
    public void FullDeflection_ReachesBothEnds(
        [Values(-100, 0, 100)] int sensitivity, [Values(0, 50)] int deadzone, [Values] bool calibrated)
    {
        StickSideAdjustment side = Side(deadzone, sensitivity, calibrated ? OffCentre : null);
        byte restX = calibrated ? OffCentre.CenterX : (byte)128;
        byte restY = calibrated ? OffCentre.CenterY : (byte)128;

        Assert.Multiple(() =>
        {
            Assert.That(side.Apply(restX, restY), Is.EqualTo(((byte)128, (byte)128)));
            Assert.That(side.Apply(calibrated ? OffCentre.MinX : (byte)0, restY).X, Is.EqualTo(0));
            Assert.That(side.Apply(calibrated ? OffCentre.MaxX : (byte)255, restY).X, Is.EqualTo(255));
            Assert.That(side.Apply(restX, calibrated ? OffCentre.MinY : (byte)0).Y, Is.EqualTo(0));
            Assert.That(side.Apply(restX, calibrated ? OffCentre.MaxY : (byte)255).Y, Is.EqualTo(255));
        });
    }

    [Test]
    public void Diagonal_IsNotCut([Values(-100, 100)] int sensitivity)
    {
        StickSideAdjustment side = Side(10, sensitivity);

        Assert.Multiple(() =>
        {
            Assert.That(side.Apply(255, 255), Is.EqualTo(((byte)255, (byte)255)));
            Assert.That(side.Apply(0, 0), Is.EqualTo(((byte)0, (byte)0)));
        });
    }

    [Test]
    public void Output_IsMonotonic([Values(-100, 0, 100)] int sensitivity)
    {
        StickSideAdjustment side = Side(10, sensitivity);

        byte[] outputs = Enumerable.Range(0, 256).Select(x => side.Apply((byte)x, 128).X).ToArray();

        Assert.That(outputs, Is.Ordered);
    }

    [TestCase(169, 8, 248)]
    [TestCase(87, 8, 248)]
    [TestCase(128, 49, 248)]
    [TestCase(128, 8, 207)]
    public void ImplausibleCalibration_CountsAsNone(byte centre, byte minimum, byte maximum)
    {
        StickCalibrationSide calibration = new StickCalibrationSide
        {
            CenterX = centre,
            CenterY = 128,
            MinX = minimum,
            MaxX = maximum,
            MinY = 0,
            MaxY = 255
        };

        Assert.That(Side(0, 0, calibration).IsNeutral, Is.True);
    }

    [Test]
    public void HandEditedValues_AreClamped() => Assert.That(Side(500, 500).Apply(200, 128), Is.EqualTo(Side(50, 100).Apply(200, 128)));
}