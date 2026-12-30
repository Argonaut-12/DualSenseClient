using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.Settings;

[TestFixture]
public sealed class ProfileFileTests
{
    private const string Exe = @"C:\Users\bob\Games\For Honor\forhonor.exe";

    private string _tempDir = null!;
    private string _file = null!;
    private string _profilesPath = null!;
    private ProfileService _profiles = null!;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ProfileFileTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _file = Path.Combine(_tempDir, "shared.json");
        _profilesPath = Path.Combine(_tempDir, "profiles.json");
        _profiles = new ProfileService(profilesPath: _profilesPath);
        _profiles.Load();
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
    public void ExportThenImport_KeepsEveryField()
    {
        Profile source = FullProfile();
        ProfileFile.Export(_file, source, []);

        ProfileFileResult result = ProfileFile.Read(_file);

        Assert.That(result.Error, Is.EqualTo(ProfileFileError.None));
        Assert.That(Json(result.Profile!), Is.EqualTo(Json(source)));
        Assert.That(result.Rules, Is.Empty);
    }

    [Test]
    public void ImportProfile_TakenName_GetsASuffixAndOverwritesNothing()
    {
        _profiles.CreateProfile("For Honor");
        _profiles.Settings.Profiles.Single(p => p.Name == "For Honor").Lightbar.Red = 7;
        ProfileFile.Export(_file, FullProfile(), []);

        Profile imported = ProfileFile.Read(_file).Profile!;
        _profiles.ImportProfile(imported);

        Assert.That(imported.Name, Is.EqualTo("For Honor 2"));
        ProfileService reloaded = new ProfileService(profilesPath: _profilesPath);
        Assert.That(reloaded.GetProfile("For Honor")!.Lightbar.Red, Is.EqualTo(7));
        Assert.That(reloaded.GetProfile("For Honor 2")!.Lightbar.Red, Is.EqualTo(11));
    }

    [TestCase("not json {", ProfileFileError.Invalid)]
    [TestCase("[1,2]", ProfileFileError.Invalid)]
    [TestCase("""{"version":1,"profile":{}}""", ProfileFileError.Invalid)]
    [TestCase("""{"format":"other","version":1,"profile":{}}""", ProfileFileError.Invalid)]
    [TestCase("""{"format":"dualsense-profile","profile":{}}""", ProfileFileError.Invalid)]
    [TestCase("""{"format":"dualsense-profile","version":2,"profile":{}}""", ProfileFileError.NewerVersion)]
    [TestCase("""{"format":"dualsense-profile","version":1}""", ProfileFileError.Invalid)]
    [TestCase("""{"format":"dualsense-profile","version":1,"profile":"x"}""", ProfileFileError.Invalid)]
    [TestCase("""{"format":"dualsense-profile","version":1,"profile":{"name":"a","name":"b"}}""", ProfileFileError.Invalid)]
    public void Read_UnusableFile_IsRefused(string content, ProfileFileError expected)
    {
        File.WriteAllText(_file, content);
        byte[] before = File.ReadAllBytes(_profilesPath);

        ProfileFileResult result = ProfileFile.Read(_file);

        Assert.That(result.Error, Is.EqualTo(expected));
        Assert.That(result.Profile, Is.Null);
        Assert.That(File.ReadAllBytes(_profilesPath), Is.EqualTo(before));
    }

    [Test]
    public void Read_OverOneMegabyteOrMissing_IsRefused()
    {
        File.WriteAllText(_file, """{"format":"dualsense-profile","version":1,"profile":{}}""" + new string(' ', ProfileFile.MaxBytes));

        Assert.That(ProfileFile.Read(_file).Error, Is.EqualTo(ProfileFileError.TooLarge));
        Assert.That(ProfileFile.Read(Path.Combine(_tempDir, "none.json")).Error, Is.EqualTo(ProfileFileError.Invalid));
    }

    [Test]
    public void Read_OneBadField_FallsBackAloneToItsDefault()
    {
        Write("""
              {"name":"P","lightbar":{"red":"plenty","green":9},
               "triggers":{"left":{"mode":"Feedback","start":"x","force":3}},
               "sticks":{"left":{"deadzone":"x","sensitivity":20}}}
              """);

        Profile profile = ProfileFile.Read(_file).Profile!;

        Assert.Multiple(() =>
        {
            Assert.That(profile.Lightbar.Red, Is.Zero);
            Assert.That(profile.Lightbar.Green, Is.EqualTo(9));
            Assert.That(profile.Triggers.Left!.Mode, Is.EqualTo(AutoProfileTriggerMode.Feedback));
            Assert.That(profile.Triggers.Left.Force, Is.EqualTo(3));
            Assert.That(profile.Sticks.Left.Sensitivity, Is.EqualTo(20));
        });
    }

