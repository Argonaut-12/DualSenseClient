using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Settings;

/// <summary>
/// Why a profile file was refused.
/// </summary>
public enum ProfileFileError
{
    /// <summary>The file was read.</summary>
    None,

    /// <summary>The file is over <see cref="ProfileFile.MaxBytes"/>.</summary>
    TooLarge,

    /// <summary>The file was written by a newer version of the format.</summary>
    NewerVersion,

    /// <summary>The file cannot be read, is not JSON, or is not a profile file.</summary>
    Invalid
}

/// <summary>
/// The outcome of <see cref="ProfileFile.Read"/>.
/// </summary>
/// <param name="Error">Why the file was refused.</param>
/// <param name="Profile">The profile, or <c>null</c> when the file was refused.</param>
/// <param name="Rules">The programs named by the file: only name, executable and window title are set.</param>
public sealed record ProfileFileResult(ProfileFileError Error, Profile? Profile, IReadOnlyList<AutoProfileRule> Rules);

/// <summary>
/// Reads and writes the file used to share one profile. The file carries the profile and the
/// programs of its auto rules, never anything about controllers or other rule settings.
/// </summary>
public static class ProfileFile
{
    /// <summary>Largest file that is read.</summary>
    public const int MaxBytes = 1024 * 1024;

    private const string Format = "dualsense-profile";

    private const int Version = 1;

    private const int MaxNameLength = 64;

    private const int MaxRules = 20;

    private const int MaxPatternLength = 260;

    private static readonly JsonSerializerOptions _options = new JsonSerializerOptions
    {
        WriteIndented = true,
        Converters =
        {
            new JsonStringEnumConverter()
        }
    };

    /// <summary>
    /// Writes a profile and the programs of the rules that use it.
    /// </summary>
    /// <param name="path">The file to write.</param>
    /// <param name="profile">The profile.</param>
    /// <param name="rules">All auto rules; the ones naming the profile are taken.</param>
    public static void Export(string path, Profile profile, IEnumerable<AutoProfileRule> rules)
    {
        JsonArray programs = new JsonArray();
        foreach (AutoProfileRule rule in rules)
        {
            if (!string.Equals(rule.ProfileName, profile.Name, StringComparison.OrdinalIgnoreCase)
                || (rule.ExePattern.Length == 0 && rule.WindowTitle.Length == 0)
                || StripFolders(rule.ExePattern) is not { } exe)
            {
                continue;
            }

            programs.Add((JsonNode)new JsonObject
            {
                // A name holding a path would carry the folders the pattern just lost.
                ["name"] = rule.Name.IndexOfAny(['\\', '/']) < 0 ? rule.Name : string.Empty,
                ["exe"] = exe,
                ["title"] = rule.WindowTitle
            });
        }

        JsonObject root = new JsonObject
        {
            ["format"] = Format,
            ["version"] = Version,
            ["profile"] = JsonSerializer.SerializeToNode(profile, _options),
            ["rules"] = programs
        };
        File.WriteAllText(path, root.ToJsonString(_options));
    }

