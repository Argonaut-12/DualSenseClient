using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace DualSenseClient.Settings.Sections;

/// <summary>
/// The adaptive trigger effects of a <see cref="Profile"/>. A <c>null</c> side is left alone;
/// a setting with <see cref="AutoProfileTriggerMode.Off"/> is an explicit off.
/// </summary>
public class ProfileTriggerSettings
{
    /// <summary>
    /// Gets or sets whether the effects also replace the game's. Otherwise they apply only while
    /// the game has no effect of its own.
    /// </summary>
    [JsonPropertyName("override_game")]
    public bool OverrideGame { get; set; }

    /// <summary>
    /// Gets or sets the L2 effect.
    /// </summary>
    [JsonPropertyName("left")]
    public TriggerEffectSettings? Left { get; set; }

    /// <summary>
    /// Gets or sets the R2 effect.
    /// </summary>
    [JsonPropertyName("right")]
    public TriggerEffectSettings? Right { get; set; }

    /// <summary>
    /// Creates a deep copy.
    /// </summary>
    public ProfileTriggerSettings Clone() =>
        new ProfileTriggerSettings
        {
            OverrideGame = OverrideGame,
            Left = Left?.Clone(),
            Right = Right?.Clone()
        };
}

/// <summary>
/// Reads <see cref="ProfileTriggerSettings"/> leniently. The profile list is deserialized as a
/// whole, so without this one malformed value here would lose every profile.
/// </summary>
internal sealed class ProfileTriggerSettingsConverter : JsonConverter<ProfileTriggerSettings>
{
    /// <inheritdoc/>
    public override ProfileTriggerSettings Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        ProfileTriggerSettings settings = new ProfileTriggerSettings();
        if (JsonNode.Parse(ref reader) is JsonObject node)
        {
            settings.OverrideGame = node["override_game"] is JsonValue value && value.TryGetValue(out bool overrideGame) && overrideGame;
            settings.Left = ReadSide(node["left"], options);
            settings.Right = ReadSide(node["right"], options);
        }

        return settings;
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ProfileTriggerSettings value, JsonSerializerOptions options)
        => JsonSerializer.Serialize(writer, value, options);

    /// <summary>
    /// Reads one side; anything but an object leaves the trigger alone.
    /// </summary>
    private static TriggerEffectSettings? ReadSide(JsonNode? node, JsonSerializerOptions options)
        => node is JsonObject side ? LenientJsonDeserializer.Deserialize<TriggerEffectSettings>(side.ToJsonString(), options) : null;
}