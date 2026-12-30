using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.GUI.Controls;

/// <summary>
/// A pattern's strength over time: the left side above the middle line, the right side below.
/// </summary>
public sealed class HapticPatternGraph : Control
{
    /// <summary>
    /// The pattern to draw.
    /// </summary>
    public static readonly StyledProperty<HapticPattern?> PatternProperty =
        AvaloniaProperty.Register<HapticPatternGraph, HapticPattern?>(nameof(Pattern));

    /// <summary>
    /// Changes when the pattern was edited in place.
    /// </summary>
    public static readonly StyledProperty<int> RevisionProperty = AvaloniaProperty.Register<HapticPatternGraph, int>(nameof(Revision));

    /// <summary>
    /// Brush of the strength shapes.
    /// </summary>
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<HapticPatternGraph, IBrush?>(nameof(Fill));

    /// <summary>
    /// Brush of the middle line.
    /// </summary>
    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<HapticPatternGraph, IBrush?>(nameof(LineBrush));

    static HapticPatternGraph()
    {
        AffectsRender<HapticPatternGraph>(PatternProperty, RevisionProperty, FillProperty, LineBrushProperty);
    }

    /// <summary>
    /// The pattern to draw.
    /// </summary>
    public HapticPattern? Pattern
    {
        get
        {
            return GetValue(PatternProperty);
        }
        set
        {
            SetValue(PatternProperty, value);
        }
    }

    /// <summary>
    /// Changes when the pattern was edited in place.
    /// </summary>
    public int Revision
    {
        get
        {
            return GetValue(RevisionProperty);
        }
        set
        {
            SetValue(RevisionProperty, value);
        }
    }

    /// <summary>
    /// Brush of the strength shapes.
    /// </summary>
    public IBrush? Fill
    {
        get
        {
            return GetValue(FillProperty);
        }
        set
        {
            SetValue(FillProperty, value);
        }
    }

    /// <summary>
    /// Brush of the middle line.
    /// </summary>
    public IBrush? LineBrush
    {
        get
        {
            return GetValue(LineBrushProperty);
        }
        set
        {
            SetValue(LineBrushProperty, value);
        }
    }

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        double middle = Bounds.Height / 2;
        context.DrawLine(new Pen(LineBrush), new Point(0, middle), new Point(Bounds.Width, middle));
        if (Pattern is not { } pattern || pattern.TotalMs <= 0)
        {
            return;
        }

        double scale = Bounds.Width / pattern.TotalMs;
        double time = 0;
        for (int pass = 0; pass < pattern.Repeat; pass++)
        {
            foreach (HapticStep step in pattern.Steps)
            {
                double start = time * scale;
                time += step.DurationMs;
                double end = time * scale;
                Draw(context, step, start, end, middle, -step.Left / 100.0 * (middle - 1));
                Draw(context, step, start, end, middle, step.Right / 100.0 * (middle - 1));
            }
        }
    }

    private void Draw(DrawingContext context, HapticStep step, double start, double end, double middle, double height)
    {
        if (Math.Abs(height) < double.Epsilon)
        {
            return;
        }

        StreamGeometry shape = new StreamGeometry();
        using (StreamGeometryContext path = shape.Open())
        {
            path.BeginFigure(new Point(start, middle), true);
            path.LineTo(new Point(start, middle + (step.Shape == HapticShape.FadeIn ? 0 : height)));
            path.LineTo(new Point(end, middle + (step.Shape == HapticShape.FadeOut ? 0 : height)));
            path.LineTo(new Point(end, middle));
            path.EndFigure(true);
        }

        context.DrawGeometry(Fill, null, shape);
    }
}