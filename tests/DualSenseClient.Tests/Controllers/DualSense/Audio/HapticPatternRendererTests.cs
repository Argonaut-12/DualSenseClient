using DualSenseClient.Controllers.DualSense.Audio;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.Controllers.DualSense.Audio;

[TestFixture]
public sealed class HapticPatternRendererTests
{
    private static HapticStep Step(int duration, int left, int right, int frequency = 80, HapticShape shape = HapticShape.Constant) =>
        new HapticStep
        {
            DurationMs = duration,
            Left = left,
            Right = right,
            Frequency = frequency,
            Shape = shape
        };

    private static HapticPattern Pattern(int repeat, params HapticStep[] steps) => new HapticPattern
    {
        Repeat = repeat,
        Steps = [.. steps]
    };

    // 3 ms ramp plus the steepest sine at 250 Hz.
    private const double LargestJump = 1.0 / 144 + 2 * Math.PI * 250 / 48000 + 1e-4;

    private static void AssertClean(float[] samples)
    {
        double largest = 0;
        for (int i = 2; i < samples.Length; i++)
        {
            largest = Math.Max(largest, Math.Abs(samples[i] - samples[i - 2]));
        }

        Assert.Multiple(() =>
        {
            Assert.That(samples.Max(Math.Abs), Is.LessThanOrEqualTo(1f));
            Assert.That(largest, Is.LessThanOrEqualTo(LargestJump));
            Assert.That(samples.Take(2), Is.All.Zero);
            Assert.That(samples.TakeLast(2), Is.All.Zero);
        });
    }

    [Test]
    public void Render_StepsRepeatsAndFrequencyChanges_HaveNoJumps()
    {
        HapticPattern pattern = Pattern(3,
            Step(23, 100, 100, 250), Step(17, 100, 100, 40), Step(31, 10, 90, 177), Step(10, 0, 0),
            Step(41, 100, 100, 250, HapticShape.FadeOut), Step(19, 100, 100, 250, HapticShape.FadeIn));

        float[] samples = HapticPatternRenderer.Render(pattern);

        Assert.That(samples.Length, Is.EqualTo(pattern.TotalMs * 48 * 2));
        AssertClean(samples);
    }

    [Test]
    public void Render_EveryBuiltIn_IsCleanAndAudible()
    {
        foreach (HapticPattern pattern in BuiltInHapticPatterns.All)
        {
            float[] samples = HapticPatternRenderer.Render(pattern);
            AssertClean(samples);
            Assert.That(samples.Max(), Is.GreaterThan(0.3f), pattern.Name);
        }
    }

    [Test]
    public void Render_SidesAreSeparate_AndAPauseIsSilent()
    {
        float[] samples = HapticPatternRenderer.Render(Pattern(1, Step(100, 100, 0), Step(100, 0, 0), Step(100, 0, 100)));
        int step = 100 * 48 * 2;
        int ramp = 3 * 48 * 2;

        float[] left = samples.Where((_, i) => i % 2 == 0).ToArray();
        float[] right = samples.Where((_, i) => i % 2 == 1).ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(left.Take(step / 2).Max(), Is.GreaterThan(0.9f));
            Assert.That(right.Take(step / 2), Is.All.Zero);
            Assert.That(samples.Skip(step + ramp).Take(step - ramp), Is.All.Zero);
            Assert.That(right.Skip(step).Max(), Is.GreaterThan(0.9f));
            Assert.That(left.Skip(step), Is.All.Zero);
        });
    }

    [Test]
    public void Render_TooLong_IsCutToTenSeconds()
    {
        float[] samples = HapticPatternRenderer.Render(Pattern(20, Step(5000, 100, 100)));

        Assert.That(samples.Length, Is.EqualTo(10 * 48000 * 2));
        AssertClean(samples);
    }
}