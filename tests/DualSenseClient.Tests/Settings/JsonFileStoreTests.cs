using System.Text.Json;
using System.Text.Json.Serialization;
using DualSenseClient.Logging;
using DualSenseClient.Settings;
using SettingsModel = DualSenseClient.Settings.Settings;

namespace DualSenseClient.Tests.Settings;

public class JsonFileStoreTests
{
    private string _tempDir = null!;

    private readonly JsonSerializerOptions _options = new JsonSerializerOptions
    {
        WriteIndented = true,
        Converters =
        {
            new JsonStringEnumConverter()
        }
    };

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"JsonFileStoreTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }
        catch
        {
        }
    }

    [Test]
    public void FilePath_ReturnsConstructorPath()
    {
        string path = Path.Combine(_tempDir, "data.json");
        JsonFileStore<SettingsModel> store = new JsonFileStore<SettingsModel>(path);
        Assert.That(store.FilePath, Is.EqualTo(path));
    }

    [Test]
    public void Item_DefaultsToNewInstance()
    {
        string path = Path.Combine(_tempDir, "data.json");
        JsonFileStore<SettingsModel> store = new JsonFileStore<SettingsModel>(path);
        Assert.That(store.Item, Is.Not.Null);
        Assert.That(store.Item.Ui.Language, Is.EqualTo("en"));
    }

    [Test]
    public void Save_WritesJsonToDisk()
    {
        string path = Path.Combine(_tempDir, "data.json");
        JsonFileStore<SettingsModel> store = new JsonFileStore<SettingsModel>(path);
        store.Item.Ui.Language = "fr";
        store.Save();

        string json = File.ReadAllText(path);
        Assert.That(json, Does.Contain("fr"));
    }

    [Test]
    public void Load_ReadsFromDisk()
    {
        string path = Path.Combine(_tempDir, "data.json");
        SettingsModel saved = new SettingsModel();
        saved.Ui.Language = "ja";
        saved.Debug.LogLevel = LogLevel.Critical;
        string json = JsonSerializer.Serialize(saved, _options);
        File.WriteAllText(path, json);

        JsonFileStore<SettingsModel> store = new JsonFileStore<SettingsModel>(path);
        store.Load();

        Assert.That(store.Item.Ui.Language, Is.EqualTo("ja"));
        Assert.That(store.Item.Debug.LogLevel, Is.EqualTo(LogLevel.Critical));
    }

    [Test]
    public void Load_NoFile_ResetsToDefaults()
    {
        string path = Path.Combine(_tempDir, "data.json");
        JsonFileStore<SettingsModel> store = new JsonFileStore<SettingsModel>(path);
        store.Item.Ui.Language = "de";
        store.Load();

        Assert.That(store.Item.Ui.Language, Is.EqualTo("en"));
    }

    [Test]
    public void Load_CorruptFile_ResetsToDefaults()
    {
        string path = Path.Combine(_tempDir, "data.json");
        File.WriteAllText(path, "not valid json {{{");

        JsonFileStore<SettingsModel> store = new JsonFileStore<SettingsModel>(path);
        store.Load();

        Assert.That(store.Item, Is.Not.Null);
        Assert.That(store.Item.Ui.Language, Is.EqualTo("en"));
    }

    [Test]
    public void Save_ThenLoad_RoundTrips()
    {
        string path = Path.Combine(_tempDir, "data.json");
        JsonFileStore<SettingsModel> store = new JsonFileStore<SettingsModel>(path);
        store.Item.Ui.Language = "es";
        store.Item.Debug.LogLevel = LogLevel.Warning;
        store.Save();

        JsonFileStore<SettingsModel> store2 = new JsonFileStore<SettingsModel>(path);
        store2.Load();

        Assert.That(store2.Item.Ui.Language, Is.EqualTo("es"));
        Assert.That(store2.Item.Debug.LogLevel, Is.EqualTo(LogLevel.Warning));
    }

    [Test]
    public void Constructor_CreatesDirectory()
    {
        string path = Path.Combine(_tempDir, "subdir", "data.json");
        new JsonFileStore<SettingsModel>(path);
        Assert.That(Directory.Exists(Path.GetDirectoryName(path)), Is.True);
    }

    [Test]
    public async Task SaveAsync_WritesToDisk()
    {
        string path = Path.Combine(_tempDir, "data.json");
        JsonFileStore<SettingsModel> store = new JsonFileStore<SettingsModel>(path);
        store.Item.Ui.Language = "pt";

        await store.SaveAsync();

        string json = File.ReadAllText(path);
        Assert.That(json, Does.Contain("pt"));
    }

    [Test]
    public async Task LoadAsync_ReadsFromDisk()
    {
        string path = Path.Combine(_tempDir, "data.json");
        SettingsModel saved = new SettingsModel();
        saved.Ui.Language = "ko";
        File.WriteAllText(path, JsonSerializer.Serialize(saved, _options));

        JsonFileStore<SettingsModel> store = new JsonFileStore<SettingsModel>(path);
        await store.LoadAsync();

        Assert.That(store.Item.Ui.Language, Is.EqualTo("ko"));
    }

    [Test]
    public void CanStoreCustomType()
    {
        string path = Path.Combine(_tempDir, "custom.json");
        JsonFileStore<TestModel> store = new JsonFileStore<TestModel>(path);
        store.Item.Name = "test";
        store.Item.Value = 42;
        store.Save();

        JsonFileStore<TestModel> store2 = new JsonFileStore<TestModel>(path);
        store2.Load();

        Assert.That(store2.Item.Name, Is.EqualTo("test"));
        Assert.That(store2.Item.Value, Is.EqualTo(42));
    }

    private const string Truncated = """{"ui":{"language":"ja""";

    private string DataPath
    {
        get
        {
            return Path.Combine(_tempDir, "data.json");
        }
    }

    private static string LanguageJson(string language) => "{\"ui\":{\"language\":\"" + language + "\"}}";

    private static JsonFileStore<SettingsModel> LoadStore(string path)
    {
        JsonFileStore<SettingsModel> store = new JsonFileStore<SettingsModel>(path)
        {
            BackupBeforeSave = true
        };
        store.Load();
        return store;
    }

    [TestCase(Truncated)]
    [TestCase("")]
    [TestCase("null")]
    [TestCase("[]")]
    [TestCase("""{"ui":{},"ui":{}}""")]
    public void Load_DamagedFileWithGoodBackup_RestoresHealsAndKeepsCorruptCopy(string damaged)
    {
        File.WriteAllText(DataPath, damaged);
        File.WriteAllText(DataPath + ".backup", LanguageJson("fr"));

        JsonFileStore<SettingsModel> store = LoadStore(DataPath);

        Assert.Multiple(() =>
        {
            Assert.That(store.Item.Ui.Language, Is.EqualTo("fr"));
            Assert.That(LoadStore(DataPath).Item.Ui.Language, Is.EqualTo("fr"), "main file must be healed");
            Assert.That(File.ReadAllText(DataPath + ".corrupt"), Is.EqualTo(damaged));
        });
    }

    [Test]
    public void Save_AfterRecovery_KeepsUserDataInMainAndBackup()
    {
        File.WriteAllText(DataPath, Truncated);
        File.WriteAllText(DataPath + ".backup", LanguageJson("fr"));
        JsonFileStore<SettingsModel> store = LoadStore(DataPath);

        store.Save();
        store.Save();

        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllText(DataPath), Does.Contain("\"fr\""));
            Assert.That(File.ReadAllText(DataPath + ".backup"), Does.Contain("\"fr\""));
        });
    }

    [Test]
    public void Load_MainAndBackupDamaged_UsesDefaultsAndLeavesBothFiles()
    {
        File.WriteAllText(DataPath, Truncated);
        File.WriteAllText(DataPath + ".backup", "broken backup");

        JsonFileStore<SettingsModel> store = LoadStore(DataPath);

        Assert.Multiple(() =>
        {
            Assert.That(store.Item.Ui.Language, Is.EqualTo("en"));
            Assert.That(File.ReadAllText(DataPath), Is.EqualTo(Truncated));
            Assert.That(File.ReadAllText(DataPath + ".backup"), Is.EqualTo("broken backup"));
        });

        store.Save();

        Assert.That(File.ReadAllText(DataPath + ".backup"), Is.EqualTo("broken backup"));
    }

    [Test]
    public void Load_ValidFile_IgnoresDifferingBackup()
    {
        File.WriteAllText(DataPath, LanguageJson("de"));
        File.WriteAllText(DataPath + ".backup", LanguageJson("fr"));

        Assert.That(LoadStore(DataPath).Item.Ui.Language, Is.EqualTo("de"));
    }

    [Test]
    public void Load_PartiallyValidFile_DoesNotRecover()
    {
        string json = """{"debug":{"log_level":"bogus"},"ui":{"language":"de"}}""";
        File.WriteAllText(DataPath, json);
        File.WriteAllText(DataPath + ".backup", LanguageJson("fr"));

        JsonFileStore<SettingsModel> store = LoadStore(DataPath);

        Assert.Multiple(() =>
        {
            Assert.That(store.Item.Ui.Language, Is.EqualTo("de"));
            Assert.That(File.ReadAllText(DataPath), Is.EqualTo(json));
            Assert.That(File.Exists(DataPath + ".corrupt"), Is.False);
        });
    }

    [Test]
    public void Load_MissingFileWithBackup_UsesDefaults()
    {
        File.WriteAllText(DataPath + ".backup", LanguageJson("fr"));

        Assert.That(LoadStore(DataPath).Item.Ui.Language, Is.EqualTo("en"));
    }

    [Test]
    public void Save_LeavesNoTempFileAndWritesNoBom()
    {
        JsonFileStore<SettingsModel> store = LoadStore(DataPath);
        store.Save();
        store.Save();

        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(DataPath + ".tmp"), Is.False);
            Assert.That(File.ReadAllBytes(DataPath)[0], Is.EqualTo((byte)'{'));
        });
    }

    [Test]
    [Platform("Win", Reason = "FileShare.None only blocks replacement on Windows")]
    public void Save_Failing_KeepsOldContentAndNoTempFile()
    {
        File.WriteAllText(DataPath, LanguageJson("de"));
        JsonFileStore<SettingsModel> store = new JsonFileStore<SettingsModel>(DataPath);
        store.Item.Ui.Language = "fr";

        using (new FileStream(DataPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Save();
        }

        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllText(DataPath), Is.EqualTo(LanguageJson("de")));
            Assert.That(File.Exists(DataPath + ".tmp"), Is.False);
        });
    }

    [TestCase(true, "fr")]
    [TestCase(false, "en")]
    [Platform("Win", Reason = "FileShare.None only blocks reads on Windows")]
    public void Save_AfterLoadingLockedFile_PreservesItFirst(bool hasBackup, string loaded)
    {
        File.WriteAllText(DataPath, LanguageJson("de"));
        if (hasBackup)
        {
            File.WriteAllText(DataPath + ".backup", LanguageJson("fr"));
        }

        JsonFileStore<SettingsModel> store;
        using (new FileStream(DataPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store = LoadStore(DataPath);
        }

        Assert.That(store.Item.Ui.Language, Is.EqualTo(loaded));

        store.Save();
        store.Save();

        Assert.That(File.ReadAllText(DataPath + ".corrupt"), Is.EqualTo(LanguageJson("de")));
    }

    [Test]
    [Platform("Win", Reason = "FileShare.None only blocks reads on Windows")]
    public void Save_WhileUnpreservedFileStaysLocked_DoesNotOverwriteIt()
    {
        File.WriteAllText(DataPath, LanguageJson("de"));
        JsonFileStore<SettingsModel> store;

        // Delete sharing lets a replace succeed, so only the preserve guard protects the file.
        using (new FileStream(DataPath, FileMode.Open, FileAccess.Read, FileShare.Delete))
        {
            store = LoadStore(DataPath);
            store.Save();
        }

        Assert.That(File.ReadAllText(DataPath), Is.EqualTo(LanguageJson("de")));

        store.Save();

        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllText(DataPath), Does.Contain("\"en\""));
            Assert.That(File.ReadAllText(DataPath + ".corrupt"), Is.EqualTo(LanguageJson("de")));
        });
    }

    private class TestModel
    {
        public string Name { get; set; } = "";
        public int Value { get; set; }
    }
}