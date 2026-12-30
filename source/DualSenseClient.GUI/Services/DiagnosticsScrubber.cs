using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DualSenseClient.GUI.Services;

/// <summary>
/// Removes personal data from any text that goes into a diagnostics export.
/// </summary>
internal sealed partial class DiagnosticsScrubber
{
    private readonly string _userName;

    private readonly string _machineName;

    private readonly Regex? _profile;

    private readonly Regex? _userDirectory;

    private readonly IReadOnlyList<(string Value, string Placeholder)> _quoted;

    /// <summary>
    /// Creates a scrubber for one user and machine.
    /// </summary>
    /// <param name="userName">The account name.</param>
    /// <param name="userProfile">The profile folder.</param>
    /// <param name="machineName">The computer name.</param>
    /// <param name="quotedNames">User-chosen names, replaced where the log quotes them.</param>
    public DiagnosticsScrubber(string userName, string userProfile, string machineName,
        IEnumerable<(string Value, string Placeholder)>? quotedNames = null)
    {
        _userName = userName;
        _machineName = machineName;
        string[] segments = userProfile.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length > 1)
        {
            // Also matches forward slashes and the doubled backslashes of escaped text.
            string prefix = userProfile.StartsWith('/') ? "/" : string.Empty;
            _profile = new Regex(prefix + string.Join(@"[\\/]+", segments.Select(Regex.Escape)) + @"(?![\p{L}\p{N}])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        if (userName.Length > 0)
        {
            _userDirectory = new Regex(@"(?:[A-Z]:[\\/]+Users|/home)[\\/]+" + Regex.Escape(userName) + @"(?![\p{L}\p{N}])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        _quoted = (quotedNames ?? []).Where(n => !string.IsNullOrWhiteSpace(n.Value)).ToList();
    }

    /// <summary>
    /// Removes personal data from <paramref name="text"/>.
    /// </summary>
    /// <param name="text">Any text.</param>
    /// <returns>The text safe to share.</returns>
    public string Scrub(string text)
    {
        foreach ((string value, string placeholder) in _quoted)
        {
            text = text.Replace($"'{value}'", $"'{placeholder}'", StringComparison.OrdinalIgnoreCase);
        }

        text = AudioFile().Replace(text, "<audio file>");
        text = _profile?.Replace(text, "%USERPROFILE%") ?? text;
        text = _userDirectory?.Replace(text, "%USERPROFILE%") ?? text;
        text = OtherProfile().Replace(text, "%USERPROFILE%");
        text = QuotedPath().Replace(text, @"$1\...$2");
        text = InstanceId().Replace(text, "<serial>");
        text = SerialValue().Replace(text, "$1<serial>");
        text = SeparatedAddress().Replace(text, "<mac>");
        text = BareAddress().Replace(text, "<mac>");
        text = ReplaceWord(text, _machineName, "<machine>");
        return ReplaceWord(text, _userName, "<user>");
    }

    private static string ReplaceWord(string text, string word, string placeholder)
    {
        return word.Length == 0
            ? text
            : Regex.Replace(text, @"(?<![\p{L}\p{N}])" + Regex.Escape(word) + @"(?![\p{L}\p{N}])", placeholder,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    // Music file names, as the audio player logs them.
    [GeneratedRegex(@"(?<=')[^'\r\n]*\.(?:mp3|wav|flac|ogg|m4a|aac|wma|opus|aiff)(?=')|(?<=Playback started \()[^\r\n]*(?=\))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AudioFile();

    [GeneratedRegex(@"(?:[A-Z]:[\\/]+Users|/home)[\\/]+[^\\/'""\r\n:*?<>|]+(?=[\\/'""])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OtherProfile();

    // The folders of a quoted path name other programs and private directories; the file name stays.
    [GeneratedRegex(@"(?<=')(%USERPROFILE%|[A-Z]:|/home|/Users)(?:[\\/]+[^\\/'\r\n]+)+(?=[\\/])([\\/]+[^\\/'\r\n]*)(?=')",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuotedPath();

    // The last part of a USB instance id is the device's serial number when it has one.
    [GeneratedRegex(@"(?<=usb[\\#]+vid_[0-9a-f]{4}&pid_[0-9a-f]{4}(?:&mi_[0-9a-f]{2})?[\\#]+)[^\\#\s'""]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InstanceId();

    [GeneratedRegex(@"(serial(?:[ _]?number)?[""']?\s*[:=]\s*[""']?)[0-9A-Z_-]{4,}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SerialValue();

    // Six hex pairs with one separator, and not a part of a longer hex dump. Both cases are spelled
    // out: the generator cannot compile a backreference that ignores case.
    [GeneratedRegex(
        @"(?<![0-9A-Fa-f])(?<!(?<![0-9A-Za-z])[0-9A-Fa-f]{2}[:_-])[0-9A-Fa-f]{2}([:_-])(?:[0-9A-Fa-f]{2}\1){4}[0-9A-Fa-f]{2}(?![0-9A-Fa-f])(?![:_-][0-9A-Fa-f]{2}(?![0-9A-Za-z]))",
        RegexOptions.CultureInvariant)]
    private static partial Regex SeparatedAddress();

    // Twelve hex digits on their own; the last group of a GUID is left alone.
    [GeneratedRegex(@"(?<![0-9A-F])(?<![0-9A-F]{4}-)[0-9A-F]{12}(?![0-9A-F])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BareAddress();
}