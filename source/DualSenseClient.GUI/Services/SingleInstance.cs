using System;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using DualSenseClient.Logging;

namespace DualSenseClient.GUI.Services;

/// <summary>
/// Keeps one copy of the application running per user (per session on Windows). A named mutex
/// decides which process is the primary one; a later launch connects to the primary's named pipe
/// to have its window shown. The pipe carries no payload.
/// </summary>
/// <remarks>
/// <see cref="TryAcquire"/> and <see cref="Dispose"/> must run on the same thread, because a mutex
/// can only be released by the thread that acquired it.
/// </remarks>
internal sealed class SingleInstance : IDisposable
{
    /// <summary>
    /// First pause after a failed accept; doubled on each further failure.
    /// </summary>
    private static readonly TimeSpan MinRetryDelay = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Longest pause between accept attempts.
    /// </summary>
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Logger instance.
    /// </summary>
    private static readonly DualSenseClientLogger _log = DualSenseClientLogger.For("SingleInstance");

    /// <summary>
    /// Name of the ownership mutex.
    /// </summary>
    private readonly string _mutexName;

    /// <summary>
    /// Name of the activation pipe.
    /// </summary>
    private readonly string _pipeName;

    /// <summary>
    /// How long a later launch tries to reach the primary instance.
    /// </summary>
    private readonly TimeSpan _connectTimeout;

    /// <summary>
    /// How long a later launch waits for an unreachable primary instance to exit.
    /// </summary>
    private readonly TimeSpan _takeoverTimeout;

    /// <summary>
    /// The ownership mutex, held open while this process is the primary instance.
    /// </summary>
    private Mutex? _mutex;

    /// <summary>
    /// Whether this instance holds <see cref="_mutex"/>.
    /// </summary>
    private bool _owned;

    /// <summary>
    /// Cancels the listener, or <c>null</c> while not listening.
    /// </summary>
    private CancellationTokenSource? _listenerCancellation;

    /// <summary>
    /// The listener loop, or <c>null</c> while not listening.
    /// </summary>
    private Task? _listener;

    /// <summary>
    /// Creates the guard without acquiring anything.
    /// </summary>
    /// <param name="baseName">Name shared by all launches that must exclude each other.</param>
    /// <param name="connectTimeout">How long to try reaching the primary instance (2 s by default).</param>
    /// <param name="takeoverTimeout">How long to wait for an unreachable primary instance (10 s by default).</param>
    public SingleInstance(string baseName, TimeSpan? connectTimeout = null, TimeSpan? takeoverTimeout = null)
    {
        _mutexName = baseName;

        // Pipe names are machine-wide on Windows.
        _pipeName = $"{baseName}-{Environment.UserName}";
        if (OperatingSystem.IsWindows())
        {
            using Process process = Process.GetCurrentProcess();
            _pipeName += $"-{process.SessionId}";
        }

        _connectTimeout = connectTimeout ?? TimeSpan.FromSeconds(2);
        _takeoverTimeout = takeoverTimeout ?? TimeSpan.FromSeconds(10);
    }

    /// <summary>
    /// Why the application runs without single-instance protection, or <c>null</c>. Kept for the
    /// caller to log, since the log file is not open yet when the mutex is acquired.
    /// </summary>
    public Exception? UnavailableReason { get; private set; }

    /// <summary>
    /// Decides whether this process should run.
    /// </summary>
    /// <param name="activatePrimary">
    /// Whether to ask a running instance to show itself. <c>false</c> also skips waiting for it to exit.
    /// </param>
    /// <returns>
    /// <c>true</c> for the primary instance, or when protection is unavailable; <c>false</c> when
    /// another instance is running, which has then been asked to show itself if it was reachable.
    /// </returns>
    public bool TryAcquire(bool activatePrimary = true)
    {
        try
        {
            // Session scope follows the terminal's session on Linux, so it stays user-wide there.
            _mutex = new Mutex(_mutexName, new NamedWaitHandleOptions
            {
                CurrentUserOnly = true,
                CurrentSessionOnly = OperatingSystem.IsWindows()
            });

            if (WaitForOwnership(TimeSpan.Zero))
            {
                return true;
            }

            // An unreachable primary is starting or exiting, so give it time to let go.
            if (activatePrimary && !ActivatePrimary() && WaitForOwnership(_takeoverTimeout))
            {
                return true;
            }

            Dispose();
            return false;
        }
        catch (Exception ex)
        {
            // Fail open: this feature must never stop the application from starting.
            UnavailableReason = ex;
            Dispose();
            return true;
        }
    }