    /// <summary>
    /// Reads a profile file. Refuses it as a whole or returns a profile whose values are all in
    /// range; a single bad value falls back to its default. Never throws.
    /// </summary>
    /// <param name="path">The file to read.</param>
    public static ProfileFileResult Read(string path)
    {
        try
        {
            FileInfo file = new FileInfo(path);
            if (file.Length > MaxBytes)
            {
                return Refuse(ProfileFileError.TooLarge);
            }

            if (JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) is not JsonObject root
                || root["format"] is not JsonValue format || !format.TryGetValue(out string? formatName) || formatName != Format
                || root["version"] is not JsonValue version || !version.TryGetValue(out double number) || number < Version)
            {
                return Refuse(ProfileFileError.Invalid);
            }

            if (number > Version)
            {
                return Refuse(ProfileFileError.NewerVersion);
            }

            if (root["profile"] is not JsonObject node || ReadProfile(node) is not { } profile)
            {
                return Refuse(ProfileFileError.Invalid);
            }

            return new ProfileFileResult(ProfileFileError.None, profile, ReadRules(root["rules"] as JsonArray));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException
                                              or InvalidOperationException or NotSupportedException)
        {
            return Refuse(ProfileFileError.Invalid);
        }
    }

    private static ProfileFileResult Refuse(ProfileFileError error) => new ProfileFileResult(error, null, []);

    private static Profile? ReadProfile(JsonObject node)
    {
        if (!LenientJsonDeserializer.TryDeserialize(node.ToJsonString(), _options, out Profile profile))
        {
            return null;
        }

        // The lenient merge bypasses these converters, which keep every good field.
        Profile converted = ReadWithConverters(node, "triggers");
        profile.Triggers = converted.Triggers;
        profile.Sticks = ReadWithConverters(node, "sticks").Sticks;
        profile.Gyro = ReadWithConverters(node, "gyro").Gyro;

        ProfileService.NormalizeLightbarSettings(new ProfileSettings
        {
            Profiles = [profile]
        });
        Clamp(profile);
        profile.Name = CleanName(profile.Name);
        return profile;
    }

    private static Profile ReadWithConverters(JsonObject node, string property)
    {
        JsonObject single = new JsonObject
        {
            [property] = node[property]?.DeepClone()
        };
        try
        {
            return JsonSerializer.Deserialize<Profile>(single.ToJsonString(), _options) ?? new Profile();
        }
        catch (JsonException)
        {
            return new Profile();
        }
    }

    private static void Clamp(Profile profile)
    {
        LightbarSettings lightbar = profile.Lightbar;
        if (!Enum.IsDefined(lightbar.Mode))
        {
            lightbar.Mode = LightbarMode.SingleColor;
        }

        lightbar.Brightness = Math.Clamp(lightbar.Brightness, 0, 100);
        lightbar.Speed = Math.Clamp(lightbar.Speed, 0, 100);
        lightbar.BreathMin = Math.Clamp(lightbar.BreathMin, 0, 100);
        lightbar.BreathMax = Math.Clamp(lightbar.BreathMax, 0, 100);
        lightbar.AudioSensitivity = Math.Clamp(lightbar.AudioSensitivity, 0, 100);
        lightbar.BatteryPlayerLedSpeed = Math.Clamp(lightbar.BatteryPlayerLedSpeed, 0, 100);

        profile.MicLed ??= new MicLedSettings();
        profile.MicLed.Mode = Math.Min(profile.MicLed.Mode, (byte)2);
        profile.PlayerLeds ??= new PlayerLedSettings();
        profile.PlayerLeds.Mask = (byte)(profile.PlayerLeds.Mask & 0x1F);

        Clamp(profile.Triggers.Left);
        Clamp(profile.Triggers.Right);
    }

    // The ranges TriggerEffectBuilder.FromSettings enforces.
    private static void Clamp(TriggerEffectSettings? trigger)
    {
        if (trigger is null)
        {
            return;
        }

        if (!Enum.IsDefined(trigger.Mode))
        {
            trigger.Mode = AutoProfileTriggerMode.Off;
        }

        trigger.Start = Math.Clamp(trigger.Start, 0, 9);
        trigger.End = Math.Clamp(trigger.End, 0, 9);
        trigger.Force = Math.Clamp(trigger.Force, 0, 8);
        trigger.Frequency = Math.Clamp(trigger.Frequency, 0, 255);
        trigger.SnapForce = Math.Clamp(trigger.SnapForce, 0, 8);
        trigger.FirstFoot = Math.Clamp(trigger.FirstFoot, 0, 6);
        trigger.SecondFoot = Math.Clamp(trigger.SecondFoot, 0, 7);
        trigger.AmplitudeB = Math.Clamp(trigger.AmplitudeB, 0, 7);
        trigger.Period = Math.Clamp(trigger.Period, 0, 255);
        trigger.EndStrength = Math.Clamp(trigger.EndStrength, 0, 8);
    }

    private static string CleanName(string? name)
    {
        string clean = new string((name ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > MaxNameLength)
        {
            // Do not cut a surrogate pair in half.
            int length = char.IsHighSurrogate(clean[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength;
            clean = clean.Substring(0, length).Trim();
        }

        return clean.Length == 0 ? "Profile" : clean;
    }

    private static List<AutoProfileRule> ReadRules(JsonArray? nodes)
    {
        List<AutoProfileRule> rules = new List<AutoProfileRule>();
        foreach (JsonNode? node in (nodes ?? new JsonArray()).Take(MaxRules))
        {
            if (node is not JsonObject entry)
            {
                continue;
            }

            string exe = ReadString(entry["exe"]);
            string title = ReadString(entry["title"]);
            string name = ReadString(entry["name"]);
            if ((exe.Length == 0 && title.Length == 0) || exe.Length > MaxPatternLength || title.Length > MaxPatternLength)
            {
                continue;
            }

            rules.Add(new AutoProfileRule
            {
                Name = name.Length > MaxPatternLength ? string.Empty : name,
                ExePattern = exe,
                WindowTitle = title
            });
        }

        return rules;
    }

    private static string ReadString(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text)
            ? new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim()
            : string.Empty;

    /// <summary>
    /// Reduces an executable pattern that names folders to the file name, so no user folder is
    /// shared.
    /// </summary>
    /// <param name="pattern">A rule's executable pattern: a plain path, a file name or a regular expression.</param>
    /// <returns>The pattern to share, or <c>null</c> when it cannot be reduced safely.</returns>
    internal static string? StripFolders(string pattern)
    {
        if (pattern.IndexOfAny(['\\', '/']) < 0)
        {
            return pattern;
        }

        // A path as the file picker writes it, or anything that only ever matches literally.
        bool plain = Regex.IsMatch(pattern, @"^\^?[A-Za-z]:(\\[^\\]|/)") || !IsExpression(pattern);
        bool escaped = !plain && (pattern.Contains(@"\\", StringComparison.Ordinal) || pattern.Contains('/'));
        if (!plain && !escaped)
        {
            // Backslashes that only escape punctuation, such as "game\.exe", name no folder.
            return pattern;
        }

        // A group, alternative or class may span the separators.
        if (escaped && Regex.Replace(pattern, @"\\.", string.Empty).IndexOfAny(['(', '|', '[']) >= 0)
        {
            return null;
        }

        string last = escaped
            ? Regex.Split(pattern, @"\\\\|\\/|/")[^1]
            : pattern.Substring(pattern.LastIndexOfAny(['\\', '/']) + 1);

        // Anything but an executable may be a folder, often the user's own name. A bare ".exe"
        // would match every program.
        if (!last.TrimEnd('$').EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || last.TrimStart('\\').TrimEnd('$').Length <= ".exe".Length)
        {
            return null;
        }

        if (escaped)
        {
            // A single backslash before a letter or digit left in the segment may be another separator.
            return IsExpression(last) && !Regex.Replace(last, @"\\[^A-Za-z0-9]", string.Empty).Contains('\\') ? last : null;
        }

        string original = pattern.TrimStart('^').TrimEnd('$');
        foreach (string candidate in new[]
                 {
                     last.TrimEnd('$'), Regex.Escape(last.TrimEnd('$'))
                 })
        {
            AutoProfileRule rule = new AutoProfileRule
            {
                ExePattern = candidate
            };
            if (rule.IsMatch(original, null))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool IsExpression(string pattern)
    {
        try
        {
            _ = new Regex(pattern);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}