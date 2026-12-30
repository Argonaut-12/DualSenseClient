using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DualSenseClient.Controllers;
using DualSenseClient.Controllers.Devices;
using DualSenseClient.Controllers.DualSense.Triggers;
using DualSenseClient.Controllers.Emulation;
using DualSenseClient.Controllers.Profiles;
using DualSenseClient.Core.Foreground;
using DualSenseClient.Core.Models;
using DualSenseClient.HidHide;
using DualSenseClient.Logging;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.GUI.Services;

/// <summary>
/// Polls the focused program and temporarily applies the matching auto profile rule
/// (profile + emulation mode and variant + trigger effects + forwarded-audio source + hiding) to every tracked controller. Stored bindings are never
/// modified: when no rule matches, the controller's bound profile and stored emulation
/// settings are re-applied and the pre-rule hidden state is restored. Resolved eagerly at startup (see
/// <see cref="Controls.AppSplashScreen"/>) so it runs for the app's lifetime.
/// </summary>
public sealed class AutoProfileCoordinator : IDisposable
{
    /// <summary>
    /// How often the focused program is re-evaluated (same cadence as DS4Windows).
    /// </summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Logger instance.
    /// </summary>
    private static readonly DualSenseClientLogger _log = DualSenseClientLogger.For("AutoProfiles");

    /// <summary>
    /// Tracks the connected controllers.
    /// </summary>
    private readonly IControllerTracker _tracker;

    /// <summary>
    /// Stores the foreground-app auto profile rules.
    /// </summary>
    private readonly AutoProfileService _rules;

    /// <summary>
    /// Resolves the profile bound to a controller for reverting.
    /// </summary>
    private readonly ControllerInfoService _controllers;

    /// <summary>
    /// Stores the controller profiles.
    /// </summary>
    private readonly ProfileService _profiles;

    private readonly IProfileActivation _profileActivation;

    /// <summary>
    /// Applies temporary emulation mode overrides.
    /// </summary>
    private readonly IEmulationService _emulation;

    /// <summary>
    /// Hides or unhides physical controllers per rule.
    /// </summary>
    private readonly IControllerHidingService _hiding;

    /// <summary>
    /// Shows a popup when the applied profile changes.
    /// </summary>
    private readonly INotificationPopupService _popups;

    /// <summary>
    /// Resolves the program currently in focus.
    /// </summary>
    private readonly IForegroundAppProvider _foreground;

    /// <summary>
    /// Polls the focused program, or <c>null</c> on unsupported platforms.
    /// </summary>
    private readonly Timer? _timer;

    /// <summary>
    /// Guards <see cref="_applied"/> and serializes ticks.
    /// </summary>
    private readonly Lock _sync = new Lock();

    /// <summary>
    /// The effective auto state per controller: applied profile name, emulation mode and
    /// variant overrides (<c>null</c> mode means no override), trigger effect snapshots
    /// (<c>null</c> means no override), hiding override (<c>null</c>
    /// means no override), the effective forwarded-audio source (the rule's override,
    /// or the controller's stored setting when the rule leaves it unchanged), and the
    /// rule's audio overrides themselves (<c>null</c> means no override). Compared
    /// every tick so rule edits apply while focus is unchanged.
    /// </summary>
    private readonly Dictionary<DualSenseDevice, (string ProfileName, EmulationMode? Mode, DualSenseVariant? DsVariant,
        DualShock4Variant? Ds4Variant, (int Mode, int Start, int End, int Force, int Frequency, int SnapForce, int FirstFoot, int SecondFoot, int AmplitudeB,
        int Period, int EndStrength)? LeftTrigger,
        (int Mode, int Start, int End, int Force, int Frequency, int SnapForce, int FirstFoot, int SecondFoot, int AmplitudeB, int Period, int EndStrength)?
        RightTrigger, bool? Hide,
        EmulationAudioSource AudioSource, string AudioApp, EmulationAudioSource? RuleAudioSource, string? RuleAudioApp)> _applied =
        new Dictionary<DualSenseDevice, (string, EmulationMode?, DualSenseVariant?, DualShock4Variant?,
            (int, int, int, int, int, int, int, int, int, int, int)?, (int, int, int, int, int, int, int, int, int, int, int)?, bool?, EmulationAudioSource,
            string, EmulationAudioSource?, string?)>();

