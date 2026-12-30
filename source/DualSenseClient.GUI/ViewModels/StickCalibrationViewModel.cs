using System;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DualSenseClient.Controllers;
using DualSenseClient.Controllers.Devices;
using DualSenseClient.Controllers.DualSense.Input;
using DualSenseClient.Core.Models;
using DualSenseClient.GUI.Services;
using DualSenseClient.Logging;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.GUI.ViewModels;

/// <summary>
/// The stick calibration of the selected controller: capture, apply, save and reset.
/// </summary>
public sealed partial class StickCalibrationViewModel : ObservableObject
{
    /// <summary>
    /// Samples at rest when the polling rate is not known yet: about a second over USB.
    /// </summary>
    private const int DefaultRestSamples = 250;

    private static readonly DualSenseClientLogger _log = DualSenseClientLogger.For("StickCalibrationViewModel");

    private readonly ControllerInfoService _controllers;

    private DualSenseDevice? _device;

    private ControllerKey _key;

    private volatile StickCalibrationCapture? _capture;

    // Only touched on the input thread: what the UI was last told.
    private (StickCalibrationPhase Phase, bool CanFinish) _published;

    /// <summary>
    /// Creates the view model.
    /// </summary>
    /// <param name="controllers">The store of the calibrations.</param>
    public StickCalibrationViewModel(ControllerInfoService controllers)
    {
        _controllers = controllers;
    }

    /// <summary>
    /// The saved calibration of the left stick.
    /// </summary>
    public StickCalibrationSide? Left { get; private set; }

    /// <summary>
    /// The saved calibration of the right stick.
    /// </summary>
    public StickCalibrationSide? Right { get; private set; }

    /// <summary>
    /// Whether a capture is running.
    /// </summary>
    public bool IsCapturing
    {
        get
        {
            return _capture is not null;
        }
    }

    /// <summary>
    /// One line saying what to do, or what is saved.
    /// </summary>
    public string Instruction
    {
        get
        {
            string key = _capture?.Phase switch
            {
                StickCalibrationPhase.Rest => "Rest",
                StickCalibrationPhase.Range => "Range",
                _ => Left is null && Right is null ? "None" : "Saved"
            };
            return LocalizationService.GetText($"CustomizationPage.Sticks.Calibration.{key}");
        }
    }

    /// <summary>
    /// Follows the selected controller. A running capture is cancelled.
    /// </summary>
    /// <param name="device">The controller, or null when none is selected.</param>
    /// <param name="key">Its identity.</param>
    public void Attach(DualSenseDevice? device, ControllerKey key)
    {
        Cancel();
        _device = device;
        _key = key;
        Show(device is null ? null : _controllers.GetStickCalibration(key));
    }

    /// <summary>
    /// Starts measuring the raw sticks.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private void Start()
    {
        if (_device is null || _capture is not null)
        {
            return;
        }

        _published = (StickCalibrationPhase.Rest, false);
        _capture = new StickCalibrationCapture(_device.PollingRateHz > 0 ? (int)_device.PollingRateHz : DefaultRestSamples);
        _device.InputReportReceived += OnInputReport;
        NotifyState();
    }

    private bool CanStart() => _device is not null && _capture is null;

    /// <summary>
    /// Saves and applies the measured calibration.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanFinish))]
    private void Finish()
    {
        if (_capture?.Finish() is { } calibration)
        {
            StopListening();
            Store(calibration);
        }
    }

    private bool CanFinish() => _capture?.CanFinish == true;

    /// <summary>
    /// Stops a capture and leaves the saved calibration as it is.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsCapturing))]
    public void Cancel()
    {
        if (_capture is not { } capture)
        {
            return;
        }

        capture.Cancel();
        StopListening();
        NotifyState();
    }

    /// <summary>
    /// Removes the saved calibration.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanReset))]
    private void Reset() => Store(null);

    private bool CanReset() => _device is not null && _capture is null && (Left is not null || Right is not null);

    private void Store(StickCalibrationSettings? calibration)
    {
        _controllers.SaveStickCalibration(_key, calibration);
        _device?.ApplyStickCalibration(calibration);
        _log.Info(calibration is null ? "Stick calibration removed" : "Stick calibration saved");
        Show(calibration);
    }

    private void Show(StickCalibrationSettings? calibration)
    {
        Left = calibration?.Left;
        Right = calibration?.Right;
        OnPropertyChanged(nameof(Left));
        OnPropertyChanged(nameof(Right));
        NotifyState();
    }

    private void StopListening()
    {
        if (_device is not null)
        {
            _device.InputReportReceived -= OnInputReport;
        }

        _capture = null;
    }

    private void OnInputReport(object? sender, InputReport report)
    {
        if (_capture is not { } capture)
        {
            return;
        }

        InputState input = report.Input;
        capture.Feed(input.LeftStickX, input.LeftStickY, input.RightStickX, input.RightStickY);
        (StickCalibrationPhase, bool) state = (capture.Phase, capture.CanFinish);
        if (state != _published)
        {
            _published = state;
            Dispatcher.UIThread.Post(NotifyState);
        }
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(IsCapturing));
        OnPropertyChanged(nameof(Instruction));
        StartCommand.NotifyCanExecuteChanged();
        FinishCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
    }
}