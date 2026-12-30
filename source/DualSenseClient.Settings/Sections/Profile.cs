using System.Text.Json.Serialization;

namespace DualSenseClient.Settings.Sections;

/// <summary>
/// A named controller profile storing a lightbar color preset, microphone LED mode,
/// player LED layout, and adaptive trigger effects that can be applied to a controller.
/// </summary>
public class Profile
{
    /// <summary>
    /// Backing field for <see cref="Sticks"/>.
    /// </summary>
    private ProfileStickSettings _sticks = new ProfileStickSettings();

    /// <summary>
    /// Backing field for <see cref="Gyro"/>.
    /// </summary>
    private GyroSettings _gyro = new GyroSettings();

    /// <summary>
    /// Backing field for <see cref="Triggers"/>.
    /// </summary>
    private ProfileTriggerSettings _triggers = new ProfileTriggerSettings();

    /// <summary>
    /// Gets or sets the unique profile name used to reference it from controller bindings.
    /// </summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = "Profile";

    /// <summary>
    /// Gets or sets whether the profile's lightbar, player LEDs, and microphone LED take
    /// precedence over the virtual controller's forwarded lighting.
    /// </summary>
    [JsonPropertyName("override_virtual_lights")]
    public bool OverrideVirtualLights { get; set; }

    /// <summary>
    /// Gets or sets the lightbar color preset.
    /// </summary>
    [JsonPropertyName("lightbar")]
    public LightbarSettings Lightbar { get; set; } = new LightbarSettings();

    /// <summary>
    /// Gets or sets the microphone LED mode.
    /// </summary>
    [JsonPropertyName("mic_led")]
    public MicLedSettings MicLed { get; set; } = new MicLedSettings();

    /// <summary>
    /// Gets or sets the player LED layout.
    /// </summary>
    [JsonPropertyName("player_leds")]
    public PlayerLedSettings PlayerLeds { get; set; } = new PlayerLedSettings();

    /// <summary>
    /// Gets or sets the adaptive trigger effects. Never <c>null</c>.
    /// </summary>
    [JsonPropertyName("triggers")]
    [JsonConverter(typeof(ProfileTriggerSettingsConverter))]
    public ProfileTriggerSettings Triggers
    {
        get
        {
            return _triggers;
        }
        set
        {
            _triggers = value ?? new ProfileTriggerSettings();
        }
    }

    /// <summary>
    /// Gets or sets the stick deadzone and sensitivity. Never <c>null</c>.
    /// </summary>
    [JsonPropertyName("sticks")]
    [JsonConverter(typeof(ProfileStickSettingsConverter))]
    public ProfileStickSettings Sticks
    {
        get
        {
            return _sticks;
        }
        set
        {
            _sticks = value ?? new ProfileStickSettings();
        }
    }

    /// <summary>
    /// Gets or sets gyro aiming. Never <c>null</c>.
    /// </summary>
    [JsonPropertyName("gyro")]
    [JsonConverter(typeof(ProfileGyroSettingsConverter))]
    public GyroSettings Gyro
    {
        get
        {
            return _gyro;
        }
        set
        {
            _gyro = value ?? new GyroSettings();
        }
    }
}