    /// <summary>
    /// The hidden state per controller before the hiding override was applied,
    /// restored when no hiding rule matches anymore. Only present while overridden.
    /// </summary>
    private readonly Dictionary<DualSenseDevice, bool> _hideBaseline = new Dictionary<DualSenseDevice, bool>();

    /// <summary>
    /// Whether the coordinator was disposed.
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// Creates the coordinator and starts polling the focused program on supported platforms.
    /// </summary>
    public AutoProfileCoordinator(IControllerTracker tracker, AutoProfileService rules, ControllerInfoService controllers,
        ProfileService profiles, IProfileActivation profileActivation, IEmulationService emulation, IForegroundAppProvider foreground,
        INotificationPopupService popups, IControllerHidingService hiding)
    {
        _tracker = tracker;
        _rules = rules;
        _controllers = controllers;
        _profiles = profiles;
        _profileActivation = profileActivation;
        _emulation = emulation;
        _foreground = foreground;
        _popups = popups;
        _hiding = hiding;

        if (_foreground.IsSupported)
        {
            // One-shot rescheduling (not periodic): a slow tick from USB stalls
            // must never pile overlapping polls onto the thread pool.
            _timer = new Timer(OnTick, null, PollInterval, Timeout.InfiniteTimeSpan);
        }
        else
        {
            _log.Debug("Foreground-app switching is not supported on this platform; auto profiles stay idle");
        }
    }

    /// <summary>
    /// Evaluates the focused program against the rules and applies the match per
    /// controller. Never throws: timer callbacks must not take down the process.
    /// Reschedules the next poll so ticks never overlap.
    /// </summary>
    private void OnTick(object? state)
    {
        try
        {
            Poll();
        }
        catch (Exception ex)
        {
            _log.Error("Auto profile poll failed; retrying on the next tick", ex);
        }
        finally
        {
            try
            {
                _timer?.Change(PollInterval, Timeout.InfiniteTimeSpan);
            }
            catch (ObjectDisposedException)
            {
                // Shut down while polling; nothing left to schedule.
            }
        }
    }