    /// <summary>
    /// Starts accepting activation requests from later launches. Does nothing unless this is the
    /// primary instance.
    /// </summary>
    /// <param name="onActivated">Called on a background thread for every request.</param>
    public void StartListening(Action onActivated)
    {
        if (!_owned || _listener is not null)
        {
            return;
        }

        _listenerCancellation = new CancellationTokenSource();
        CancellationToken token = _listenerCancellation.Token;
        _listener = Task.Run(() => ListenAsync(onActivated, token));
    }

    /// <summary>
    /// Stops accepting activation requests. Safe to call more than once.
    /// </summary>
    public void StopListening()
    {
        if (_listener is null || _listenerCancellation is null)
        {
            return;
        }

        try
        {
            _listenerCancellation.Cancel();
            if (_listener.Wait(TimeSpan.FromSeconds(2)))
            {
                _listenerCancellation.Dispose();
            }
            else
            {
                _log.Warning("The activation listener did not stop within 2 s");
            }
        }
        catch (Exception ex)
        {
            _log.Warning("Stopping the activation listener failed", ex);
        }

        _listener = null;
        _listenerCancellation = null;
    }

    /// <summary>
    /// Stops listening and releases ownership. Safe to call more than once.
    /// </summary>
    public void Dispose()
    {
        StopListening();

        if (_owned)
        {
            _owned = false;
            try
            {
                _mutex?.ReleaseMutex();
            }
            catch (ApplicationException ex)
            {
                _log.Warning("The instance mutex was released on a thread that does not own it", ex);
            }
        }

        _mutex?.Dispose();
        _mutex = null;
    }

    /// <summary>
    /// Waits for the mutex and records ownership.
    /// </summary>
    /// <param name="timeout">How long to wait.</param>
    private bool WaitForOwnership(TimeSpan timeout)
    {
        try
        {
            _owned = _mutex!.WaitOne(timeout);
        }
        catch (AbandonedMutexException)
        {
            // The previous owner died without releasing it; ownership is ours now.
            _owned = true;
        }

        return _owned;
    }

    /// <summary>
    /// Asks the primary instance to show its window.
    /// </summary>
    /// <returns><c>true</c> when the primary instance was reached.</returns>
    private bool ActivatePrimary()
    {
        try
        {
            using NamedPipeClientStream client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut,
                PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            client.Connect((int)_connectTimeout.TotalMilliseconds);

            // Without this Windows only flashes the primary's taskbar button. Must happen
            // before the primary acts on the request.
            if (OperatingSystem.IsWindows() && GetNamedPipeServerProcessId(client.SafePipeHandle, out uint processId))
            {
                AllowSetForegroundWindow(processId);
            }

            // Stay connected until the primary has accepted and closed its end; leaving
            // earlier can make its accept fail and lose the request.
            Task.WaitAny([client.ReadAsync(new byte[1], 0, 1)], _connectTimeout);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Accepts connections one after another until cancelled.
    /// </summary>
    /// <param name="onActivated">Called for every accepted connection.</param>
    /// <param name="token">Ends the loop.</param>
    private async Task ListenAsync(Action onActivated, CancellationToken token)
    {
        TimeSpan retryDelay = MinRetryDelay;
        while (!token.IsCancellationRequested)
        {
            try
            {
                // Disposing the server is what releases the waiting client.
                using (NamedPipeServerStream server = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1,
                           PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous))
                {
                    await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                }

                retryDelay = MinRetryDelay;
                onActivated();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.Warning($"Handling another launch failed; listening again in {retryDelay.TotalMilliseconds} ms", ex);
                try
                {
                    await Task.Delay(retryDelay, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                retryDelay = TimeSpan.FromTicks(Math.Min(retryDelay.Ticks * 2, MaxRetryDelay.Ticks));
            }
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);
}