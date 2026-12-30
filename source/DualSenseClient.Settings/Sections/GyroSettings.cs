using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace DualSenseClient.Settings.Sections;

/// <summary>
/// When gyro aiming moves the right stick of the virtual controller.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<GyroAimingMode>))]
public enum GyroAimingMode
{
    /// <summary>
    /// Never.
    /// </summary>
    [JsonStringEnumMemberName("off")] Off,

    /// <summary>
    /// While L2 is pressed.
    /// </summary>
    [JsonStringEnumMemberName("while_l2")] WhileL2,

    /// <summary>
    /// While a finger touches the touchpad.
    /// </summary>
    [JsonStringEnumMemberName("while_touchpad")]
    WhileTouchpad,

    /// <summary>
    /// All the time.
    /// </summary>
    [JsonStringEnumMemberName("always")] Always
}

/// <summary>
/// The gyro aiming settings of a <see cref="Profile"/>.
/// </summary>
public class GyroSettings
{
    /// <summary>
    /// Slowest sensitivity.
    /// </summary>
    public const int MinSensitivity = 1;

    /// <summary>
    /// Fastest sensitivity.
    /// </summary>
    public const int MaxSensitivity = 100;

    /// <summary>
    /// Sensitivity of a new profile.
    /// </summary>
    public const int DefaultSensitivity = 50;

    /// <summary>
    /// Largest game deadzone in percent.
    /// </summary>
    public const int MaxGameDeadzone = 30;

    /// <summary>
    /// Game deadzone of a new profile, in percent.
    /// </summary>
    public const int DefaultGameDeadzone = 15;

    /// <summary>
    /// Gets or sets when the gyro moves the stick.
    /// </summary>
    [JsonPropertyName("mode")]
    public GyroAimingMode Mode { get; set; }

    /// <summary>
    /// Gets or sets how little turning fully deflects the stick (1 to 100).
    /// </summary>
    [JsonPropertyName("sensitivity")]
    public int Sensitivity { get; set; } = DefaultSensitivity;

    /// <summary>
    /// Gets or sets whether left and right are swapped.
    /// </summary>
    [JsonPropertyName("invert_x")]
    public bool InvertX { get; set; }

    /// <summary>
    /// Gets or sets whether up and down are swapped.
    /// </summary>
    [JsonPropertyName("invert_y")]
    public bool InvertY { get; set; }

    /// <summary>
    /// Gets or sets the deadzone of the game in percent; any movement starts beyond it.
    /// </summary>
    [JsonPropertyName("game_deadzone")]
    public int GameDeadzone { get; set; } = DefaultGameDeadzone;

    /// <summary>
    /// Creates a copy.
    /// </summary>
    public GyroSettings Clone() => (GyroSettings)MemberwiseClone();
}

/// <summary>
/// Reads <see cref="GyroSettings"/> leniently, so a malformed value only loses itself.
/// </summary>
internal sealed class ProfileGyroSettingsConverter : JsonConverter<GyroSettings>
{
    /// <inheritdoc/>
    public override GyroSettings Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        JsonObject? node = JsonNode.Parse(ref reader) as JsonObject;
        return new GyroSettings
        {
            Mode = ReadMode(node?["mode"]),
            Sensitivity = Math.Clamp(ReadInt(node?["sensitivity"], GyroSettings.DefaultSensitivity),
                GyroSettings.MinSensitivity, GyroSettings.MaxSensitivity),
            InvertX = ReadBool(node?["invert_x"]),
            InvertY = ReadBool(node?["invert_y"]),
            GameDeadzone = Math.Clamp(ReadInt(node?["game_deadzone"], GyroSettings.DefaultGameDeadzone), 0, GyroSettings.MaxGameDeadzone)
        };
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, GyroSettings value, JsonSerializerOptions options)
        => JsonSerializer.Serialize(writer, value, options);

    /// <summary>
    /// Reads the mode; anything unknown is off.
    /// </summary>
    private static GyroAimingMode ReadMode(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text)
            ? text switch
            {
                "while_l2" => GyroAimingMode.WhileL2,
                "while_touchpad" => GyroAimingMode.WhileTouchpad,
                "always" => GyroAimingMode.Always,
                _ => GyroAimingMode.Off
            }
            : GyroAimingMode.Off;

    private static int ReadInt(JsonNode? node, int fallback) =>
        node is JsonValue value && value.TryGetValue(out int number) ? number : fallback;

    private static bool ReadBool(JsonNode? node) => node is JsonValue value && value.TryGetValue(out bool flag) && flag;
}