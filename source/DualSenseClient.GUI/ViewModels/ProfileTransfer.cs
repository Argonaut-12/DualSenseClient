using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DualSenseClient.GUI.Services;
using DualSenseClient.Logging;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.GUI.ViewModels;

/// <summary>
/// Exports and imports profiles, with the dialogs that go with it.
/// </summary>
internal sealed class ProfileTransfer
{
    private static readonly DualSenseClientLogger _log = DualSenseClientLogger.For("ProfileTransfer");

    private readonly ProfileService _profiles;

    private readonly AutoProfileService _rules;

    private readonly IMessageBoxService _messageBox;

    /// <summary>
    /// Creates the transfer over the profile and auto profile stores.
    /// </summary>
    public ProfileTransfer(ProfileService profiles, AutoProfileService rules, IMessageBoxService messageBox)
    {
        _profiles = profiles;
        _rules = rules;
        _messageBox = messageBox;
    }

    /// <summary>
    /// Writes a profile and the programs of its auto rules to a file; shows an error on failure.
    /// </summary>
    public async Task ExportAsync(Profile profile, string path)
    {
        try
        {
            ProfileFile.Export(path, profile, _rules.GetSnapshot());
        }
        catch (Exception ex)
        {
            _log.Error($"Failed to export profile '{profile.Name}'", ex);
            await _messageBox.ShowErrorAsync(
                LocalizationService.GetText("CustomizationPage.Profiles.Export.Error.Title"),
                LocalizationService.GetText("CustomizationPage.Profiles.Export.Error.Message"));
        }
    }

    /// <summary>
    /// Adds the profile of a file, then offers to link the programs it names.
    /// </summary>
    /// <param name="path">The file to read.</param>
    /// <param name="imported">Called with the added profile, before any question is asked.</param>
    public async Task ImportAsync(string path, Action<Profile> imported)
    {
        try
        {
            ProfileFileResult result = ProfileFile.Read(path);
            if (result.Profile is not { } profile)
            {
                string reason = result.Error switch
                {
                    ProfileFileError.TooLarge => "TooLarge",
                    ProfileFileError.NewerVersion => "Newer",
                    _ => "Invalid"
                };
                await ShowImportErrorAsync(reason);
                return;
            }

            _profiles.ImportProfile(profile);
            imported(profile);
            await LinkAsync(profile.Name, result.Rules);
        }
        catch (Exception ex)
        {
            _log.Error("Failed to import a profile", ex);
            await ShowImportErrorAsync("Save");
        }
    }

    private Task ShowImportErrorAsync(string reason) => _messageBox.ShowErrorAsync(
        LocalizationService.GetText("CustomizationPage.Profiles.Import.Error.Title"),
        LocalizationService.GetText($"CustomizationPage.Profiles.Import.Error.{reason}"));

    /// <summary>
    /// Asks before adding the file's programs as rules that only switch to the profile. A program
    /// that already has a rule is skipped: the first match wins, so a second one would never fire.
    /// </summary>
    private async Task LinkAsync(string profileName, IReadOnlyList<AutoProfileRule> rules)
    {
        if (rules.Count == 0)
        {
            return;
        }

        string programs = string.Join("\n", rules.Select(r => r.ExePattern.Length > 0 ? r.ExePattern : r.WindowTitle).Distinct());
        bool link = await _messageBox.ShowConfirmationAsync(
            LocalizationService.GetText("CustomizationPage.Profiles.Import.Link.Title"),
            LocalizationService.GetText("CustomizationPage.Profiles.Import.Link.Message")
                .Replace("{name}", profileName)
                .Replace("{programs}", programs));
        if (!link)
        {
            return;
        }

        int added = 0;
        int skipped = 0;
        foreach (AutoProfileRule rule in rules)
        {
            if (_rules.GetSnapshot().Any(existing => string.Equals(existing.ExePattern, rule.ExePattern, StringComparison.OrdinalIgnoreCase)
                                                     && string.Equals(existing.WindowTitle, rule.WindowTitle, StringComparison.OrdinalIgnoreCase)))
            {
                skipped++;
                continue;
            }

            _rules.AddRule(new AutoProfileRule
            {
                Name = rule.Name,
                ExePattern = rule.ExePattern,
                WindowTitle = rule.WindowTitle,
                ProfileName = profileName
            });
            added++;
        }

        string message = LocalizationService.GetText("CustomizationPage.Profiles.Import.Success.Added").Replace("{count}", added.ToString());
        if (skipped > 0)
        {
            message += "\n" + LocalizationService.GetText("CustomizationPage.Profiles.Import.Success.Skipped")
                .Replace("{count}", skipped.ToString());
        }

        await _messageBox.ShowInfoAsync(LocalizationService.GetText("CustomizationPage.Profiles.Import.Success.Title"), message);
    }
}