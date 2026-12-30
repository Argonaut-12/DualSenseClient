using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Settings;

/// <summary>
/// The patterns shipped with the application. Their names are localization keys and they are
/// never written to disk.
/// </summary>
public static class BuiltInHapticPatterns
{
    /// <summary>
    /// The built-in patterns. Callers copy them before changing anything.
    /// </summary>
    public static IReadOnlyList<HapticPattern> All { get; } =
    [
        Create(1, "Click", 1,
            Step(30, 100, 100, 180)),
        Create(2, "DoubleClick", 1,
            Step(40, 100, 100, 200), Step(90, 0, 0, 200), Step(40, 100, 100, 200)),
        Create(3, "Heartbeat", 3,
            Step(90, 100, 100, 60, HapticShape.FadeOut), Step(110, 0, 0, 60),
            Step(130, 60, 60, 50, HapticShape.FadeOut), Step(600, 0, 0, 50)),
        Create(4, "Alert", 5,
            Step(150, 100, 100, 220), Step(100, 0, 0, 220)),
        Create(5, "Explosion", 1,
            Step(80, 100, 100, 90), Step(1400, 100, 100, 45, HapticShape.FadeOut)),
        Create(6, "Engine", 15,
            Step(100, 45, 45, 50), Step(100, 70, 70, 65)),
        Create(7, "Sweep", 1,
            Step(350, 100, 0, 120), Step(350, 60, 60, 120), Step(350, 0, 100, 120)),
        Create(8, "GentlePulse", 3,
            Step(600, 35, 35, 100, HapticShape.FadeIn), Step(600, 35, 35, 100, HapticShape.FadeOut), Step(400, 0, 0, 100))
    ];

    private static HapticPattern Create(int number, string name, int repeat, params HapticStep[] steps) => new HapticPattern
    {
        Id = new Guid($"5b0c3a10-7d2e-4f6a-9c1b-{number:D12}"),
        Name = $"CustomizationPage.Haptics.BuiltIn.{name}",
        Repeat = repeat,
        Steps = [.. steps]
    };

    private static HapticStep Step(int duration, int left, int right, int frequency, HapticShape shape = HapticShape.Constant) =>
        new HapticStep
        {
            DurationMs = duration,
            Left = left,
            Right = right,
            Frequency = frequency,
            Shape = shape
        };
}