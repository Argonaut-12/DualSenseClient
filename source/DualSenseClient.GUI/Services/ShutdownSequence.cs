using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using DualSenseClient.Logging;

namespace DualSenseClient.GUI.Services;

/// <summary>
/// Runs the application's shutdown steps so that none of them can block or abort the exit.
/// </summary>
internal static class ShutdownSequence
{
    /// <summary>
    /// Logger instance.
    /// </summary>
    private static readonly DualSenseClientLogger _log = DualSenseClientLogger.For("Shutdown");

    /// <summary>
    /// Runs one step on a worker thread and waits at most <paramref name="timeout"/> for it.
    /// Failures and timeouts are logged, never thrown.
    /// </summary>
    /// <param name="name">The step name used in the log.</param>
    /// <param name="action">The work to run.</param>
    /// <param name="timeout">How long to wait before abandoning the step.</param>
    internal static void RunStep(string name, Action action, TimeSpan timeout)
    {
        // Never run a step on the caller (UI) thread: background threads may hold a service lock
        // while synchronously invoking the UI thread (LocalizationService.GetText does), so
        // disposing on the UI thread could deadlock exit.
        try
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            Task task = Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            // Observe the exception of a step that faults after being abandoned.
            _ = task.ContinueWith(static faulted => _ = faulted.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

            if (task.Wait(timeout))
            {
                _log.Debug($"Shutdown step '{name}' finished in {stopwatch.ElapsedMilliseconds} ms");
            }
            else
            {
                _log.Error($"Shutdown step '{name}' did not finish within {timeout.TotalMilliseconds} ms; abandoning it");
            }
        }
        catch (AggregateException ex)
        {
            _log.Error($"Shutdown step '{name}' failed", ex.InnerException ?? ex);
        }
        catch (Exception ex)
        {
            _log.Error($"Shutdown step '{name}' failed", ex);
        }
    }
}