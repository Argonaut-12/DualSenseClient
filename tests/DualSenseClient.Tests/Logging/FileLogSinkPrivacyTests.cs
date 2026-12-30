using DualSenseClient.Logging;

namespace DualSenseClient.Tests.Logging;

[TestFixture]
public sealed class FileLogSinkPrivacyTests
{
    private string _tempDir = null!;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"FileLogSinkPrivacyTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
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
            // cleanup best-effort
        }
    }

    [Test]
    public void Opening_DeletesOnlyOwnDatedFilesOlderThanFourteenDays()
    {
        string[] deleted = ["app-2026-05-31.log", "app-2025-01-01.log"];
        string[] kept =
        [
            "app-2026-06-01.log", "app-2026-06-14.log", "app.log", "app-2026-01-01.txt", "app-2026-01-01.log.bak",
            "app-2026-01-01.logx", "app-backup-2026-01-01.log", "app-2026-1-1.log", "other-2025-01-01.log"
        ];
        foreach (string name in deleted.Concat(kept))
        {
            File.WriteAllText(Path.Combine(_tempDir, name), "x");
        }

        using FileLogSink sink = new FileLogSink(Path.Combine(_tempDir, "app.log"), timeProvider: new FixedTime());

        Assert.That(Directory.GetFiles(_tempDir).Select(Path.GetFileName),
            Is.EquivalentTo(kept.Append("app-2026-06-15.log")));
    }

    [Test]
    public void Opening_LockedOldFile_IsSkipped()
    {
        string locked = Path.Combine(_tempDir, "app-2025-01-01.log");
        string other = Path.Combine(_tempDir, "app-2025-01-02.log");
        File.WriteAllText(locked, "x");
        File.WriteAllText(other, "x");
        File.SetAttributes(locked, FileAttributes.ReadOnly);
        try
        {
            using FileStream hold = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);
            using FileLogSink sink = new FileLogSink(Path.Combine(_tempDir, "app.log"), timeProvider: new FixedTime());

            Assert.Multiple(() =>
            {
                Assert.That(sink.CurrentFilePath, Is.Not.Null);
                Assert.That(File.Exists(other), Is.False);
            });
        }
        finally
        {
            File.SetAttributes(locked, FileAttributes.Normal);
        }
    }

    [TestCase("MAC=AA:BB:CC:DD:EE:FF.", "MAC=**:**:**:**:EE:FF.")]
    [TestCase("client a0-b1-c2-d3-e4-f5, host A0:B1:C2:D3:E4:F5", "client **-**-**-**-e4-f5, host **:**:**:**:E4:F5")]
    [TestCase("MAC:AA:BB:CC:DD:EE:FF: gone", "MAC:**:**:**:**:EE:FF: gone")]
    [TestCase("/org/bluez/hci0/dev_AA_BB_CC_DD_EE_FF/fd0", "/org/bluez/hci0/dev_**_**_**_**_EE_FF/fd0")]
    [TestCase("Disconnected Bluetooth device 0xAABBCCDDEEFF", "Disconnected Bluetooth device 0x********EEFF")]
    [TestCase(@"BTHENUM\DEV\7&1&0&AABBCCDDEEFF_C00000000", @"BTHENUM\DEV\7&1&0&********EEFF_C00000000")]
    [TestCase("report 31-00-AA-BB-CC-DD-EE-FF-10", "report 31-00-AA-BB-CC-DD-EE-FF-10")]
    [TestCase("AA-BB-CC-DD-EE-FF-10", "AA-BB-CC-DD-EE-FF-10")]
    [TestCase("{00001124-0000-1000-8000-00805f9b34fb}", "{00001124-0000-1000-8000-00805f9b34fb}")]
    [TestCase("12:34:56 took 0x0CE6 and AA:BB:CC", "12:34:56 took 0x0CE6 and AA:BB:CC")]
    [TestCase("AA:BB-CC:DD:EE:FF", "AA:BB-CC:DD:EE:FF")]
    public void Write_MasksAddresses(string message, string expected)
    {
        string text = WriteAndRead(message, null);

        Assert.That(text, Does.Contain(" " + expected + Environment.NewLine));
    }

    [Test]
    public void Write_MasksAddressesInExceptionText()
    {
        string text = WriteAndRead("failed", new InvalidOperationException("device AA:BB:CC:DD:EE:FF is gone"));

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("**:**:**:**:EE:FF is gone"));
            Assert.That(text, Does.Not.Contain("AA:BB"));
        });
    }

    private string WriteAndRead(string message, Exception? exception)
    {
        string path = Path.Combine(_tempDir, "mask.log");
        using (FileLogSink sink = new FileLogSink(path, rotateDaily: false, includeTimestamp: false))
        {
            LogEntry entry = new LogEntry(DateTimeOffset.UtcNow, LogLevel.Info, "Cat", message, "f.cs", 1, "M", exception);
            sink.Write(in entry);
        }

        return File.ReadAllText(path);
    }

    private sealed class FixedTime : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone
        {
            get
            {
                return TimeZoneInfo.Utc;
            }
        }

        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
    }
}