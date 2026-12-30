using System.Diagnostics;

namespace DualSenseClient.Controllers;

/// <summary>
/// How steady the input reports of the last few seconds were.
/// </summary>
/// <param name="LongestGapMs">The longest time between two reports in milliseconds.</param>
/// <param name="LostReports">Reports missing from the sequence, or null when the connection has no usable counter.</param>
public readonly record struct ConnectionQuality(int LongestGapMs, int? LostReports);

/// <summary>
/// Measures report gaps and losses over the last ten half-second windows. One thread reports;
/// any thread may read <see cref="Current"/>. Nothing is allocated or locked per report.
/// </summary>
public sealed class ConnectionQualityTracker
{
    private const int WindowCount = 10;

    private static readonly long WindowTicks = Stopwatch.Frequency / 2;

    private readonly int[] _gaps = new int[WindowCount];

    private readonly int[] _lost = new int[WindowCount];

    private readonly bool[] _counted = new bool[WindowCount];

    private int _window;

    private long _windowStart;

    private long _last;

    private byte? _sequence;

    /// <summary>
    /// The gap in the high half and the losses in the low half; -1 before the first window closed.
    /// </summary>
    private long _published = -1;

    /// <summary>
    /// The measurement of the last closed windows, or null before the first one.
    /// </summary>
    public ConnectionQuality? Current
    {
        get
        {
            long value = Interlocked.Read(ref _published);
            if (value == -1)
            {
                return null;
            }

            int lost = (int)value;
            return new ConnectionQuality((int)(value >> 32), lost < 0 ? null : lost);
        }
    }

    /// <summary>
    /// Records one input report.
    /// </summary>
    /// <param name="timestamp">A <see cref="Stopwatch"/> timestamp of its arrival.</param>
    /// <param name="sequence">Its rolling counter, or null when the connection has none.</param>
    public void Report(long timestamp, byte? sequence)
    {
        if (_last == 0)
        {
            _windowStart = timestamp;
        }
        else
        {
            if (timestamp - _windowStart >= WindowTicks)
            {
                Publish();
                _window = (_window + 1) % WindowCount;
                _gaps[_window] = 0;
                _lost[_window] = 0;
                _counted[_window] = false;
                _windowStart = timestamp;
            }

            int gap = (int)((timestamp - _last) * 1000 / Stopwatch.Frequency);
            _gaps[_window] = Math.Max(_gaps[_window], gap);
            if (sequence is { } current && _sequence is { } previous)
            {
                // A repeated number is a duplicate; a step of more than half the range is a restart.
                byte step = (byte)(current - previous);
                if (step is > 0 and <= 128)
                {
                    _lost[_window] += step - 1;
                    _counted[_window] = true;
                }
            }
        }

        _last = timestamp;
        _sequence = sequence;
    }

    private void Publish()
    {
        int gap = 0;
        int lost = 0;
        bool counted = false;
        for (int i = 0; i < WindowCount; i++)
        {
            gap = Math.Max(gap, _gaps[i]);
            lost += _lost[i];
            counted |= _counted[i];
        }

        Interlocked.Exchange(ref _published, ((long)gap << 32) | (uint)(counted ? lost : -1));
    }
}