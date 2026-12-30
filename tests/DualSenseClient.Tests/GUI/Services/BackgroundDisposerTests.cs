using DualSenseClient.GUI.Services;

namespace DualSenseClient.Tests.GUI.Services;

[TestFixture]
public sealed class BackgroundDisposerTests
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);

    [Test]
    public void Dispose_ReturnsAtOnce_AndPendingCoversEveryDisposal()
    {
        BackgroundDisposer disposer = new BackgroundDisposer();
        using ManualResetEventSlim release = new ManualResetEventSlim();
        int disposed = 0;

        disposer.Dispose(new CallbackDisposable(() =>
        {
            release.Wait(WaitLimit);
            Interlocked.Increment(ref disposed);
        }));
        disposer.Dispose(new CallbackDisposable(() => Interlocked.Increment(ref disposed)));
        Task pending = disposer.Pending;

        Assert.That(pending.IsCompleted, Is.False);
        release.Set();
        Assert.That(pending.Wait(WaitLimit), Is.True);
        Assert.That(disposed, Is.EqualTo(2));
    }

    [Test]
    public void Dispose_Throwing_DoesNotFaultPending()
    {
        BackgroundDisposer disposer = new BackgroundDisposer();

        disposer.Dispose(new CallbackDisposable(() => throw new InvalidOperationException("test")));

        Assert.That(disposer.Pending.Wait(WaitLimit), Is.True);
        Assert.That(disposer.Pending.IsCompletedSuccessfully, Is.True);
    }

    private sealed class CallbackDisposable(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}