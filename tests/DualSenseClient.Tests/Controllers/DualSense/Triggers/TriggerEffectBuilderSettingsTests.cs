using DualSenseClient.Controllers.DualSense.Triggers;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.Controllers.DualSense.Triggers;

/// <summary>
/// Pins the settings to effect block conversion. The expected bytes were recorded from the
/// conversion the auto profile coordinator used before it moved into the builder.
/// </summary>
[TestFixture]
public sealed class TriggerEffectBuilderSettingsTests
{
    // Start, end, force, frequency, snap force, first foot, second foot, amplitude B, period, end strength.
    private static readonly int[][] ValueSets =
    [
        [0, 8, 8, 10, 8, 0, 1, 4, 5, 8],
        [-5, -5, -5, -5, -5, -5, -5, -5, -5, -5],
        [1000, 1000, 1000, 1000, 1000, 1000, 1000, 1000, 1000, 1000],
        [3, 5, 4, 25, 3, 2, 5, 3, 7, 6],
        [9, 0, 2, 200, 2, 6, 0, 7, 0, 0]
    ];

    [TestCase(0, "0500000000000000000000", "0500000000000000000000", "0500000000000000000000", "0500000000000000000000", "0500000000000000000000")]
    [TestCase(1, "21FF03FFFFFF3F00000000", "0500000000000000000000", "2100020000003800000000", "21F80300B66D1B00000000", "2100020000000800000000")]
    [TestCase(2, "2504010700000000000000", "0500000000000000000000", "2580010700000000000000", "2528000300000000000000", "2580010100000000000000")]
    [TestCase(3, "26FF03FFFFFF3F00000A00", "0500000000000000000000", "260002000000380000FF00", "26F80300B66D1B00001900", "260002000000080000C800")]
    [TestCase(4, "2201013F00000000000000", "0500000000000000000000", "0500000000000000000000", "2228001300000000000000", "0500000000000000000000")]
    [TestCase(5, "230101010A000000000000", "0500000000000000000000", "0500000000000000000000", "2328001519000000000000", "0500000000000000000000")]
    [TestCase(6, "270101270A050000000000", "0500000000000000000000", "0500000000000000000000", "2728001C19070000000000", "0500000000000000000000")]
    [TestCase(7, "21FF03FFFFFF3F00000000", "0500000000000000000000", "0500000000000000000000", "21F80300C6B62D00000000", "0500000000000000000000")]
    [TestCase(99, "0500000000000000000000", "0500000000000000000000", "0500000000000000000000", "0500000000000000000000", "0500000000000000000000")]
    public void FromSettings_MatchesThePreviousConversion(int mode, string defaults, string low, string high, string middle, string reversed)
    {
        string[] expected = [defaults, low, high, middle, reversed];
        Assert.Multiple(() =>
        {
            for (int i = 0; i < ValueSets.Length; i++)
            {
                int[] values = ValueSets[i];
                TriggerEffectBlock? block = TriggerEffectBuilder.FromSettings(new TriggerEffectSettings
                {
                    Mode = (AutoProfileTriggerMode)mode,
                    Start = values[0],
                    End = values[1],
                    Force = values[2],
                    Frequency = values[3],
                    SnapForce = values[4],
                    FirstFoot = values[5],
                    SecondFoot = values[6],
                    AmplitudeB = values[7],
                    Period = values[8],
                    EndStrength = values[9]
                });
                byte[] raw = new byte[11];
                block?.CopyTo(raw, 0);

                Assert.That(Convert.ToHexString(raw), Is.EqualTo(expected[i]), $"value set {i}");
            }
        });
    }

    [Test]
    public void FromSettings_Null_IsNull() => Assert.That(TriggerEffectBuilder.FromSettings(null), Is.Null);
}