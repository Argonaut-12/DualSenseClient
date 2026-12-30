using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace DualSenseClient.Settings.Sections;

/// <summary>
/// Deadzone and sensitivity of one stick, as games see it through the virtual controller.
/// </summary>
public class StickSettings
{
    /// <summary>
    /// Largest deadzone in percent.
    /// </summary>
    public const int MaxDeadzone = 50;

    /// <summary>
    /// Largest sensitivity; the smallest is its negative.
    /// </summary>
    public const int MaxSensitivity = 100;

    /// <summary>
    /// Gets or sets the radial deadzone in percent (0 to <see cref="MaxDeadzone"/>).
    /// </summary>
    [JsonPropertyName("deadzone")]
    public int Deadzone { get; set; }

    /// <summary>
    /// Gets or sets the response curve: negative is finer near the centre, positive is faster.
    /// </summary>
    [JsonPropertyName("sensitivity")]
    public int Sensitivity { get; set; }

    /// <summary>
    /// Creates a copy.
    /// </summary>
    public StickSettings Clone() => (StickSettings)MemberwiseClone();
}

/// <summary>
/// The stick settings of a <see cref="Profile"/>.
/// </summary>
public class ProfileStickSettings
{
    /// <summary>
    /// Gets or sets the left stick. Never <c>null</c>.
    /// </summary>
    [JsonPropertyName("left")]
    public StickSettings Left { get; set; } = new StickSettings();

    /// <summary>
    /// Gets or sets the right stick. Never <c>null</c>.
    /// </summary>
    [JsonPropertyName("right")]
    public StickSettings Right { get; set; } = new StickSettings();

    /// <summary>
    /// Creates a deep copy.
    /// </summary>
    public ProfileStickSettings Clone() =>
        new ProfileStickSettings
        {
            Left = Left.Clone(),
            Right = Right.Clone()
        };
}

/// <summary>
/// The measured rest position and travel of one physical stick, in report bytes.
/// </summary>
public class StickCalibrationSide
{
    /// <summary>
    /// Gets or sets the horizontal rest position.
    /// </summary>
    [JsonPropertyName("center_x")]
    public byte CenterX { get; set; }

    /// <summary>
    /// Gets or sets the vertical rest position.
    /// </summary>
    [JsonPropertyName("center_y")]
    public byte CenterY { get; set; }

    /// <summary>
    /// Gets or sets the lowest horizontal value.
    /// </summary>
    [JsonPropertyName("min_x")]
    public byte MinX { get; set; }

    /// <summary>
    /// Gets or sets the highest horizontal value.
    /// </summary>
    [JsonPropertyName("max_x")]
    public byte MaxX { get; set; }

    /// <summary>
    /// Gets or sets the lowest vertical value.
    /// </summary>
    [JsonPropertyName("min_y")]
    public byte MinY { get; set; }

    /// <summary>
    /// Gets or sets the highest vertical value.
    /// </summary>
    [JsonPropertyName("max_y")]
    public byte MaxY { get; set; }
}

/// <summary>
/// The stick calibration of one physical controller. A <c>null</c> side is uncalibrated.
/// </summary>
public class StickCalibrationSettings
{
    /// <summary>
    /// Gets or sets the left stick.
    /// </summary>
    [JsonPropertyName("left")]
    public StickCalibrationSide? Left { get; set; }

    /// <summary>
    /// Gets or sets the right stick.
    /// </summary>
    [JsonPropertyName("right")]
    public StickCalibrationSide? Right { get; set; }
}

/// <summary>
/// Reads <see cref="ProfileStickSettings"/> leniently, so a malformed value does not lose the
/// profile list it is deserialized with.
/// </summary>
internal sealed class ProfileStickSettingsConverter : JsonConverter<ProfileStickSettings>
{
    /// <inheritdoc/>
    public override ProfileStickSettings Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        JsonObject? node = JsonNode.Parse(ref reader) as JsonObject;
        return new ProfileStickSettings
        {
            Left = ReadSide(node?["left"]),
            Right = ReadSide(node?["right"])
        };
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ProfileStickSettings value, JsonSerializerOptions options)
        => JsonSerializer.Serialize(writer, value, options);

    /// <summary>
    /// Reads one stick; missing or malformed values keep their defaults.
    /// </summary>
    private static StickSettings ReadSide(JsonNode? node)
    {
        JsonObject? side = node as JsonObject;
        return new StickSettings
        {
            Deadzone = Math.Clamp(ReadInt(side?["deadzone"]), 0, StickSettings.MaxDeadzone),
            Sensitivity = Math.Clamp(ReadInt(side?["sensitivity"]), -StickSettings.MaxSensitivity, StickSettings.MaxSensitivity)
        };
    }

    /// <summary>
    /// Reads a whole number, zero for anything else.
    /// </summary>
    private static int ReadInt(JsonNode? node) => node is JsonValue value && value.TryGetValue(out int number) ? number : 0;
}

/// <summary>
/// Reads <see cref="StickCalibrationSettings"/> leniently, so a malformed value does not lose the
/// controller list it is deserialized with.
/// </summary>
internal sealed class StickCalibrationSettingsConverter : JsonConverter<StickCalibrationSettings>
{
    /// <inheritdoc/>
    public override StickCalibrationSettings? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (JsonNode.Parse(ref reader) is not JsonObject node)
        {
            return null;
        }

        return new StickCalibrationSettings
        {
            Left = ReadSide(node["left"]),
            Right = ReadSide(node["right"])
        };
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, StickCalibrationSettings value, JsonSerializerOptions options)
        => JsonSerializer.Serialize(writer, value, options);

    /// <summary>
    /// Reads one stick; a side with any missing or malformed value is uncalibrated.
    /// </summary>
    private static StickCalibrationSide? ReadSide(JsonNode? node)
    {
        if (node is JsonObject side
            && TryRead(side, "center_x", out byte centerX) && TryRead(side, "center_y", out byte centerY)
            && TryRead(side, "min_x", out byte minX) && TryRead(side, "max_x", out byte maxX)
            && TryRead(side, "min_y", out byte minY) && TryRead(side, "max_y", out byte maxY))
        {
            return new StickCalibrationSide
            {
                CenterX = centerX,
                CenterY = centerY,
                MinX = minX,
                MaxX = maxX,
                MinY = minY,
                MaxY = maxY
            };
        }

        return null;
    }

    /// <summary>
    /// Reads one byte member.
    /// </summary>
    private static bool TryRead(JsonObject side, string name, out byte value)
    {
        value = 0;
        return side[name] is JsonValue number && number.TryGetValue(out value);
    }
}