using DualSenseClient.Controllers.DualSense.Audio;
using DualSenseClient.Logging;
using SoundFlow.Abstracts;
using SoundFlow.Abstracts.Devices;
using SoundFlow.Backends.MiniAudio.Devices;
using SoundFlow.Backends.MiniAudio.Enums;
using SoundFlow.Components;
using SoundFlow.Enums;
using SoundFlow.Providers;
using SoundFlow.Structs;

namespace DualSenseClient.Controllers.DualSense.Audio.Windows;

/// <summary>
/// Renders 48 kHz PCM to the physical DualSense's UAC1 render endpoint (its Windows audio
/// endpoint). The caller feeds 4 channels (audio on 1/2, haptics on 3/4); on Windows the
/// stream is 8-channel with the haptics on 5/6, elsewhere it keeps the 4-channel layout.
/// Opens the endpoint shared, so other programs keep playing on the controller, then
/// exclusive, then as shared stereo (haptics dropped), and feeds it from a bounded queue
/// that drops on overflow so a slow producer cannot stall the pump.
/// </summary>
/// <remarks>
/// <para>
/// The haptic pair begins at half the stream's channel count: a 4-channel stream loses the
/// left actuator on Windows. The queue format must match the open format; samples are
/// delivered as float regardless of the device format.
/// </para>
/// </remarks>
public sealed class DualSenseUsbAudioTarget : IDisposable
{
    /// <summary>
    /// Frames per feed block (10.667 ms at 48 kHz), matching the Bluetooth pump cadence.
    /// </summary>
    public const int FramesPerBlock = DualSenseBtAudioPipeline.FramesPerBlock;

    /// <summary>
    /// Channels of the haptics-capable stream; the haptic pair begins at half of them.
    /// </summary>
    private static readonly int HapticStreamChannels = OperatingSystem.IsWindows() ? 8 : 4;

    /// <summary>
    /// Interleaved samples in one stereo block.
    /// </summary>
    private const int StereoBlockSamples = FramesPerBlock * 2;

    /// <summary>
    /// Haptics-capable DualSense render format: 48 kHz 16-bit, 7.1 on Windows
    /// (FL/FR/FC/LFE/BL/BR/SL/SR) and quadraphonic elsewhere.
    /// </summary>
    private static readonly AudioFormat HapticFormat = new AudioFormat
    {
        Format = SampleFormat.S16,
        Channels = HapticStreamChannels,
        Layout = OperatingSystem.IsWindows() ? ChannelLayout.Surround71 : ChannelLayout.Quad,
        SampleRate = DualSenseBtAudioPipeline.SampleRate
    };

    /// <summary>
    /// Stereo fallback format for endpoints that refuse multichannel streams.
    /// </summary>
    private static readonly AudioFormat StereoFormat = new AudioFormat
    {
        Format = SampleFormat.F32,
        Channels = 2,
        Layout = ChannelLayout.Stereo,
        SampleRate = DualSenseBtAudioPipeline.SampleRate
    };

    /// <summary>
    /// SoundFlow applies a constant-power pan law (≈0.707 per channel) at the center
    /// position, on both the master mixer and every player — two stages equal a 0.5 gain.
    /// Scaling both back up by √2 restores unity so the fed samples reach the device
    /// unattenuated.
    /// </summary>
    private static readonly float UnityGain = MathF.Sqrt(2f);

    /// <summary>
    /// Logger instance.
    /// </summary>
    private static readonly DualSenseClientLogger _log = DualSenseClientLogger.For("DualSenseUsbAudioTarget");

    /// <summary>
    /// The shared audio engine used to open the render device.
    /// </summary>
    private readonly AudioEngine _engine;

    /// <summary>
    /// Locates the DualSense UAC render endpoint.
    /// </summary>
    private readonly DualSenseAudioEndpointFinder _endpointFinder;

    /// <summary>
    /// Serializes start/stop/feed so the pump thread and the owner never race.
    /// </summary>
    private readonly Lock _sync = new Lock();

