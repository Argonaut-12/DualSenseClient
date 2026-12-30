using DualSenseClient.Controllers.Devices;
using DualSenseClient.Hid;
using DualSenseClient.Logging;

namespace DualSenseClient.Controllers;

/// <summary>
/// Discovers and watches for known controllers (DualSense, etc.) using the HID device enumerator.
/// Provides both a one-shot <see cref="Scan"/> and a push-based event model via <see cref="StartWatching"/>.
/// </summary>
public interface IControllerScanner : IDisposable
{
    /// <summary>
    /// Performs a one-shot enumeration of currently connected controllers.
    /// Each returned <see cref="IControllerDevice"/> is freshly opened and owned by the caller.
    /// </summary>
    IReadOnlyList<IControllerDevice> Scan();

    /// <summary>
    /// Raised when a known controller connects.
    /// The event args carry a live, opened <see cref="IControllerDevice"/> the subscriber owns.
    /// </summary>
    event EventHandler<ControllerConnectionEventArgs>? ControllerConnected;

    /// <summary>
    /// Raised when a known controller disconnects.
    /// The event args carry the device info and type; the <see cref="ControllerConnectionEventArgs.Controller"/>
    /// property is <c>null</c> because the device has been removed.
    /// </summary>
    event EventHandler<ControllerConnectionEventArgs>? ControllerDisconnected;

    /// <summary>
    /// Starts a background timer that polls for controller connection changes.
    /// </summary>
    /// <param name="intervalMs">Polling interval in milliseconds (default 1000).</param>
    void StartWatching(int intervalMs = 1000);

    /// <summary>
    /// Stops the background watcher timer and unsubscribes from enumerator events.
    /// </summary>
    void StopWatching();
}

/// <summary>
/// Default implementation of <see cref="IControllerScanner"/>.
/// Filters devices through <see cref="ControllerFactory.KnownDeviceIds"/> so that
/// only recognized controllers are surfaced to consumers.
/// </summary>
public sealed class ControllerScanner : IControllerScanner
{
    /// <summary>
    /// Logger instance.
    /// </summary>
    private static readonly DualSenseClientLogger _log = DualSenseClientLogger.For("ControllerScanner");

    /// <summary>
    /// The HID enumerator used to discover and open controller devices.
    /// </summary>
    private readonly IHidDeviceEnumerator _enumerator;

    /// <summary>
    /// Whether the scanner is currently watching for connection changes.
    /// </summary>
    private bool _watching;

    /// <summary>
    /// First retry delay after a failed open; doubles per failure up to <see cref="MaxRetryDelay"/>.
    /// </summary>
    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Longest delay between two retries.
    /// </summary>
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Creates the retry timers.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Guards <see cref="_handledPaths"/>, <see cref="_retries"/> and <see cref="_watching"/>.
    /// </summary>
    private readonly Lock _sync = new Lock();

    /// <summary>
    /// Paths dealt with since the last <see cref="Scan"/> (opened, not a controller interface, or our
    /// virtual controller), or <c>null</c> before the first scan.
    /// </summary>
    private HashSet<string>? _handledPaths;

    /// <summary>
    /// Paths that could not be opened.
    /// </summary>
    private readonly Dictionary<string, Retry> _retries = new Dictionary<string, Retry>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Creates a new <see cref="ControllerScanner"/> backed by the given HID enumerator.
    /// </summary>
    public ControllerScanner(IHidDeviceEnumerator enumerator) : this(enumerator, null)
    {
    }