    /// <summary>
    /// Runs one poll: resolves the foreground app once, then applies or reverts the
    /// matching rule per tracked controller. Runs on a timer thread.
    /// </summary>
    internal void Poll()
    {
        if (_disposed || !_foreground.IsSupported)
        {
            return;
        }

        ForegroundApp? app = _rules.Settings.Enabled ? _foreground.GetForegroundApp() : null;
        List<DualSenseDevice> devices = _tracker.Controllers.OfType<DualSenseDevice>().ToList();
        HashSet<DualSenseDevice> current = devices.ToHashSet();

        bool emulationChanged = false;
        List<(DualSenseDevice Device, string ProfileName)> notifications = new List<(DualSenseDevice, string)>();
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            foreach (DualSenseDevice stale in _applied.Keys.Where(device => !current.Contains(device)).ToList())
            {
                RestoreHiding(stale);
                _applied.Remove(stale);
            }

            foreach (DualSenseDevice device in devices)
            {
                ControllerKey key = device.Key;
                AutoProfileRule? rule = app is { } foreground
                    ? _rules.FindMatch(foreground.ExePath, foreground.WindowTitle, key)
                    : null;

                string profileName = !string.IsNullOrEmpty(rule?.ProfileName)
                    ? rule.ProfileName
                    : _controllers.GetBoundProfileName(key) ?? ProfileService.DefaultProfileName;
                EmulationMode? mode = rule?.EmulationMode;
                DualSenseVariant? dsVariant = mode == EmulationMode.DualSense ? rule?.DualSenseVariant : null;
                DualShock4Variant? ds4Variant = mode == EmulationMode.DualShock4 ? rule?.DualShock4Variant : null;
                (int Mode, int Start, int End, int Force, int Frequency, int SnapForce, int FirstFoot, int SecondFoot, int AmplitudeB, int Period, int
                    EndStrength)? leftTrigger = SnapshotTrigger(rule?.LeftTrigger);
                (int Mode, int Start, int End, int Force, int Frequency, int SnapForce, int FirstFoot, int SecondFoot, int AmplitudeB, int Period, int
                    EndStrength)? rightTrigger = SnapshotTrigger(rule?.RightTrigger);
                bool? hide = rule?.HideController;
                EmulationAudioSource? ruleAudioSource = rule?.AudioSource;
                string? ruleAudioApp = rule?.AudioApp;
                EmulationSettings storedEmulation = _controllers.GetEmulationSettings(key);
                EmulationAudioSource effectiveAudioSource = ruleAudioSource ?? storedEmulation.Forward.AudioSource;
                string effectiveAudioApp = ruleAudioApp ?? storedEmulation.Forward.AudioApp;

                if (_applied.TryGetValue(device,
                        out (string ProfileName, EmulationMode? Mode, DualSenseVariant? DsVariant, DualShock4Variant? Ds4Variant,
                        (int Mode, int Start, int End, int Force, int Frequency, int SnapForce, int FirstFoot, int SecondFoot, int AmplitudeB, int Period, int
                        EndStrength)? LeftTrigger,
                        (int Mode, int Start, int End, int Force, int Frequency, int SnapForce, int FirstFoot, int SecondFoot, int AmplitudeB, int Period, int
                        EndStrength)? RightTrigger, bool? Hide,
                        EmulationAudioSource AudioSource, string AudioApp, EmulationAudioSource? RuleAudioSource, string? RuleAudioApp) applied)
                    && string.Equals(applied.ProfileName, profileName, StringComparison.OrdinalIgnoreCase)
                    && applied.Mode == mode
                    && applied.DsVariant == dsVariant
                    && applied.Ds4Variant == ds4Variant
                    && applied.LeftTrigger == leftTrigger
                    && applied.RightTrigger == rightTrigger
                    && applied.Hide == hide
                    && applied.AudioSource == effectiveAudioSource
                    && string.Equals(applied.AudioApp, effectiveAudioApp, StringComparison.Ordinal)
                    && applied.RuleAudioSource == ruleAudioSource
                    && string.Equals(applied.RuleAudioApp, ruleAudioApp, StringComparison.Ordinal))
                {
                    continue;
                }

                bool hadPrevious = _applied.TryGetValue(device,
                    out (string ProfileName, EmulationMode? Mode, DualSenseVariant? DsVariant, DualShock4Variant? Ds4Variant,
                    (int Mode, int Start, int End, int Force, int Frequency, int SnapForce, int FirstFoot, int SecondFoot, int AmplitudeB, int Period, int
                    EndStrength)? LeftTrigger,
                    (int Mode, int Start, int End, int Force, int Frequency, int SnapForce, int FirstFoot, int SecondFoot, int AmplitudeB, int Period, int
                    EndStrength)? RightTrigger, bool? Hide,
                    EmulationAudioSource AudioSource, string AudioApp, EmulationAudioSource? RuleAudioSource, string? RuleAudioApp) previous);
                EmulationMode? previousMode = hadPrevious ? previous.Mode : null;
                DualSenseVariant? previousDsVariant = hadPrevious ? previous.DsVariant : null;
                DualShock4Variant? previousDs4Variant = hadPrevious ? previous.Ds4Variant : null;
                EmulationAudioSource? previousRuleAudioSource = hadPrevious ? previous.RuleAudioSource : null;
                string? previousRuleAudioApp = hadPrevious ? previous.RuleAudioApp : null;
                bool profileChanged = hadPrevious
                                      && !string.Equals(previous.ProfileName, profileName, StringComparison.OrdinalIgnoreCase);
                Profile? appliedProfile = ApplyRule(device, profileName, !string.IsNullOrEmpty(rule?.ProfileName), mode, dsVariant,
                    ds4Variant, ruleAudioSource, ruleAudioApp);
                if (profileChanged && appliedProfile is not null)
                {
                    notifications.Add((device, appliedProfile.Name));
                }

                bool hadTrigger = hadPrevious && (previous.LeftTrigger is not null || previous.RightTrigger is not null);
                if (rule?.LeftTrigger is not null || rule?.RightTrigger is not null || hadTrigger)
                {
                    ApplyTriggers(device, rule?.LeftTrigger, rule?.RightTrigger);
                }

                ApplyHiding(device, hide);
                _applied[device] = (profileName, mode, dsVariant, ds4Variant, leftTrigger, rightTrigger, hide, effectiveAudioSource, effectiveAudioApp,
                    ruleAudioSource, ruleAudioApp);
                if (mode != previousMode || dsVariant != previousDsVariant || ds4Variant != previousDs4Variant
                    || ruleAudioSource != previousRuleAudioSource
                    || !string.Equals(ruleAudioApp, previousRuleAudioApp, StringComparison.Ordinal))
                {
                    emulationChanged = true;
                }
            }
        }

