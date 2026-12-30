using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace DualSenseClient.Settings.Sections;

/// <summary>
/// How a haptic step's strength develops over its duration.
/// </summary>
public enum HapticShape
{
    /// <summary>
    /// Full strength throughout.
    /// </summary>
    Constant,

    /// <summary>
    /// From nothing to full strength.
    /// </summary>
    FadeIn,

    /// <summary>
    /// From full strength to nothing.
    /// </summary>
    FadeOut
}

/// <summary>
/// One step of a haptic pattern. Both sides at zero is a pause.
/// </summary>
public class HapticStep
{
    /// <summary>
    /// Shortest step in milliseconds.
    /// </summary>
    public const int MinDurationMs = 10;

    /// <summary>
    /// Longest step in milliseconds.
    /// </summary>
    public const int MaxDurationMs = 5000;

    /// <summary>
    /// Lowest frequency in Hz that moves the actuators well.
    /// </summary>
    public const int MinFrequency = 40;

    /// <summary>
    /// Highest frequency in Hz.
    /// </summary>
    public const int MaxFrequency = 250;

    /// <summary>
    /// Gets or sets the duration in milliseconds.
    /// </summary>
    [JsonPropertyName("duration_ms")]
    public int DurationMs { get; set; } = 100;

    /// <summary>
    /// Gets or sets the left strength in percent.
    /// </summary>
    [JsonPropertyName("left")]
    public int Left { get; set; } = 100;

    /// <summary>
    /// Gets or sets the right strength in percent.
    /// </summary>
    [JsonPropertyName("right")]
    public int Right { get; set; } = 100;

    /// <summary>
    /// Gets or sets the frequency in Hz; low is soft, high is sharp.
    /// </summary>
    [JsonPropertyName("frequency")]
    public int Frequency { get; set; } = 80;

    /// <summary>
    /// Gets or sets the envelope shape.
    /// </summary>
    [JsonPropertyName("shape")]
    public HapticShape Shape { get; set; }

    /// <summary>
    /// Creates a copy.
    /// </summary>
    public HapticStep Clone() => (HapticStep)MemberwiseClone();
}

/// <summary>
/// A named sequence of haptic steps.
/// </summary>
public class HapticPattern
{
    /// <summary>
    /// Most steps in a pattern.
    /// </summary>
    public const int MaxSteps = 16;

    /// <summary>
    /// Most repeats.
    /// </summary>
    public const int MaxRepeat = 20;

    /// <summary>
    /// Longest pattern, all repeats included, in milliseconds.
    /// </summary>
    public const int MaxTotalMs = 10000;

    /// <summary>
    /// Gets or sets the identifier special actions refer to.
    /// </summary>
    [JsonPropertyName("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// Gets or sets the display name; for a built-in pattern, its localization key.
    /// </summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the steps.
    /// </summary>
    [JsonPropertyName("steps")]
    public List<HapticStep> Steps { get; set; } = [];

    /// <summary>
    /// Gets or sets how often the steps play.
    /// </summary>
    [JsonPropertyName("repeat")]
    public int Repeat { get; set; } = 1;

    /// <summary>
    /// The length of all repeats in milliseconds.
    /// </summary>
    [JsonIgnore]
    public int TotalMs
    {
        get
        {
            return Steps.Sum(step => step.DurationMs) * Repeat;
        }
    }

    /// <summary>
    /// Creates a deep copy with the same identifier.
    /// </summary>
    public HapticPattern Clone() => new HapticPattern
    {
        Id = Id,
        Name = Name,
        Repeat = Repeat,
        Steps = Steps.Select(step => step.Clone()).ToList()
    };
}

/// <summary>
/// The content of <c>haptic_patterns.json</c>: the user's patterns only.
/// </summary>
public class HapticPatternsSettings
{
    /// <summary>
    /// Gets or sets the user's patterns.
    /// </summary>
    [JsonPropertyName("patterns")]
    public List<HapticPattern> Patterns { get; set; } = [];
}

/// <summary>
/// Reads the pattern list leniently: values out of range are clamped, and a malformed step or
/// pattern is skipped without losing the others. Registered in the store's options, because the
/// lenient deserializer reads a top-level list without the property's attributes.
/// </summary>
internal sealed class HapticPatternListConverter : JsonConverter<List<HapticPattern>>
{
    /// <inheritdoc/>
    public override List<HapticPattern> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        List<HapticPattern> patterns = [];
        if (JsonNode.Parse(ref reader) is JsonArray array)
        {
            foreach (JsonNode? node in array)
            {
                if (ReadPattern(node) is { } pattern)
                {
                    patterns.Add(pattern);
                }
            }
        }

        return patterns;
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, List<HapticPattern> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (HapticPattern pattern in value)
        {
            JsonSerializer.Serialize(writer, pattern, options);
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// Reads one pattern; null when it has no usable step.
    /// </summary>
    private static HapticPattern? ReadPattern(JsonNode? node)
    {
        if (node is not JsonObject pattern || pattern["steps"] is not JsonArray array)
        {
            return null;
        }

        List<HapticStep> steps = array.Select(ReadStep).OfType<HapticStep>().Take(HapticPattern.MaxSteps).ToList();
        if (steps.Count == 0)
        {
            return null;
        }

        return new HapticPattern
        {
            Id = Guid.TryParse(ReadString(pattern["id"]), out Guid id) ? id : Guid.NewGuid(),
            Name = ReadString(pattern["name"]) ?? string.Empty,
            Repeat = Math.Clamp(TryReadInt(pattern, "repeat", 1, out int repeat) ? repeat : 1, 1, HapticPattern.MaxRepeat),
            Steps = steps
        };
    }

    /// <summary>
    /// Reads one step; null when it is not an object or a number in it is not a number.
    /// </summary>
    private static HapticStep? ReadStep(JsonNode? node)
    {
        if (node is not JsonObject step
            || !TryReadInt(step, "duration_ms", 100, out int duration)
            || !TryReadInt(step, "left", 100, out int left)
            || !TryReadInt(step, "right", 100, out int right)
            || !TryReadInt(step, "frequency", 80, out int frequency))
        {
            return null;
        }

        return new HapticStep
        {
            DurationMs = Math.Clamp(duration, HapticStep.MinDurationMs, HapticStep.MaxDurationMs),
            Left = Math.Clamp(left, 0, 100),
            Right = Math.Clamp(right, 0, 100),
            Frequency = Math.Clamp(frequency, HapticStep.MinFrequency, HapticStep.MaxFrequency),
            Shape = Enum.TryParse(ReadString(step["shape"]), true, out HapticShape shape) && Enum.IsDefined(shape)
                ? shape
                : HapticShape.Constant
        };
    }

    /// <summary>
    /// Reads a whole number; a missing member gives the fallback.
    /// </summary>
    private static bool TryReadInt(JsonObject node, string name, int fallback, out int value)
    {
        value = fallback;
        return node[name] is null || (node[name] is JsonValue number && number.TryGetValue(out value));
    }

    /// <summary>
    /// Reads a string, null for anything else.
    /// </summary>
    private static string? ReadString(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;
}