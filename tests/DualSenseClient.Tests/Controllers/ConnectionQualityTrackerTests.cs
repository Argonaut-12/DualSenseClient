using System.Diagnostics;
using DualSenseClient.Controllers;

namespace DualSenseClient.Tests.Controllers;

/// <summary>
/// Gap and loss measurement of input reports.
/// </summary>
[TestFixture]
public sealed class ConnectionQualityTrackerTests
{
    private static long At(int milliseconds) => Stopwatch.Frequency + Stopwatch.Frequency * milliseconds / 1000;

    // Reports at the given numbers, 4 ms apart, then one in a later window to publish them.
    private static ConnectionQuality? Measure(params byte?[] sequence)
    {
        ConnectionQualityTracker tracker = new ConnectionQualityTracker();
        for (int i = 0; i < sequence.Length; i++)
        {
            tracker.Report(At(i * 4), sequence[i]);
        }

        tracker.Report(At(600), sequence[^1]);
        return tracker.Current;
    }

    [Test]
    public void BeforeTheFirstWindow_IsUnknown()
    {
        ConnectionQualityTracker tracker = new ConnectionQualityTracker();
        tracker.Report(At(0), 1);
        tracker.Report(At(4), 2);

        Assert.That(tracker.Current, Is.Null);
    }

    [TestCase(new byte[]
    {
        1, 2, 3, 4
    }, 0)]
    [TestCase(new byte[]
    {
        254, 255, 0, 1
    }, 0)]
    [TestCase(new byte[]
    {
        254, 1, 2
    }, 2)]
    [TestCase(new byte[]
    {
        5, 5, 6, 6
    }, 0)]
    [TestCase(new byte[]
    {
        5, 9
    }, 3)]
    [TestCase(new byte[]
    {
        200, 3, 4
    }, 58)]
    [TestCase(new byte[]
    {
        100, 1, 2
    }, 0)]
    public void Losses_AreCountedAcrossTheWrap(byte[] sequence, int lost) =>
        Assert.That(Measure(sequence.Select(b => (byte?)b).ToArray())?.LostReports, Is.EqualTo(lost));

    [Test]
    public void NoCounter_OrAConstantOne_ReportsNoLosses()
    {
        Assert.That(Measure(null, null, null)?.LostReports, Is.Null);
        Assert.That(Measure(1, 1, 1)?.LostReports, Is.Null);
    }

    [Test]
    public void LongestGap_IsKept_ThenForgottenAfterTenWindows()
    {
        ConnectionQualityTracker tracker = new ConnectionQualityTracker();
        tracker.Report(At(0), null);
        tracker.Report(At(40), null);
        tracker.Report(At(600), null);
        tracker.Report(At(1200), null);
        tracker.Report(At(1800), null);
        Assert.That(tracker.Current?.LongestGapMs, Is.InRange(599, 600));

        for (int time = 1810; time < 9000; time += 10)
        {
            tracker.Report(At(time), null);
        }

        Assert.That(tracker.Current?.LongestGapMs, Is.InRange(9, 10));
    }

    [Test]
    public void NewTracker_AfterReconnect_StartsClean()
    {
        ConnectionQualityTracker tracker = new ConnectionQualityTracker();
        tracker.Report(At(100_000), 77);

        Assert.That(tracker.Current, Is.Null);
    }
}