        // Outside the lock: GetText calls the UI thread synchronously, and the UI thread may be waiting for _sync.
        foreach ((DualSenseDevice device, string appliedName) in notifications)
        {
            string displayName = _controllers.GetDisplayName(device.Key, device.Info.ProductName);
            string title = LocalizationService.GetText("Notification.AutoProfile.Title");
            string message = string.Format(LocalizationService.GetText("Notification.AutoProfile.Message"),
                displayName, appliedName);
            _popups.ShowMessage(title, message);
        }

        if (emulationChanged)
        {
            _emulation.Refresh();
        }
    }

    /// <summary>
    /// Applies a profile and a temporary emulation mode, variant and forwarded-audio source
    /// override to a controller. Unknown profile names are skipped (the previous lights stay).
    /// A profile named by the rule is recorded as temporary, so re-activations keep it.
    /// Returns the applied profile, if any. Caller must hold <see cref="_sync"/>.
    /// </summary>
    private Profile? ApplyRule(DualSenseDevice device, string profileName, bool fromRule, EmulationMode? mode,
        DualSenseVariant? dsVariant, DualShock4Variant? ds4Variant, EmulationAudioSource? audioSource, string? audioApp)
    {
        Profile? profile = _profiles.GetProfile(profileName);
        _profileActivation.SetTemporaryProfile(device, fromRule ? profile?.Name : null);
        if (profile is not null)
        {
            _log.Info($"Applying auto profile '{profile.Name}' to {device.Info.ProductName}");
            _profileActivation.Activate(device, profile);
        }
        else
        {
            _log.Warning($"Auto profile '{profileName}' not found for {device.Info.ProductName}; leaving lights unchanged");
        }

        _emulation.SetTemporaryOverride(device, new EmulationOverride(
            mode,
            dsVariant,
            ds4Variant,
            audioSource,
            audioApp));
        return profile;
    }

    /// <summary>
    /// Captures a trigger setting as a comparable value snapshot (<c>null</c> stays <c>null</c>).
    /// Snapshots (not the live objects) are compared every tick so in-place slider edits
    /// apply while focus is unchanged.
    /// </summary>
    private static (int Mode, int Start, int End, int Force, int Frequency, int SnapForce, int FirstFoot, int SecondFoot, int AmplitudeB, int Period, int
        EndStrength)? SnapshotTrigger(TriggerEffectSettings? settings)
        => settings is null
            ? null
            : ((int)settings.Mode, settings.Start, settings.End, settings.Force, settings.Frequency, settings.SnapForce, settings.FirstFoot,
                settings.SecondFoot, settings.AmplitudeB, settings.Period, settings.EndStrength);

    /// <summary>
    /// Applies a rule's trigger effects as the <see cref="TriggerOwner.AutoProfile"/> owner.
    /// Unset sides stay with the game; with both unset the owner is released, which restores
    /// the game's effects. Caller must hold <see cref="_sync"/>.
    /// </summary>
    private void ApplyTriggers(DualSenseDevice device, TriggerEffectSettings? left, TriggerEffectSettings? right)
        => device.SetTriggerOverride(TriggerOwner.AutoProfile, TriggerEffectBuilder.FromSettings(left), TriggerEffectBuilder.FromSettings(right));

    /// <summary>
    /// Applies a hiding override to a controller, capturing the pre-rule hidden state
    /// for later restore. A <c>null</c> override restores the captured state.
    /// Unavailable backends and unresolvable devices are no-ops. Caller must hold <see cref="_sync"/>.
    /// </summary>
    private void ApplyHiding(DualSenseDevice device, bool? hide)
    {
        if (!hide.HasValue)
        {
            RestoreHiding(device);
            return;
        }

        if (!TryGetInstanceId(device, out string instanceId))
        {
            return;
        }

        if (!_hideBaseline.ContainsKey(device))
        {
            _hideBaseline[device] = _hiding.IsControllerHidden(instanceId);
        }

        if (_hiding.IsControllerHidden(instanceId) != hide.Value)
        {
            _log.Info($"{(hide.Value ? "Hiding" : "Unhiding")} {device.Info.ProductName} via auto profile");
            _hiding.SetControllerHidden(instanceId, hide.Value);
        }
    }

    /// <summary>
    /// Restores the pre-rule hidden state captured by <see cref="ApplyHiding"/>.
    /// No-op when the controller was never overridden. Caller must hold <see cref="_sync"/>.
    /// </summary>
    private void RestoreHiding(DualSenseDevice device)
    {
        if (!_hideBaseline.TryGetValue(device, out bool baseline))
        {
            return;
        }

        _hideBaseline.Remove(device);
        if (TryGetInstanceId(device, out string instanceId) && _hiding.IsControllerHidden(instanceId) != baseline)
        {
            _log.Info($"Restoring hidden state for {device.Info.ProductName} via auto profile");
            _hiding.SetControllerHidden(instanceId, baseline);
        }
    }

    /// <summary>
    /// Resolves the controller's HID path to the hiding backend identifier.
    /// Returns <c>false</c> when hiding is unavailable or the path cannot be resolved.
    /// </summary>
    private bool TryGetInstanceId(DualSenseDevice device, out string instanceId)
    {
        instanceId = string.Empty;
        if (!_hiding.IsAvailable)
        {
            return false;
        }

        string? path = device.Info.Path;
        return !string.IsNullOrEmpty(path) && _hiding.TryGetInstanceId(path, out instanceId);
    }

    /// <summary>
    /// Stops polling. Temporary emulation overrides die with the emulation service;
    /// stored settings were never modified. Outstanding hiding overrides are restored.
    /// </summary>
    public void Dispose()
    {
        List<(DualSenseDevice Device, bool Baseline)> toRestore;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            toRestore = _hideBaseline.Select(pair => (pair.Key, pair.Value)).ToList();
            _hideBaseline.Clear();
        }

        foreach ((DualSenseDevice device, bool baseline) in toRestore)
        {
            try
            {
                if (TryGetInstanceId(device, out string instanceId) && _hiding.IsControllerHidden(instanceId) != baseline)
                {
                    _hiding.SetControllerHidden(instanceId, baseline);
                }
            }
            catch (Exception ex)
            {
                _log.Warning($"Failed to restore HidHide state for {device.Info.ProductName}; it may stay hidden from games", ex);
            }
        }

        _timer?.Dispose();
    }
}