    /// <summary>
    /// USB render player, or <c>null</c> while the target is stopped.
    /// </summary>
    private SoundPlayer? _player;

    /// <summary>
    /// Queue feeding the USB render player, or <c>null</c> while stopped.
    /// </summary>
    private QueueDataProvider? _queue;

    /// <summary>
    /// WASAPI render device backing <see cref="_player"/>, or <c>null</c> while stopped.
    /// It must be disposed to hand the endpoint back to the OS: an exclusive WASAPI
    /// stream is not released by disposing the player component alone, so leaving it
    /// open makes the next open fail with <c>Result: Busy</c> — e.g. when switching an
    /// active controller from DualSense to DualShock 4 emulation, the new forwarder
    /// then cannot open the pad and USB audio forwarding is disabled.
    /// </summary>
    private AudioPlaybackDevice? _device;

    /// <summary>
    /// Whether the opened stream carries the haptic pair rather than being the shared stereo
    /// fallback.
    /// </summary>
    private bool _hasHaptics;

    /// <summary>
    /// Scratch buffer for one haptics-capable block; channels never written stay zero.
    /// </summary>
    private readonly float[] _hapticScratch = new float[FramesPerBlock * HapticStreamChannels];

    /// <summary>
    /// Scratch buffer for one stereo block converted to float.
    /// </summary>
    private readonly float[] _stereoScratch = new float[StereoBlockSamples];

    /// <summary>
    /// Creates the target backed by the given engine and endpoint finder.
    /// </summary>
    public DualSenseUsbAudioTarget(AudioEngine engine, DualSenseAudioEndpointFinder endpointFinder)
    {
        _engine = engine;
        _endpointFinder = endpointFinder;
    }

    /// <summary>
    /// Whether the render target is currently open.
    /// </summary>
    public bool IsActive
    {
        get
        {
            return _player is not null;
        }
    }

    /// <summary>
    /// Finds the physical DualSense render endpoint and opens it with the haptic pair,
    /// shared first and then exclusive, falling back to shared stereo (audio only). Returns
    /// <c>false</c> when no endpoint is available. Safe to call repeatedly: re-opens after a
    /// stop.
    /// </summary>
    public bool Start()
    {
        lock (_sync)
        {
            if (_player is not null)
            {
                return true;
            }

            DeviceInfo? endpoint = _endpointFinder.FindRenderDevice();
            if (endpoint is null)
            {
                _log.Debug("DualSense render endpoint not found; USB audio forwarding unavailable (is the controller connected by USB?)");
                return false;
            }

            if (!TryOpen(endpoint.Value, HapticFormat, null, true)
                && !TryOpen(endpoint.Value, HapticFormat, CreateExclusiveConfig(), true))
            {
                _log.Info($"No multichannel stream on '{endpoint.Value.Name}'; falling back to shared stereo — haptics are dropped");
                TryOpen(endpoint.Value, StereoFormat, null, false);
            }

            if (_player is not null)
            {
                _log.Debug($"USB audio forwarding started on '{endpoint.Value.Name}' ({(_hasHaptics ? $"{HapticStreamChannels}-channel" : "stereo")})");
            }
            else
            {
                _log.Warning($"DualSense render endpoint '{endpoint.Value.Name}' could not be opened; USB audio forwarding is unavailable for this session");
            }

            return _player is not null;
        }
    }

    /// <summary>
    /// Feeds interleaved 4-channel signed 16-bit PCM (audio on channels 1/2, haptics on
    /// 3/4) to the render target. Must be whole 512-frame blocks; extra frames are
    /// dropped. When the stream fell back to stereo, only the front channels are fed.
    /// </summary>
    public void Feed(ReadOnlySpan<short> interleavedQuad)
    {
        lock (_sync)
        {
            if (_player is null || _queue is null)
            {
                return;
            }

            float[] scratch = _hasHaptics ? _hapticScratch : _stereoScratch;
            int frames = interleavedQuad.Length / 4;
            for (int block = 0; block + FramesPerBlock <= frames; block += FramesPerBlock)
            {
                ExpandBlock(interleavedQuad.Slice(block * 4, FramesPerBlock * 4), scratch);
                _queue.AddSamples(scratch);
            }
        }
    }