    [Test]
    public void Read_OutOfRangeValues_AreClamped()
    {
        Write("""
              {"name":"  A\u0007B  ","lightbar":{"mode":99,"brightness":500,"speed":-5,"breath_min":-1,"breath_max":900,
               "audio_sensitivity":101,"battery_player_led_speed":-100},
               "mic_led":{"mode":200},"player_leds":{"mask":255},
               "triggers":{"left":{"mode":99,"start":40,"end":-3,"force":99,"frequency":999,"firstFoot":50,"secondFoot":50}},
               "sticks":{"left":{"deadzone":999,"sensitivity":-999}}}
              """);

        Profile profile = ProfileFile.Read(_file).Profile!;

        Assert.Multiple(() =>
        {
            Assert.That(profile.Name, Is.EqualTo("AB"));
            Assert.That(profile.Lightbar.Mode, Is.EqualTo(LightbarMode.SingleColor));
            Assert.That(profile.Lightbar.Brightness, Is.EqualTo(100));
            Assert.That(profile.Lightbar.Speed, Is.Zero);
            Assert.That(profile.Lightbar.BreathMax, Is.EqualTo(100));
            Assert.That(profile.Lightbar.AudioSensitivity, Is.EqualTo(100));
            Assert.That(profile.MicLed.Mode, Is.EqualTo(2));
            Assert.That(profile.PlayerLeds.Mask, Is.EqualTo(0x1F));
            Assert.That(profile.Triggers.Left!.Mode, Is.EqualTo(AutoProfileTriggerMode.Off));
            Assert.That(profile.Triggers.Left.Start, Is.EqualTo(9));
            Assert.That(profile.Triggers.Left.End, Is.Zero);
            Assert.That(profile.Triggers.Left.Force, Is.EqualTo(8));
            Assert.That(profile.Triggers.Left.Frequency, Is.EqualTo(255));
            Assert.That(profile.Triggers.Left.SecondFoot, Is.EqualTo(7));
            Assert.That(profile.Sticks.Left.Deadzone, Is.EqualTo(StickSettings.MaxDeadzone));
            Assert.That(profile.Sticks.Left.Sensitivity, Is.EqualTo(-StickSettings.MaxSensitivity));
        });
    }

    [Test]
    public void Read_NullSubObjectsAndNames_UseDefaults()
    {
        Write("""
              {"name":null,"lightbar":null,"mic_led":null,"player_leds":null,"triggers":null,"sticks":null}
              """);

        Profile profile = ProfileFile.Read(_file).Profile!;

        Assert.That(Json(profile), Is.EqualTo(Json(new Profile())));
    }

    [Test]
    public void Read_LongName_IsCut()
    {
        Write($$"""{"name":"{{new string('n', 200)}}"}""");

        Assert.That(ProfileFile.Read(_file).Profile!.Name, Has.Length.EqualTo(64));
    }

    [Test]
    public void Export_RulesCarryOnlyNameExeAndTitle()
    {
        AutoProfileRule rule = new AutoProfileRule
        {
            Name = "For Honor",
            ExePattern = Exe,
            WindowTitle = "FOR HONOR",
            ProfileName = "for honor",
            ControllerMac = "AA:BB:CC:DD:EE:FF",
            ControllerPath = @"\\?\hid#vid_054c",
            EmulationMode = EmulationMode.Xbox360,
            HideController = true,
            AudioSource = EmulationAudioSource.Application,
            AudioApp = Exe,
            LeftTrigger = new TriggerEffectSettings()
        };
        AutoProfileRule other = new AutoProfileRule
        {
            ExePattern = "other.exe",
            ProfileName = "Other"
        };

        ProfileFile.Export(_file, FullProfile(), [rule, other]);

        string text = File.ReadAllText(_file);
        foreach (string secret in new[]
                 {
                     "AA:BB", "hid#", "bob", "Users", "emulation", "hide", "audio_source", "audio_app", "mac_address", "other.exe"
                 })
        {
            Assert.That(text, Does.Not.Contain(secret), secret);
        }

        AutoProfileRule read = ProfileFile.Read(_file).Rules.Single();
        Assert.That(read.Name, Is.EqualTo("For Honor"));
        Assert.That(read.ExePattern, Is.EqualTo("forhonor.exe"));
        Assert.That(read.WindowTitle, Is.EqualTo("FOR HONOR"));
    }

    [TestCase(Exe, "forhonor.exe")]
    [TestCase(@"C:\Program Files (x86)\Game\game (dx11).exe", null)]
    [TestCase("C:/Users/bob/Games/forhonor.exe", "forhonor.exe")]
    [TestCase(@"forhonor\.exe$", @"forhonor\.exe$")]
    [TestCase("forhonor.exe", "forhonor.exe")]
    public void Export_ExecutablePattern_LosesFoldersAndStillMatches(string pattern, string? expected)
    {
        AutoProfileRule rule = Rule(pattern);
        ProfileFile.Export(_file, FullProfile(), [rule]);

        string exe = ProfileFile.Read(_file).Rules.Single().ExePattern;

        Assert.That(exe, Is.EqualTo(expected ?? Regex.Escape("game (dx11).exe")));
        string path = pattern == Exe || pattern.StartsWith('C') ? pattern : Exe;
        Assert.That(Rule(exe).IsMatch(path, null), Is.True);
    }

