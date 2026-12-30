using DualSenseClient.Controllers.Devices;
using DualSenseClient.Settings.Sections;
using SoundFlow.Abstracts;

namespace DualSenseClient.Controllers.DualSense.Audio;

/// <summary>
/// Plays haptic patterns on a controller's actuators.
/// </summary>
public interface IHapticPatternPlayer : IDisposable
{
    /// <summary>
    /// Raised when a pattern has played to its end or the link was lost; on any thread.
    /// </summary>
    event EventHandler? Finished;

    /// <summary>
    /// Whether a pattern is playing.
    /// </summary>
    bool IsPlaying { get; }

    /// <summary>
    /// Plays the pattern from the beginning, replacing what is playing.
    /// </summary>
    /// <param name="pattern">The pattern; read before the call returns.</param>
    /// <param name="strength">Strength in percent (0-200).</param>
    void Play(HapticPattern pattern, int strength);

    /// <summary>
    /// Stops at once.
    /// </summary>
    void Stop();
}

/// <summary>
/// <see cref="IHapticPatternPlayer"/> on a <see cref="DualSenseAudioPlayer"/>, at special
/// action priority. It changes neither the audio route nor the volumes.
/// </summary>
public sealed class HapticPatternPlayer : IHapticPatternPlayer
{
    // Silence after the pattern, so closing the USB stream does not cut what is still queued.
    private const int TailSamples = 8 * DualSenseAudioPlayer.FramesPerBlock * DualSenseAudioPlayer.Channels;

    private readonly DualSenseDevice _device;

    private readonly DualSenseAudioPlayer _player;

    private readonly Lock _gate = new Lock();

    private bool _disposed;

    /// <inheritdoc/>
    public event EventHandler? Finished;

    /// <summary>
    /// Creates a player for a controller.
    /// </summary>
    /// <param name="device">The controller.</param>
    /// <param name="endpointFinder">Locates the USB render endpoint.</param>
    /// <param name="engine">The shared audio engine.</param>
    public HapticPatternPlayer(DualSenseDevice device, DualSenseAudioEndpointFinder endpointFinder, AudioEngine engine)
    {
        _device = device;
        _player = new DualSenseAudioPlayer(device, endpointFinder, engine)
        {
            Priority = AudioPriority.SpecialAction,
            HapticsOnly = true
        };
        _player.WriterExited += OnWriterExited;
        _device.LinkLost += OnLinkLost;
    }

    /// <inheritdoc/>
    public bool IsPlaying
    {
        get
        {
            return _player.IsPlaying;
        }
    }

    /// <summary>
    /// Whether the writer is still running, which it may briefly after <see cref="Stop"/>.
    /// </summary>
    internal bool IsWriterActive
    {
        get
        {
            return _player.IsWriterActive;
        }
    }

    /// <inheritdoc/>
    public void Play(HapticPattern pattern, int strength)
    {
        float[] pcm = HapticPatternRenderer.Render(pattern);
        Array.Resize(ref pcm, pcm.Length + TailSamples);
        lock (_gate)
        {
            if (_disposed || _device.IsDisposed)
            {
                return;
            }

            _player.OpenSamples(pcm, $"haptic pattern {pattern.Name}");
            _player.ApplyOptions(false, false, false, true, 0, Math.Clamp(strength, 0, 200) / 100f);
            _player.Play();
        }
    }

    /// <inheritdoc/>
    public void Stop()
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _player.Stop();
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _device.LinkLost -= OnLinkLost;
            _player.Dispose();
        }
    }

    private void OnLinkLost(object? sender, EventArgs e)
    {
        Stop();
        Finished?.Invoke(this, EventArgs.Empty);
    }

    private void OnWriterExited(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            // A newer play replaced the writer that is exiting.
            if (_disposed || _player.IsPlaying)
            {
                return;
            }

            _player.Stop();
        }

        Finished?.Invoke(this, EventArgs.Empty);
    }
}