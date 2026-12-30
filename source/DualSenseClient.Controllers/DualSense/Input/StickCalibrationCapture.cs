using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Controllers.DualSense.Input;

/// <summary>
/// The phases of a stick calibration.
/// </summary>
public enum StickCalibrationPhase
{
    /// <summary>
    /// Measuring the rest position; the sticks must not be touched.
    /// </summary>
    Rest,

    /// <summary>
    /// Measuring the travel while the user rotates both sticks.
    /// </summary>
    Range,

    /// <summary>
    /// Finished or cancelled; further samples are ignored.
    /// </summary>
    Closed
}

/// <summary>
/// Turns raw stick samples into a calibration. Thread safe.
/// </summary>
public sealed class StickCalibrationCapture
{
    /// <summary>
    /// Widest spread an axis may have while at rest.
    /// </summary>
    public const int MaxRestSpread = 8;

    private readonly Lock _sync = new Lock();

    private readonly int _restSamples;

    // Axis order: left X, left Y, right X, right Y.
    private readonly byte[] _minimum = new byte[4];

    private readonly byte[] _maximum = new byte[4];

    private readonly long[] _sum = new long[4];

    private readonly byte[] _centre = new byte[4];

    private int _count;

    private StickCalibrationPhase _phase = StickCalibrationPhase.Rest;

    /// <summary>
    /// Starts a capture.
    /// </summary>
    /// <param name="restSamples">Samples at rest needed for the centre, about a second's worth.</param>
    public StickCalibrationCapture(int restSamples)
    {
        _restSamples = Math.Max(restSamples, 1);
    }

    /// <summary>
    /// The current phase.
    /// </summary>
    public StickCalibrationPhase Phase
    {
        get
        {
            lock (_sync)
            {
                return _phase;
            }
        }
    }

    /// <summary>
    /// Whether every side of both sticks has been moved far enough.
    /// </summary>
    public bool CanFinish
    {
        get
        {
            lock (_sync)
            {
                if (_phase != StickCalibrationPhase.Range)
                {
                    return false;
                }

                for (int axis = 0; axis < 4; axis++)
                {
                    if (_centre[axis] - _minimum[axis] < StickSideAdjustment.MinTravel
                        || _maximum[axis] - _centre[axis] < StickSideAdjustment.MinTravel)
                    {
                        return false;
                    }
                }

                return true;
            }
        }
    }

    /// <summary>
    /// Adds one raw sample.
    /// </summary>
    public void Feed(byte leftX, byte leftY, byte rightX, byte rightY)
    {
        Span<byte> sample = [leftX, leftY, rightX, rightY];
        lock (_sync)
        {
            if (_phase == StickCalibrationPhase.Closed)
            {
                return;
            }

            bool moved = false;
            for (int axis = 0; axis < 4; axis++)
            {
                if (_count == 0 && _phase == StickCalibrationPhase.Rest)
                {
                    _minimum[axis] = _maximum[axis] = sample[axis];
                    _sum[axis] = 0;
                }

                _minimum[axis] = Math.Min(_minimum[axis], sample[axis]);
                _maximum[axis] = Math.Max(_maximum[axis], sample[axis]);
                _sum[axis] += sample[axis];
                moved |= _maximum[axis] - _minimum[axis] > MaxRestSpread;
            }

            if (_phase == StickCalibrationPhase.Range)
            {
                return;
            }

            if (moved)
            {
                _count = 0;
                return;
            }

            if (++_count < _restSamples)
            {
                return;
            }

            for (int axis = 0; axis < 4; axis++)
            {
                _centre[axis] = (byte)Math.Round((double)_sum[axis] / _count, MidpointRounding.AwayFromZero);

                // A stick held aside while resting would only produce a calibration that is refused.
                if (Math.Abs(_centre[axis] - 128) > StickSideAdjustment.MaxCentreOffset)
                {
                    _count = 0;
                    return;
                }
            }

            _centre.CopyTo(_minimum, 0);
            _centre.CopyTo(_maximum, 0);
            _phase = StickCalibrationPhase.Range;
        }
    }

    /// <summary>
    /// Ends the capture with its result.
    /// </summary>
    /// <returns>The calibration, or null when <see cref="CanFinish"/> is false.</returns>
    public StickCalibrationSettings? Finish()
    {
        lock (_sync)
        {
            if (!CanFinish)
            {
                return null;
            }

            _phase = StickCalibrationPhase.Closed;
            return new StickCalibrationSettings
            {
                Left = Side(0),
                Right = Side(2)
            };
        }
    }

    /// <summary>
    /// Ends the capture without a result.
    /// </summary>
    public void Cancel()
    {
        lock (_sync)
        {
            _phase = StickCalibrationPhase.Closed;
        }
    }

    private StickCalibrationSide Side(int x) => new StickCalibrationSide
    {
        CenterX = _centre[x],
        CenterY = _centre[x + 1],
        MinX = _minimum[x],
        MaxX = _maximum[x],
        MinY = _minimum[x + 1],
        MaxY = _maximum[x + 1]
    };
}