    /// <summary>
    /// Creates a scanner with replaceable retry timers.
    /// </summary>
    /// <param name="enumerator">The HID enumerator.</param>
    /// <param name="timeProvider">Creates the retry timers, or <c>null</c> for the system clock.</param>
    internal ControllerScanner(IHidDeviceEnumerator enumerator, TimeProvider? timeProvider)
    {
        _enumerator = enumerator;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public IReadOnlyList<IControllerDevice> Scan()
    {
        List<IControllerDevice> controllers = new List<IControllerDevice>();
        lock (_sync)
        {
            _handledPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        foreach (IHidDeviceInfo info in _enumerator.Enumerate(ControllerFactory.KnownDeviceIds))
        {
            IControllerDevice? controller = TryCreate(info);
            if (controller is not null)
            {
                controllers.Add(controller);
            }
        }

        _log.Info($"Scan found {controllers.Count} connected controller(s)");
        return controllers;
    }

    /// <inheritdoc/>
    public event EventHandler<ControllerConnectionEventArgs>? ControllerConnected;

    /// <inheritdoc/>
    public event EventHandler<ControllerConnectionEventArgs>? ControllerDisconnected;

    /// <inheritdoc/>
    public void StartWatching(int intervalMs = 1000)
    {
        if (_watching)
        {
            return;
        }

        _log.Debug($"Starting controller watcher (interval={intervalMs}ms)");
        _enumerator.DeviceConnected += OnDeviceConnected;
        _enumerator.DeviceDisconnected += OnDeviceDisconnected;
        // Restricted to known controllers so unrelated HID devices (mice, keyboards) are never opened or queried.
        string[]? handled;
        lock (_sync)
        {
            _watching = true;
            handled = _handledPaths?.ToArray();
        }

        _enumerator.StartWatching(ControllerFactory.KnownDeviceIds, intervalMs, handled);
    }

    /// <inheritdoc/>
    public void StopWatching()
    {
        if (!_watching)
        {
            return;
        }

        _log.Debug("Stopping controller watcher");
        lock (_sync)
        {
            _watching = false;
            foreach (Retry retry in _retries.Values)
            {
                retry.Timer?.Dispose();
            }

            _retries.Clear();
        }

        _enumerator.DeviceConnected -= OnDeviceConnected;
        _enumerator.DeviceDisconnected -= OnDeviceDisconnected;
        _enumerator.StopWatching();
    }

    /// <inheritdoc/>
    public void Dispose() => StopWatching();

    /// <summary>
    /// Tries to open the device and create a controller wrapper for it.
    /// A device that is enumerated but cannot be opened (e.g. it is still being
    /// re-enumerated by the OS, or momentarily grabbed by another process) is
    /// skipped instead of crashing the caller.
    /// Virtual controllers created by the Emulation engine are also rejected: they present the
    /// same VID/PID as real hardware, so they are recognized by their pairing-info MAC (see
    /// <see cref="VirtualDeviceFilter"/>).
    /// </summary>
    private IControllerDevice? TryCreate(IHidDeviceInfo info)
    {
        if (!HidDeviceEnumerator.IsControllerUsage(info.UsagePage, (ushort)info.Usage))
        {
            _log.Trace(
                $"Ignoring non-controller HID interface: {info.ProductName} (VID=0x{info.VendorId:X4}, PID=0x{info.ProductId:X4}, usagePage=0x{info.UsagePage:X4}, usage=0x{(ushort)info.Usage:X4})");
            MarkHandled(info.Path);
            return null;
        }

        try
        {
            IControllerDevice? controller = ControllerFactory.Create(_enumerator, info);
            if (controller is DualSenseDevice device && VirtualDeviceFilter.IsKnownVirtualMac(device.PairingInfo?.ClientMac))
            {
                _log.Debug(
                    $"Ignoring this app's virtual controller: {info.ProductName} (MAC={device.PairingInfo?.ClientMac}, path={info.Path})");
                device.Dispose();
                MarkHandled(info.Path);
                return null;
            }

            if (controller is DualSenseDevice senseDevice)
            {
                senseDevice.LinkLost += OnControllerLinkLost;
            }

            MarkHandled(info.Path);
            return controller;
        }
        catch (Exception ex)
        {
            string message =
                $"Skipping controller that could not be opened: {info.ProductName} (VID=0x{info.VendorId:X4}, PID=0x{info.ProductId:X4}, bus={info.BusType}, path={info.Path}); it will be retried while watching";
            if (ScheduleRetry(info.Path))
            {
                _log.Info(message, ex);
            }
            else
            {
                _log.Debug(message, ex);
            }

            return null;
        }
    }

    /// <summary>
    /// Records that a path needs no further attempt and ends its retries.
    /// </summary>
    private void MarkHandled(string path)
    {
        lock (_sync)
        {
            _handledPaths?.Add(path);
            CancelRetry(path);
        }
    }

    /// <summary>
    /// Drops everything known about a path that went away.
    /// </summary>
    private void Forget(string path)
    {
        lock (_sync)
        {
            _handledPaths?.Remove(path);
            CancelRetry(path);
        }
    }

    /// <summary>
    /// Disposes a path's retry timer and resets its back-off. Caller must hold <see cref="_sync"/>.
    /// </summary>
    private void CancelRetry(string path)
    {
        if (_retries.Remove(path, out Retry? retry))
        {
            retry.Timer?.Dispose();
        }
    }

    /// <summary>
    /// Records a failed open and, while watching, schedules the next attempt. A failure in
    /// <see cref="Scan"/> needs no timer: <see cref="StartWatching"/> reports the unhandled path.
    /// </summary>
    /// <returns><c>true</c> for the first failure of this path.</returns>
    private bool ScheduleRetry(string path)
    {
        lock (_sync)
        {
            bool first = !_retries.TryGetValue(path, out Retry? retry);
            if (retry is null)
            {
                retry = new Retry();
                _retries[path] = retry;
            }

            if (_watching)
            {
                TimeSpan next = retry.Delay == TimeSpan.Zero ? FirstRetryDelay : retry.Delay * 2;
                retry.Delay = next < MaxRetryDelay ? next : MaxRetryDelay;
                retry.Timer?.Dispose();
                retry.Timer = _timeProvider.CreateTimer(_ => RetryOpen(path), null, retry.Delay, Timeout.InfiniteTimeSpan);
            }

            return first;
        }
    }

    /// <summary>
    /// Has the watcher report the path again.
    /// </summary>
    private void RetryOpen(string path)
    {
        lock (_sync)
        {
            if (!_retries.ContainsKey(path))
            {
                return;
            }
        }

        _enumerator.InvalidateDevice(path);
    }

    /// <summary>
    /// Handles a lost input link on a device the app still owns. The HID handle is gone even
    /// when the OS keeps the device path, so the controller is reported as disconnected and the
    /// watcher's cached snapshot is invalidated to detect a same-path re-enumeration.
    /// </summary>
    private void OnControllerLinkLost(object? sender, EventArgs e)
    {
        if (sender is not DualSenseDevice device)
        {
            return;
        }

        _log.Info($"Controller input link lost: {device.Info.ProductName} ({device.ControllerType}, bus={device.ConnectionType}, path={device.Info.Path})");
        Forget(device.Info.Path);
        try
        {
            ControllerDisconnected?.Invoke(this,
                new ControllerConnectionEventArgs(DeviceChangeType.Disconnected, device.Info, device.ControllerType, null));
        }
        finally
        {
            _enumerator.InvalidateDevice(device.Info.Path);
        }
    }

    /// <summary>
    /// Handles <see cref="IHidDeviceEnumerator.DeviceConnected"/>.
    /// Tries to create a controller wrapper for the newly connected device;
    /// fires <see cref="ControllerConnected"/> only for recognized controllers.
    /// </summary>
    private void OnDeviceConnected(object? sender, DeviceConnectionEventArgs e)
    {
        IControllerDevice? controller = TryCreate(e.Device);
        if (controller is null)
        {
            return;
        }

        _log.Info($"Controller connected: {e.Device.ProductName} ({controller.ControllerType}, bus={controller.ConnectionType}, path={e.Device.Path})");
        ControllerConnected?.Invoke(this,
            new ControllerConnectionEventArgs(DeviceChangeType.Connected, controller.Info, controller.ControllerType, controller));
    }

    /// <summary>
    /// Handles <see cref="IHidDeviceEnumerator.DeviceDisconnected"/>.
    /// Fires <see cref="ControllerDisconnected"/> only for recognized controllers;
    /// the <see cref="ControllerConnectionEventArgs.Controller"/> property is <c>null</c>
    /// because the device has already been removed.
    /// </summary>
    private void OnDeviceDisconnected(object? sender, DeviceConnectionEventArgs e)
    {
        Forget(e.Device.Path);
        ControllerType type = ControllerFactory.GetType(e.Device);
        if (type == ControllerType.Unknown)
        {
            return;
        }

        _log.Info($"Controller disconnected: {e.Device.ProductName} ({type}, path={e.Device.Path})");
        ControllerDisconnected?.Invoke(this,
            new ControllerConnectionEventArgs(DeviceChangeType.Disconnected, e.Device, type, null));
    }

    /// <summary>
    /// Back-off state of one path that could not be opened.
    /// </summary>
    private sealed class Retry
    {
        public TimeSpan Delay { get; set; }

        public ITimer? Timer { get; set; }
    }
}