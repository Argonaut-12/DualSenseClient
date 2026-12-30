using DualSenseClient.Logging;

namespace DualSenseClient.Tests.Logging;

/// <summary>
/// The in-memory list of warnings and errors.
/// </summary>
[TestFixture]
public sealed class RecentProblemsLogSinkTests
{
    private static LogEntry Entry(LogLevel level, string message, Exception? exception = null) =>
        new LogEntry(DateTimeOffset.UnixEpoch, level, "Test", message, "File.cs", 1, "Member", exception);

    [Test]
    public void Keeps_OnlyWarningsAndAbove_NewestFirst_Bounded()
    {
        RecentProblemsLogSink sink = new RecentProblemsLogSink();
        sink.Write(Entry(LogLevel.Info, "info"));
        for (int i = 0; i < 60; i++)
        {
            sink.Write(Entry(i % 2 == 0 ? LogLevel.Warning : LogLevel.Error, $"{i}"));
        }

        IReadOnlyList<LogProblem> problems = sink.Snapshot();

        Assert.That(problems, Has.Count.EqualTo(RecentProblemsLogSink.Capacity));
        Assert.That(problems[0].Message, Is.EqualTo("59"));
        Assert.That(problems[^1].Message, Is.EqualTo("10"));
    }

    [Test]
    public void Message_IsMasked_AndCarriesOnlyTheExceptionTypeAndMessage()
    {
        RecentProblemsLogSink sink = new RecentProblemsLogSink();

        sink.Write(Entry(LogLevel.Error, "lost AA:BB:CC:DD:EE:FF", new InvalidOperationException("at 11:22:33:44:55:66")));

        Assert.That(sink.Snapshot()[0].Message,
            Is.EqualTo("lost **:**:**:**:EE:FF (InvalidOperationException: at **:**:**:**:55:66)"));
    }

    [Test]
    public void Write_FromManyThreads_StaysBounded()
    {
        RecentProblemsLogSink sink = new RecentProblemsLogSink();

        Parallel.For(0, 2000, i =>
        {
            sink.Write(Entry(LogLevel.Warning, $"{i}"));
            _ = sink.Snapshot();
        });

        Assert.That(sink.Snapshot(), Has.Count.EqualTo(RecentProblemsLogSink.Capacity));
    }
}