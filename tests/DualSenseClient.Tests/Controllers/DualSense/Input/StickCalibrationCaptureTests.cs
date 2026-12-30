using DualSenseClient.Controllers.DualSense.Input;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.Controllers.DualSense.Input;

[TestFixture]
public sealed class StickCalibrationCaptureTests
{
    private static void Rotate(StickCalibrationCapture capture, byte low, byte high)
    {
        capture.Feed(low, 128, low, 128);
        capture.Feed(high, 128, high, 128);
        capture.Feed(128, low, 128, low);
        capture.Feed(128, high, 128, high);
    }

    [Test]
    public void RestThenRange_GivesTheCalibration()
    {
        StickCalibrationCapture capture = new StickCalibrationCapture(3);
        capture.Feed(130, 126, 128, 128);
        capture.Feed(131, 126, 128, 128);
        capture.Feed(132, 126, 128, 128);
        Assert.That(capture.Phase, Is.EqualTo(StickCalibrationPhase.Range));

        Rotate(capture, 4, 250);
        Assert.That(capture.CanFinish, Is.True);
        StickCalibrationSettings result = capture.Finish()!;

        Assert.Multiple(() =>
        {
            Assert.That(result.Left!.CenterX, Is.EqualTo(131));
            Assert.That(result.Left.CenterY, Is.EqualTo(126));
            Assert.That(result.Left.MinX, Is.EqualTo(4));
            Assert.That(result.Left.MaxY, Is.EqualTo(250));
            Assert.That(result.Right!.CenterX, Is.EqualTo(128));
            Assert.That(capture.Phase, Is.EqualTo(StickCalibrationPhase.Closed));
        });
    }

    [Test]
    public void MovingAtRest_Restarts()
    {
        StickCalibrationCapture capture = new StickCalibrationCapture(3);
        capture.Feed(128, 128, 128, 128);
        capture.Feed(128, 128, 128, 128);
        capture.Feed(128, 128, 128, 137);
        capture.Feed(128, 128, 128, 128);
        capture.Feed(128, 128, 128, 128);
        Assert.That(capture.Phase, Is.EqualTo(StickCalibrationPhase.Rest));

        capture.Feed(128, 128, 128, 128);
        Assert.That(capture.Phase, Is.EqualTo(StickCalibrationPhase.Range));
    }

    [Test]
    public void ShortTravel_CannotFinish()
    {
        StickCalibrationCapture capture = new StickCalibrationCapture(1);
        capture.Feed(128, 128, 128, 128);
        Rotate(capture, 60, 250);

        Assert.That(capture.CanFinish, Is.False);
        Assert.That(capture.Finish(), Is.Null);
        Assert.That(capture.Phase, Is.EqualTo(StickCalibrationPhase.Range));
    }

    [Test]
    public void Cancel_GivesNothing()
    {
        StickCalibrationCapture capture = new StickCalibrationCapture(1);
        capture.Feed(128, 128, 128, 128);
        Rotate(capture, 0, 255);

        capture.Cancel();

        Assert.That(capture.Finish(), Is.Null);
    }
}