    /// <summary>
    /// Converts one 4-channel block into the stream's layout: audio on channels 1/2 and,
    /// when there are more than two, haptics from half the channel count on. Other channels
    /// are left untouched.
    /// </summary>
    /// <param name="interleavedQuad">The 512-frame four-channel source block.</param>
    /// <param name="output">The 512-frame target block; its length sets the channel count.</param>
    internal static void ExpandBlock(ReadOnlySpan<short> interleavedQuad, Span<float> output)
    {
        int channels = output.Length / FramesPerBlock;
        for (int i = 0; i < FramesPerBlock; i++)
        {
            int o = i * channels;
            output[o] = interleavedQuad[i * 4] / 32768f;
            output[o + 1] = interleavedQuad[i * 4 + 1] / 32768f;
            if (channels > 2)
            {
                output[o + channels / 2] = interleavedQuad[i * 4 + 2] / 32768f;
                output[o + channels / 2 + 1] = interleavedQuad[i * 4 + 3] / 32768f;
            }
        }
    }

    /// <summary>
    /// Stops the render target and releases the endpoint. Safe to call repeatedly.
    /// </summary>
    public void Stop()
    {
        lock (_sync)
        {
            StopLocked();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => Stop();

    /// <summary>
    /// Initializes a render device, its queue, and its player with the SoundFlow
    /// unity-gain setup. Returns <c>false</c> and logs a warning when the endpoint
    /// refuses the stream (e.g. exclusive mode is not supported), so callers can
    /// fall back to another configuration.
    /// </summary>
    private bool TryOpen(DeviceInfo endpoint, AudioFormat format, MiniAudioDeviceConfig? config, bool hasHaptics)
    {
        AudioPlaybackDevice? device = null;
        SoundPlayer? player = null;
        try
        {
            device = _engine.InitializePlaybackDevice(endpoint, format, config);
            QueueDataProvider queue = new QueueDataProvider(format, MaxQueueSamples(format), QueueFullBehavior.Drop);
            player = new SoundPlayer(_engine, format, queue);
            device.MasterMixer.AddComponent(player);
            device.MasterMixer.Volume = UnityGain;
            player.Volume = UnityGain;
            player.Play();
            device.Start();

            _player = player;
            _queue = queue;
            _device = device;
            _hasHaptics = hasHaptics;
            return true;
        }
        catch (Exception ex)
        {
            _log.Debug(
                $"Could not open the DualSense render endpoint '{endpoint.Name}' ({format.Channels}-channel, {(config is null ? "shared" : "exclusive")})", ex);
            player?.Dispose();
            device?.Dispose();
            return false;
        }
    }

    /// <summary>
    /// Stops and releases the render target. Caller must hold <see cref="_sync"/>.
    /// </summary>
    private void StopLocked()
    {
        _queue = null;
        _device?.Dispose();
        _device = null;
        _player?.Dispose();
        _player = null;
        _hasHaptics = false;
    }

    /// <summary>
    /// SoundFlow device config that opens a WASAPI exclusive stream with no automatic
    /// SRC, asserting the exact multichannel 16-bit format requested.
    /// </summary>
    private static MiniAudioDeviceConfig CreateExclusiveConfig()
    {
        return new MiniAudioDeviceConfig
        {
            PeriodSizeInFrames = 480,
            Playback = new DeviceSubConfig
            {
                ShareMode = ShareMode.Exclusive
            },
            Wasapi = new WasapiSettings
            {
                NoAutoConvertSRC = true
            }
        };
    }

    /// <summary>
    /// Queue capacity for one render target: half a second of its format. Fills beyond
    /// the cap are dropped rather than blocking the feed.
    /// </summary>
    private static int MaxQueueSamples(AudioFormat format) => (int)(DualSenseBtAudioPipeline.SampleRate * format.Channels * 0.5);
}