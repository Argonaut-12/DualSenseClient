using DualSenseClient.Controllers.DualSense.Feature;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Controllers.DualSense.Input;

/// <summary>
/// Turns gyroscope rates into right stick movement for the virtual controller. Immutable and
/// stateless per report, so the stick is back to the physical one on the first report after the
/// activation ends.
/// </summary>
public sealed class GyroAiming
{
    // GyroY is positive turning LEFT and GyroX is positive raising the front, as SDL and Linux
    // read this sensor. Not yet confirmed by hand on a controller. On the stick, right and down are positive.
    private const double YawToStickX = -1;

    private const double PitchToStickY = -1;

    /// <summary>
    /// Degrees per second of one raw count without a usable calibration.
    /// </summary>
    public const double NominalScale = 1 / 16.384;

    /// <summary>
    /// Rates up to this, in degrees per second, are sensor noise and resting hands.
    /// </summary>
    public const double ThresholdDps = 1.5;

    // About 10 percent of the L2 travel.
    private const byte L2Threshold = 25;

    private readonly GyroAimingMode _mode;

    private readonly double _yawScale;

    private readonly double _pitchScale;

    private readonly double _fullDps;

    private readonly double _gameDeadzone;

    private readonly double _signX;

    private readonly double _signY;

    /// <summary>
    /// Changes nothing.
    /// </summary>
    public static GyroAiming None { get; } = new GyroAiming(new GyroSettings(), null);

    /// <summary>
    /// Creates the aiming of one profile on one controller.
    /// </summary>
    /// <param name="settings">The profile settings; values are clamped.</param>
    /// <param name="calibration">The controller's motion calibration, or null for none.</param>
    public GyroAiming(GyroSettings settings, CalibrationInfo? calibration)
    {
        _mode = settings.Mode;
        _fullDps = FullDeflectionDps(settings.Sensitivity);
        _gameDeadzone = Math.Clamp(settings.GameDeadzone, 0, GyroSettings.MaxGameDeadzone) / 100.0;
        _signX = settings.InvertX ? -YawToStickX : YawToStickX;
        _signY = settings.InvertY ? -PitchToStickY : PitchToStickY;
        _yawScale = NominalScale;
        _pitchScale = NominalScale;
        if (calibration is { IsValid: true } info)
        {
            int speed = info.GyroSpeedPlus + info.GyroSpeedMinus;
            _yawScale = Scale(speed, info.GyroYawBias, info.GyroYawPlus, info.GyroYawMinus);
            _pitchScale = Scale(speed, info.GyroPitchBias, info.GyroPitchPlus, info.GyroPitchMinus);
        }
    }

    /// <summary>
    /// The turning rate that fully deflects the stick: 720 deg/s at sensitivity 1 down to
    /// 60 deg/s at 100, in equal ratios.
    /// </summary>
    /// <param name="sensitivity">1 to 100.</param>
    public static double FullDeflectionDps(int sensitivity) =>
        720 * Math.Pow(60.0 / 720,
            (Math.Clamp(sensitivity, GyroSettings.MinSensitivity, GyroSettings.MaxSensitivity) - 1) / 99.0);

    /// <summary>
    /// Degrees per second of one raw count, as Linux hid-playstation derives it. The bias only
    /// enters the range, not the raw value. An implausible result counts as no calibration.
    /// </summary>
    private static double Scale(int speed, short bias, short plus, short minus)
    {
        int range = Math.Abs(plus - bias) + Math.Abs(minus - bias);
        double scale = range == 0 ? 0 : (double)speed / range;
        return scale >= NominalScale / 2 && scale <= NominalScale * 2 ? scale : NominalScale;
    }

    /// <summary>
    /// Returns the report with the gyro added to the right stick, or the report as it is when
    /// the gyro contributes nothing. A stick already at full deflection is left alone.
    /// </summary>
    /// <param name="report">The report, sticks already adjusted; its raw image is never written to.</param>
    public InputReport Apply(InputReport report)
    {
        if (_mode == GyroAimingMode.Off || !IsActive(report))
        {
            return report;
        }

        double yaw = report.Motion.GyroY * _yawScale;
        double pitch = report.Motion.GyroX * _pitchScale;
        double rate = Math.Sqrt(yaw * yaw + pitch * pitch);
        if (rate <= ThresholdDps)
        {
            return report;
        }

        InputState input = report.Input;
        double x = Normalize(input.RightStickX);
        double y = Normalize(input.RightStickY);
        if (x * x + y * y >= 1)
        {
            return report;
        }

        double strength = Math.Min(1, (rate - ThresholdDps) / (_fullDps - ThresholdDps));
        double length = _gameDeadzone + (1 - _gameDeadzone) * strength;
        x += _signX * yaw / rate * length;
        y += _signY * pitch / rate * length;
        double radius = Math.Sqrt(x * x + y * y);
        if (radius > 1)
        {
            x /= radius;
            y /= radius;
        }

        byte stickX = ToByte(x);
        byte stickY = ToByte(y);
        return stickX == input.RightStickX && stickY == input.RightStickY
            ? report
            : report.WithSticks(input.LeftStickX, input.LeftStickY, stickX, stickY);
    }

    private bool IsActive(InputReport report) => _mode switch
    {
        GyroAimingMode.WhileL2 => report.Input.L2 > L2Threshold,
        GyroAimingMode.WhileTouchpad => report.Touchpad.Touch1.IsActive || report.Touchpad.Touch2.IsActive,
        GyroAimingMode.Always => true,
        _ => false
    };

    private static double Normalize(byte value) => (value - 128) / (value < 128 ? 128.0 : 127.0);

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(128 + value * (value < 0 ? 128 : 127)), 0, 255);
}