    [Test]
    public void Export_EscapedFullPath_LosesFoldersAndStillMatches()
    {
        ProfileFile.Export(_file, FullProfile(), [Rule(Regex.Escape(Exe))]);

        string exe = ProfileFile.Read(_file).Rules.Single().ExePattern;

        Assert.That(exe, Is.EqualTo(@"forhonor\.exe"));
        Assert.That(Rule(exe).IsMatch(Exe, null), Is.True);
    }

    [TestCase(@"C:\Users\bob")]
    [TestCase(@"C:\Users\bob\")]
    [TestCase(@"Users\bob\games")]
    [TestCase(@"C:\\Users\\bob\\(a|b)\.exe")]
    [TestCase(@"C:\\Games\\Users\bob\game\.exe")]
    [TestCase(@"C:\\Games\\a\sbob.exe")]
    public void Export_PatternThatCannotBeReducedSafely_LeavesTheRuleOut(string pattern)
    {
        ProfileFile.Export(_file, FullProfile(), [Rule(pattern)]);

        Assert.That(File.ReadAllText(_file), Does.Not.Contain("bob"));
        Assert.That(ProfileFile.Read(_file).Rules, Is.Empty);
    }

    [Test]
    public void Read_HostileRules_OnlyNameExeTitleAreTaken()
    {
        string many = string.Join(",", Enumerable.Range(0, 30).Select(i => $$"""{"exe":"g{{i}}.exe"}"""));
        File.WriteAllText(_file, $$"""
                                   {"format":"dualsense-profile","version":1,"profile":{},"rules":[
                                     {"exe":"a.exe","emulation_mode":"Xbox360","hide_controller":true,"audio_source":"SystemOutput",
                                      "profile_name":"Default","mac_address":"AA"},
                                     {"exe":"","title":""}, {"exe":"{{new string('x', 261)}}"}, 5, {{many}}]}
                                   """);

        IReadOnlyList<AutoProfileRule> rules = ProfileFile.Read(_file).Rules;

        Assert.That(rules, Has.Count.EqualTo(17), "20 entries are read, three of them unusable");
        Assert.Multiple(() =>
        {
            Assert.That(rules[0].ExePattern, Is.EqualTo("a.exe"));
            Assert.That(rules[0].EmulationMode, Is.Null);
            Assert.That(rules[0].HideController, Is.Null);
            Assert.That(rules[0].AudioSource, Is.Null);
            Assert.That(rules[0].ProfileName, Is.Empty);
            Assert.That(rules[0].ControllerMac, Is.Empty);
        });
    }

    private static AutoProfileRule Rule(string exe) => new AutoProfileRule
    {
        ExePattern = exe,
        ProfileName = "For Honor"
    };

    private void Write(string profile) =>
        File.WriteAllText(_file, $$"""{"format":"dualsense-profile","version":1,"profile":{{profile}}}""");

    private static string Json(Profile profile) => JsonSerializer.Serialize(profile, new JsonSerializerOptions
    {
        Converters =
        {
            new JsonStringEnumConverter()
        }
    });

    private static Profile FullProfile()
    {
        TriggerEffectSettings effect = new TriggerEffectSettings
        {
            Mode = AutoProfileTriggerMode.Machine,
            Start = 2,
            End = 7,
            Force = 5,
            Frequency = 40,
            SnapForce = 4,
            FirstFoot = 2,
            SecondFoot = 5,
            AmplitudeB = 3,
            Period = 9,
            EndStrength = 6
        };
        LightbarColorSetting color = new LightbarColorSetting
        {
            Red = 1,
            Green = 2,
            Blue = 3
        };
        return new Profile
        {
            Name = "For Honor",
            OverrideVirtualLights = true,
            Lightbar = new LightbarSettings
            {
                Red = 11,
                Green = 12,
                Blue = 13,
                Mode = LightbarMode.Breathing,
                Brightness = 60,
                Speed = 70,
                RandomColor = true,
                Colors = [color.Clone()],
                BreathMin = 10,
                BreathMax = 90,
                AudioLowColor = color.Clone(),
                AudioMidColor = color.Clone(),
                AudioHighColor = color.Clone(),
                AudioSensitivity = 33,
                AudioPlayerLeds = true,
                BatteryChargingAnimation = false,
                BatteryPlayerLeds = true,
                BatteryPlayerLedSpeed = 44,
                BatteryLevelPlayerLeds = true
            },
            MicLed =
            {
                Mode = 2
            },
            PlayerLeds =
            {
                Mask = 0x15
            },
            Triggers = new ProfileTriggerSettings
            {
                OverrideGame = true,
                Left = effect,
                Right = effect.Clone()
            },
            Sticks = new ProfileStickSettings
            {
                Left = new StickSettings
                {
                    Deadzone = 8,
                    Sensitivity = -20
                },
                Right = new StickSettings
                {
                    Deadzone = 12,
                    Sensitivity = 30
                }
            }
        };
    }
}