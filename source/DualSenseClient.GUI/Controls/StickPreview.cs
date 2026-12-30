using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DualSenseClient.Controllers.DualSense.Input;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.GUI.Controls;

/// <summary>
/// One stick as a circle with its deadzone, the raw position and the position games receive.
/// Draws only while shown.
/// </summary>
public sealed class StickPreview : Control
{
    /// <summary>
    /// Raw horizontal value.
    /// </summary>
    public static readonly StyledProperty<int> RawXProperty = AvaloniaProperty.Register<StickPreview, int>(nameof(RawX), 128);

    /// <summary>
    /// Raw vertical value.
    /// </summary>
    public static readonly StyledProperty<int> RawYProperty = AvaloniaProperty.Register<StickPreview, int>(nameof(RawY), 128);

    /// <summary>
    /// Deadzone in percent.
    /// </summary>
    public static readonly StyledProperty<int> DeadzoneProperty = AvaloniaProperty.Register<StickPreview, int>(nameof(Deadzone));

    /// <summary>
    /// Response curve.
    /// </summary>
    public static readonly StyledProperty<int> SensitivityProperty = AvaloniaProperty.Register<StickPreview, int>(nameof(Sensitivity));

    /// <summary>
    /// Saved calibration of the stick, or null.
    /// </summary>
    public static readonly StyledProperty<StickCalibrationSide?> CalibrationProperty =
        AvaloniaProperty.Register<StickPreview, StickCalibrationSide?>(nameof(Calibration));

    /// <summary>
    /// Brush of the circle, the deadzone ring and the raw dot.
    /// </summary>
    public static readonly StyledProperty<IBrush?> OutlineBrushProperty = AvaloniaProperty.Register<StickPreview, IBrush?>(nameof(OutlineBrush));

    /// <summary>
    /// Brush of the adjusted dot.
    /// </summary>
    public static readonly StyledProperty<IBrush?> AccentBrushProperty = AvaloniaProperty.Register<StickPreview, IBrush?>(nameof(AccentBrush));

    static StickPreview()
    {
        AffectsRender<StickPreview>(RawXProperty, RawYProperty, DeadzoneProperty, SensitivityProperty, CalibrationProperty,
            OutlineBrushProperty, AccentBrushProperty);
    }

    /// <summary>
    /// Raw horizontal value.
    /// </summary>
    public int RawX
    {
        get
        {
            return GetValue(RawXProperty);
        }
        set
        {
            SetValue(RawXProperty, value);
        }
    }

    /// <summary>
    /// Raw vertical value.
    /// </summary>
    public int RawY
    {
        get
        {
            return GetValue(RawYProperty);
        }
        set
        {
            SetValue(RawYProperty, value);
        }
    }

    /// <summary>
    /// Deadzone in percent.
    /// </summary>
    public int Deadzone
    {
        get
        {
            return GetValue(DeadzoneProperty);
        }
        set
        {
            SetValue(DeadzoneProperty, value);
        }
    }

    /// <summary>
    /// Response curve.
    /// </summary>
    public int Sensitivity
    {
        get
        {
            return GetValue(SensitivityProperty);
        }
        set
        {
            SetValue(SensitivityProperty, value);
        }
    }

    /// <summary>
    /// Saved calibration of the stick, or null.
    /// </summary>
    public StickCalibrationSide? Calibration
    {
        get
        {
            return GetValue(CalibrationProperty);
        }
        set
        {
            SetValue(CalibrationProperty, value);
        }
    }

    /// <summary>
    /// Brush of the circle, the deadzone ring and the raw dot.
    /// </summary>
    public IBrush? OutlineBrush
    {
        get
        {
            return GetValue(OutlineBrushProperty);
        }
        set
        {
            SetValue(OutlineBrushProperty, value);
        }
    }

    /// <summary>
    /// Brush of the adjusted dot.
    /// </summary>
    public IBrush? AccentBrush
    {
        get
        {
            return GetValue(AccentBrushProperty);
        }
        set
        {
            SetValue(AccentBrushProperty, value);
        }
    }

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        const double dot = 4;
        Point centre = new Point(Bounds.Width / 2, Bounds.Height / 2);
        double radius = Math.Min(centre.X, centre.Y) - dot;
        if (radius <= 0)
        {
            return;
        }

        Pen outline = new Pen(OutlineBrush);
        context.DrawEllipse(null, outline, centre, radius, radius);
        double deadzone = radius * Deadzone / 100;
        context.DrawEllipse(null, outline, centre, deadzone, deadzone);

        byte rawX = (byte)Math.Clamp(RawX, 0, 255);
        byte rawY = (byte)Math.Clamp(RawY, 0, 255);
        (byte x, byte y) = new StickSideAdjustment(Deadzone, Sensitivity, Calibration).Apply(rawX, rawY);

        using (context.PushOpacity(0.5))
        {
            context.DrawEllipse(OutlineBrush, null, Position(centre, radius, rawX, rawY), dot, dot);
        }

        context.DrawEllipse(AccentBrush, null, Position(centre, radius, x, y), dot, dot);
    }

    private static Point Position(Point centre, double radius, byte x, byte y) =>
        new Point(centre.X + (x - 128) / 128.0 * radius, centre.Y + (y - 128) / 128.0 * radius);
}