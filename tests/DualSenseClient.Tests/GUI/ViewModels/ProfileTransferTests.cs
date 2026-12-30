using DualSenseClient.Core.Utilities;
using DualSenseClient.GUI.Services;
using DualSenseClient.GUI.ViewModels;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;
using FluentAvalonia.UI.Controls;

namespace DualSenseClient.Tests.GUI.ViewModels;

[TestFixture]
public sealed class ProfileTransferTests
{
    private string _tempDir = null!;
    private string _file = null!;
    private ProfileService _profiles = null!;
    private AutoProfileService _rules = null!;
    private FakeMessageBox _messageBox = null!;
    private ProfileTransfer _transfer = null!;
    private List<Profile> _imported = null!;

    [SetUp]
    public async Task Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ProfileTransferTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _file = Path.Combine(_tempDir, "shared.json");
        _profiles = new ProfileService(profilesPath: Path.Combine(_tempDir, "profiles.json"));
        _rules = new AutoProfileService(autoProfilesPath: Path.Combine(_tempDir, "auto_profiles.json"));
        _messageBox = new FakeMessageBox();
        _transfer = new ProfileTransfer(_profiles, _rules, _messageBox);
        _imported = [];

        Profile source = _profiles.CreateProfile("For Honor");
        AutoProfileRule rule = _rules.AddRule(new AutoProfileRule
        {
            Name = "Game",
            ExePattern = "forhonor.exe",
            ProfileName = "For Honor",
            EmulationMode = EmulationMode.Xbox360,
            HideController = true
        });
        await _transfer.ExportAsync(source, _file);
        _rules.RemoveRule(rule);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            Directory.Delete(_tempDir, true);
        }
        catch
        {
            // best-effort cleanup
        }
    }

    [Test]
    public async Task Import_Confirmed_AddsTheProfileAndARuleThatOnlySwitchesProfile()
    {
        _messageBox.Answer = true;

        await _transfer.ImportAsync(_file, _imported.Add);

        Assert.That(_imported.Single().Name, Is.EqualTo("For Honor 2"));
        Assert.That(_profiles.GetProfile("For Honor 2"), Is.SameAs(_imported.Single()));
        Assert.That(_messageBox.Errors, Is.Zero);
        AutoProfileRule rule = _rules.GetSnapshot().Single();
        Assert.Multiple(() =>
        {
            Assert.That(rule.Name, Is.EqualTo("Game"));
            Assert.That(rule.ExePattern, Is.EqualTo("forhonor.exe"));
            Assert.That(rule.ProfileName, Is.EqualTo("For Honor 2"));
            Assert.That(rule.EmulationMode, Is.Null);
            Assert.That(rule.HideController, Is.Null);
            Assert.That(rule.AudioSource, Is.Null);
            Assert.That(rule.LeftTrigger, Is.Null);
            Assert.That(_rules.Settings.Enabled, Is.EqualTo(new AutoProfileSettings().Enabled));
        });
    }

    [Test]
    public async Task Import_Declined_AddsNoRule()
    {
        _messageBox.Answer = false;

        await _transfer.ImportAsync(_file, _imported.Add);

        Assert.That(_imported, Has.Count.EqualTo(1));
        Assert.That(_messageBox.Questions, Is.EqualTo(1));
        Assert.That(_rules.GetSnapshot(), Is.Empty);
    }

    [Test]
    public async Task Import_ProgramThatAlreadyHasARule_IsSkipped()
    {
        _rules.AddRule(new AutoProfileRule
        {
            ExePattern = "FORHONOR.exe",
            ProfileName = "For Honor"
        });
        _messageBox.Answer = true;

        await _transfer.ImportAsync(_file, _imported.Add);

        Assert.That(_rules.GetSnapshot().Single().ProfileName, Is.EqualTo("For Honor"));
        Assert.That(_messageBox.Infos, Is.EqualTo(1));
    }

    [Test]
    public async Task Import_BadFile_ShowsAnErrorAndChangesNothing()
    {
        File.WriteAllText(_file, "nope");
        int count = _profiles.Settings.Profiles.Count;

        await _transfer.ImportAsync(_file, _imported.Add);

        Assert.That(_messageBox.Errors, Is.EqualTo(1));
        Assert.That(_imported, Is.Empty);
        Assert.That(_profiles.Settings.Profiles, Has.Count.EqualTo(count));
    }

    private sealed class FakeMessageBox : IMessageBoxService
    {
        public bool Answer { get; set; }

        public int Questions { get; private set; }

        public int Errors { get; private set; }

        public int Infos { get; private set; }

        public Task ShowInfoAsync(string title, string message, MessageBoxDialogType dialogType = MessageBoxDialogType.ContentDialog)
        {
            Infos++;
            return Task.CompletedTask;
        }

        public Task ShowWarningAsync(string title, string message, MessageBoxDialogType dialogType = MessageBoxDialogType.ContentDialog) =>
            Task.CompletedTask;

        public Task ShowErrorAsync(string title, string message, MessageBoxDialogType dialogType = MessageBoxDialogType.ContentDialog)
        {
            Errors++;
            return Task.CompletedTask;
        }

        public Task<bool> ShowConfirmationAsync(string title, string message, MessageBoxDialogType dialogType = MessageBoxDialogType.ContentDialog)
        {
            Questions++;
            return Task.FromResult(Answer);
        }

        public Task<FAContentDialogResult> ShowCustomDialogAsync(string title, string message, string primaryButtonText,
            string? secondaryButtonText = null, string? closeButtonText = null,
            MessageBoxDialogType dialogType = MessageBoxDialogType.ContentDialog) => Task.FromResult(FAContentDialogResult.None);

        public Task ShowChangelogAsync(string title, IReadOnlyList<Changelog.Entry> releases,
            MessageBoxDialogType dialogType = MessageBoxDialogType.ContentDialog) => Task.CompletedTask;
    }
}