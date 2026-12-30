using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Controllers.DualSense.Input;

/// <summary>
/// Calibration, radial deadzone and response curve of one stick. Immutable; the default value
/// changes nothing.
/// </summary>
public readonly struct StickSideAdjustment
{
    /// <summary>
    /// Furthest a plausible rest position lies from the middle value 128.
    /// </summary>
    public const int MaxCentreOffset = 40;

    /// <summary>
    /// Least travel a plausible calibration has on every side of every axis.
    /// </summary>
    public const int MinTravel = 80;

    // Slightly less than the measured travel, so the edge is really reached.
    private const double ReachedTravel = 0.98;

    private readonly int _deadzone;

    private readonly int _sensitivity;

    private readonly bool _calibrated;

    private readonly Axis _x;

    private readonly Axis _y;

    /// <summary>
    /// Creates a side. Values are clamped; an implausible calibration counts as none.
    /// </summary>
    /// <param name="deadzone">Deadzone in percent.</param>
    /// <param name="sensitivity">Response curve, -100 to 100.</param>
    /// <param name="calibration">The measured calibration, or null.</param>
    public StickSideAdjustment(int deadzone, int sensitivity, StickCalibrationSide? calibration)
    {
        _deadzone = Math.Clamp(deadzone, 0, StickSettings.MaxDeadzone);
        _sensitivity = Math.Clamp(sensitivity, -StickSettings.MaxSensitivity, StickSettings.MaxSensitivity);
        _calibrated = calibration is not null && IsPlausible(calibration);
        if (_calibrated)
        {
            _x = new Axis(calibration!.CenterX, calibration.MinX, calibration.MaxX);
            _y = new Axis(calibration.CenterY, calibration.MinY, calibration.MaxY);
        }
    }

    /// <summary>
    /// Whether <see cref="Apply"/> returns its input.
    /// </summary>
    public bool IsNeutral
    {
        get
        {
            return !_calibrated && _deadzone == 0 && _sensitivity == 0;
        }
    }

    /// <summary>
    /// Whether a calibration is usable: centre near the middle and enough travel on every side.
    /// </summary>
    /// <param name="calibration">The calibration to check.</param>
    public static bool IsPlausible(StickCalibrationSide calibration) =>
        IsPlausible(calibration.CenterX, calibration.MinX, calibration.MaxX)
        && IsPlausible(calibration.CenterY, calibration.MinY, calibration.MaxY);

    /// <summary>
    /// Adjusts a stick position. Positions at or beyond full deflection are passed through, so
    /// the pad's diagonals, which reach past the circle, are not cut.
    /// </summary>
    /// <param name="x">Raw horizontal value.</param>
    /// <param name="y">Raw vertical value.</param>
    /// <returns>The adjusted position.</returns>
    public (byte X, byte Y) Apply(byte x, byte y)
    {
        if (IsNeutral)
        {
            return (x, y);
        }

        double horizontal = Normalize(x, _x);
        double vertical = Normalize(y, _y);
        double radius = Math.Sqrt(horizontal * horizontal + vertical * vertical);
        double deadzone = _deadzone / 100.0;
        if (radius <= deadzone)
        {
            return (128, 128);
        }

        if (radius < 1)
        {
            double output = Math.Pow((radius - deadzone) / (1 - deadzone), Math.Pow(2, -_sensitivity / 100.0));
            horizontal *= output / radius;
            vertical *= output / radius;
        }

        return (ToByte(horizontal), ToByte(vertical));
    }

    private static bool IsPlausible(int centre, int minimum, int maximum) =>
        Math.Abs(centre - 128) <= MaxCentreOffset && centre - minimum >= MinTravel && maximum - centre >= MinTravel;

    /// <summary>
    /// Maps a raw value to -1..1, each direction divided by its own travel.
    /// </summary>
    private double Normalize(byte value, Axis axis)
    {
        double offset = value - (_calibrated ? axis.Centre : 128);
        double travel = offset < 0
            ? _calibrated ? (axis.Centre - axis.Minimum) * ReachedTravel : 128
            : _calibrated
                ? (axis.Maximum - axis.Centre) * ReachedTravel
                : 127;
        return Math.Clamp(offset / travel, -1, 1);
    }

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(128 + value * (value < 0 ? 128 : 127)), 0, 255);

    private readonly record struct Axis(byte Centre, byte Minimum, byte Maximum);
}

/// <summary>
/// The adjustment of both sticks on their way to the virtual controller. Immutable.
/// </summary>
/// <param name="left">The left stick.</param>
/// <param name="right">The right stick.</param>
public sealed class StickAdjustment(StickSideAdjustment left, StickSideAdjustment right)
{
    /// <summary>
    /// Changes nothing.
    /// </summary>
    public static StickAdjustment None { get; } = new StickAdjustment(default, default);

    /// <summary>
    /// The left stick.
    /// </summary>
    public StickSideAdjustment Left { get; } = left;

    /// <summary>
    /// The right stick.
    /// </summary>
    public StickSideAdjustment Right { get; } = right;

    /// <summary>
    /// Returns the report with adjusted sticks, in the parsed state and in a copy of the raw
    /// image. When neither side does anything the report is returned as it is.
    /// </summary>
    /// <param name="report">The physical report; its raw image is never written to.</param>
    public InputReport Apply(InputReport report)
    {
        if (Left.IsNeutral && Right.IsNeutral)
        {
            return report;
        }

        InputState input = report.Input;
        (byte leftX, byte leftY) = Left.Apply(input.LeftStickX, input.LeftStickY);
        (byte rightX, byte rightY) = Right.Apply(input.RightStickX, input.RightStickY);
        return report.WithSticks(leftX, leftY, rightX, rightY);
    }
}