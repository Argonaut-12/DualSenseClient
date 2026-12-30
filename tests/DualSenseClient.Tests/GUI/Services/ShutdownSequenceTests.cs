using System.Diagnostics;
using DualSenseClient.GUI.Services;

namespace DualSenseClient.Tests.GUI.Services;

public class ShutdownSequenceTests
{
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan LongTimeout = TimeSpan.FromSeconds(10);

    private ManualResetEventSlim _release = null!;

    [SetUp]
    public void Setup() => _release = new ManualResetEventSlim();

    [TearDown]
    public void TearDown()
    {
        // Releases any abandoned step before the event goes away.
        _release.Set();
        _release.Dispose();
    }

    [Test]
    public void RunStep_RunsActionOnAnotherThread()
    {
        int caller = Environment.CurrentManagedThreadId;
        int worker = caller;

        ShutdownSequence.RunStep("run", () => worker = Environment.CurrentManagedThreadId, LongTimeout);

        Assert.That(worker, Is.Not.EqualTo(caller));
    }

    [Test]
    public void RunStep_ActionThrows_DoesNotEscapeAndNextStepRuns()
    {
        bool nextRan = false;

        Assert.DoesNotThrow(() =>
            ShutdownSequence.RunStep("throw", () => throw new InvalidOperationException("boom"), LongTimeout));
        ShutdownSequence.RunStep("next", () => nextRan = true, LongTimeout);

        Assert.That(nextRan, Is.True);
    }

    [Test]
    public void RunStep_ActionBlocks_IsAbandonedAndNextStepRuns()
    {
        bool nextRan = false;
        Stopwatch stopwatch = Stopwatch.StartNew();

        ShutdownSequence.RunStep("block", () => _release.Wait(), ShortTimeout);
        TimeSpan elapsed = stopwatch.Elapsed;
        ShutdownSequence.RunStep("next", () => nextRan = true, LongTimeout);

        Assert.Multiple(() =>
        {
            Assert.That(elapsed, Is.LessThan(TimeSpan.FromSeconds(5)));
            Assert.That(nextRan, Is.True);
        });
    }

    [Test]
    public void RunStep_ActionWaitsOnCallingThread_IsAbandonedInsteadOfDeadlocking()
    {
        bool finished = false;
        using ManualResetEventSlim done = new ManualResetEventSlim();

        // _release stands for work only the calling thread can do, after RunStep returns.
        ShutdownSequence.RunStep("nested", () =>
        {
            _release.Wait();
            finished = true;
            done.Set();
        }, ShortTimeout);
        bool finishedBeforeReturn = finished;
        _release.Set();

        Assert.Multiple(() =>
        {
            Assert.That(finishedBeforeReturn, Is.False);
            Assert.That(done.Wait(LongTimeout), Is.True);
        });
    }
}