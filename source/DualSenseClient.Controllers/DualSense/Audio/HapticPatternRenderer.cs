using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Controllers.DualSense.Audio;

/// <summary>
/// Turns a haptic pattern into 48 kHz stereo samples.
/// </summary>
public static class HapticPatternRenderer
{
    private const int FramesPerMs = DualSenseAudioPlayer.SampleRate / 1000;

    /// <summary>
    /// Frames of a full-scale ramp: 3 ms, so a change of strength does not click.
    /// </summary>
    private const int RampFrames = 3 * FramesPerMs;

    /// <summary>
    /// Renders every repeat, truncated to <see cref="HapticPattern.MaxTotalMs"/>. The phase runs
    /// on across steps, strength changes are ramped, and the result starts and ends at zero.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns>Interleaved left and right samples in [-1, 1].</returns>
    public static float[] Render(HapticPattern pattern)
    {
        int repeat = Math.Clamp(pattern.Repeat, 1, HapticPattern.MaxRepeat);
        long patternFrames = pattern.Steps.Sum(step => (long)Frames(step));
        int total = (int)Math.Min(patternFrames * repeat, HapticPattern.MaxTotalMs * FramesPerMs);
        float[] samples = new float[total * 2];

        const double slew = 1.0 / RampFrames;
        double phase = 0;
        double left = 0;
        double right = 0;
        int frame = 0;
        for (int pass = 0; pass < repeat && frame < total; pass++)
        {
            foreach (HapticStep step in pattern.Steps)
            {
                int frames = Frames(step);
                double turn = 2 * Math.PI * Math.Clamp(step.Frequency, HapticStep.MinFrequency, HapticStep.MaxFrequency)
                              / DualSenseAudioPlayer.SampleRate;
                for (int i = 0; i < frames && frame < total; i++, frame++)
                {
                    double shape = step.Shape switch
                    {
                        HapticShape.FadeIn => (double)i / frames,
                        HapticShape.FadeOut => 1 - (double)i / frames,
                        _ => 1
                    };
                    left += Math.Clamp(Math.Clamp(step.Left, 0, 100) / 100.0 * shape - left, -slew, slew);
                    right += Math.Clamp(Math.Clamp(step.Right, 0, 100) / 100.0 * shape - right, -slew, slew);

                    double wave = Math.Sin(phase);
                    double tail = (total - 1 - frame) * slew;
                    samples[frame * 2] = (float)(Math.Min(left, tail) * wave);
                    samples[frame * 2 + 1] = (float)(Math.Min(right, tail) * wave);
                    phase += turn;
                }
            }
        }

        return samples;
    }

    private static int Frames(HapticStep step) =>
        Math.Clamp(step.DurationMs, HapticStep.MinDurationMs, HapticStep.MaxDurationMs) * FramesPerMs;
}