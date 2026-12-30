using System.Diagnostics;
using DualSenseClient.GUI.Services;

namespace DualSenseClient.Tests.GUI.Services;

public class SingleInstanceTests
{
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan LongTimeout = TimeSpan.FromSeconds(10);

    private string _name = null!;

    [SetUp]
    public void Setup() => _name = $"sitest-{Guid.NewGuid():N}";

    private SingleInstance Create() => new SingleInstance(_name, LongTimeout, LongTimeout);

    /// <summary>
    /// Mutexes are re-entrant per thread, so a second launch has to run on a thread of its own.
    /// </summary>
    private Task<bool> LaunchSecond(TimeSpan connectTimeout, TimeSpan takeoverTimeout) =>
        Task.Factory.StartNew(() =>
        {
            using SingleInstance second = new SingleInstance(_name, connectTimeout, takeoverTimeout);
            return second.TryAcquire();
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static bool Result(Task<bool> launch)
    {
        Assert.That(launch.Wait(LongTimeout + LongTimeout), Is.True, "the second launch did not finish");
        return launch.Result;
    }

    [Test]
    public void TryAcquire_WhileFirstListens_SecondIsRefusedAndFirstIsActivated()
    {
        using SingleInstance first = Create();
        using SemaphoreSlim activated = new SemaphoreSlim(0);
        Assert.That(first.TryAcquire(), Is.True);
        first.StartListening(() => activated.Release());

        bool second = Result(LaunchSecond(LongTimeout, ShortTimeout));

        Assert.Multiple(() =>
        {
            Assert.That(second, Is.False);
            Assert.That(activated.Wait(LongTimeout), Is.True);
            Assert.That(first.UnavailableReason, Is.Null);
        });
    }

    [Test]
    public void StartListening_SeveralActivationsAndAThrowingCallback_EachFires()
    {
        using SingleInstance first = Create();
        using SemaphoreSlim activated = new SemaphoreSlim(0);
        Assert.That(first.TryAcquire(), Is.True);
        first.StartListening(() =>
        {
            activated.Release();
            throw new InvalidOperationException("callback failure");
        });

        for (int i = 0; i < 3; i++)
        {
            Assert.That(Result(LaunchSecond(LongTimeout, ShortTimeout)), Is.False);
            Assert.That(activated.Wait(LongTimeout), Is.True, $"activation {i + 1} never fired");
        }
    }

    [Test]
    public void TryAcquire_WithoutActivation_IsRefusedAndLeavesTheFirstAlone()
    {
        using SingleInstance first = Create();
        using SemaphoreSlim activated = new SemaphoreSlim(0);
        Assert.That(first.TryAcquire(), Is.True);
        first.StartListening(() => activated.Release());

        Task<bool> launch = Task.Factory.StartNew(() =>
        {
            using SingleInstance second = Create();
            return second.TryAcquire(false);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        Assert.That(Result(launch), Is.False);
        Assert.That(activated.Wait(ShortTimeout), Is.False);
    }

    [Test]
    public void TryAcquire_AfterFirstIsDisposed_Succeeds()
    {
        SingleInstance first = Create();
        Assert.That(first.TryAcquire(), Is.True);
        first.Dispose();

        Assert.That(Result(LaunchSecond(ShortTimeout, ShortTimeout)), Is.True);
    }

    [Test]
    public void TryAcquire_FirstExitsWhileSecondWaits_SecondBecomesPrimary()
    {
        using SingleInstance first = Create();
        Assert.That(first.TryAcquire(), Is.True);

        Task<bool> second = LaunchSecond(ShortTimeout, LongTimeout);
        Assert.That(second.Wait(ShortTimeout * 3), Is.False, "the second launch must wait for the first to exit");
        first.Dispose();

        Assert.That(Result(second), Is.True);
    }

    [Test]
    public void TryAcquire_FirstNeverListensNorExits_SecondGivesUpInBoundedTime()
    {
        using SingleInstance first = Create();
        Assert.That(first.TryAcquire(), Is.True);
        Stopwatch stopwatch = Stopwatch.StartNew();

        bool second = Result(LaunchSecond(ShortTimeout, ShortTimeout));

        Assert.Multiple(() =>
        {
            Assert.That(second, Is.False);
            Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)));
        });
    }

    [Test]
    public void StopListeningAndDispose_CalledTwice_ArePrompt()
    {
        SingleInstance first = Create();
        Assert.That(first.TryAcquire(), Is.True);
        first.StartListening(() => { });
        Stopwatch stopwatch = Stopwatch.StartNew();

        first.StopListening();
        first.StopListening();
        first.Dispose();
        first.Dispose();

        Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1.5)));
    }

    [Test]
    [Platform("Win", Reason = "Named events, used to make the mutex name unusable, are Windows-only")]
    public void TryAcquire_MutexCannotBeOpened_FailsOpen()
    {
        using EventWaitHandle squatter = new EventWaitHandle(false, EventResetMode.ManualReset, _name);
        using SingleInstance instance = Create();

        Assert.Multiple(() =>
        {
            Assert.That(instance.TryAcquire(), Is.True);
            Assert.That(instance.UnavailableReason, Is.Not.Null);
        });
    }
}