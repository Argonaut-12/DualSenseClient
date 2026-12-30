using System;
using System.Threading;
using System.Threading.Tasks;
using DualSenseClient.Logging;

namespace DualSenseClient.GUI.Services;

/// <summary>
/// Disposes objects off the caller's thread and tracks the disposals still running.
/// </summary>
internal sealed class BackgroundDisposer
{
    /// <summary>
    /// Logger instance.
    /// </summary>
    private static readonly DualSenseClientLogger _log = DualSenseClientLogger.For("BackgroundDisposer");

    /// <summary>
    /// Guards <see cref="_pending"/>.
    /// </summary>
    private readonly Lock _sync = new Lock();

    /// <summary>
    /// Completes when every disposal started so far has finished.
    /// </summary>
    private Task _pending = Task.CompletedTask;

    /// <summary>
    /// Completes when every disposal started so far has finished. Never faults.
    /// </summary>
    internal Task Pending
    {
        get
        {
            lock (_sync)
            {
                return _pending;
            }
        }
    }

    /// <summary>
    /// Disposes the item on a background thread; failures are logged.
    /// </summary>
    /// <param name="item">The object to dispose.</param>
    internal void Dispose(IDisposable item)
    {
        Task disposal = Task.Run(() =>
        {
            try
            {
                item.Dispose();
            }
            catch (Exception ex)
            {
                _log.Error($"Failed to dispose {item.GetType().Name}", ex);
            }
        });

        lock (_sync)
        {
            _pending = Task.WhenAll(_pending, disposal);
        }
    }
}