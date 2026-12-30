namespace DualSenseClient.Logging;

/// <summary>
/// A warning or error logged during this session.
/// </summary>
/// <param name="Time">When it was logged.</param>
/// <param name="Level">The severity.</param>
/// <param name="Source">The logging category.</param>
/// <param name="Message">The message with controller addresses masked, followed by the exception type and message.</param>
public readonly record struct LogProblem(DateTimeOffset Time, LogLevel Level, string Source, string Message);

/// <summary>
/// Keeps the latest warnings and errors in memory.
/// </summary>
public sealed class RecentProblemsLogSink : ILogSink
{
    /// <summary>
    /// How many problems are kept.
    /// </summary>
    public const int Capacity = 50;

    private readonly Lock _sync = new Lock();

    private readonly Queue<LogProblem> _problems = new Queue<LogProblem>(Capacity);

    /// <inheritdoc/>
    public void Write(in LogEntry entry)
    {
        if (entry.Level < LogLevel.Warning || entry.Level >= LogLevel.None)
        {
            return;
        }

        string message = entry.Exception is { } exception
            ? $"{entry.Message} ({exception.GetType().Name}: {exception.Message})"
            : entry.Message;
        LogProblem problem = new LogProblem(entry.Timestamp, entry.Level, entry.Category, FileLogSink.MaskAddresses(message));
        lock (_sync)
        {
            if (_problems.Count == Capacity)
            {
                _problems.Dequeue();
            }

            _problems.Enqueue(problem);
        }
    }

    /// <summary>
    /// Copies the kept problems.
    /// </summary>
    /// <returns>The problems, newest first.</returns>
    public IReadOnlyList<LogProblem> Snapshot()
    {
        lock (_sync)
        {
            return _problems.Reverse().ToList();
        }
    }
}