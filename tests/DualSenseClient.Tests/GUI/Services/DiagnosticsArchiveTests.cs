using System.IO.Compression;
using System.Text;
using DualSenseClient.Controllers;
using DualSenseClient.GUI.Services;
using DualSenseClient.Logging;

namespace DualSenseClient.Tests.GUI.Services;

/// <summary>
/// The diagnostics ZIP and its report.
/// </summary>
[TestFixture]
public sealed class DiagnosticsArchiveTests
{
    private static readonly DiagnosticsScrubber Scrubber = new DiagnosticsScrubber("Sam", @"C:\Users\Sam", "SAM-DESKTOP");

    private string _tempDir = null!;

    private string _logs = null!;

    private string _zip = null!;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"Diagnostics_{Guid.NewGuid():N}");
        _logs = Path.Combine(_tempDir, "Logs");
        _zip = Path.Combine(_tempDir, "out.zip");
        Directory.CreateDirectory(_logs);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            Directory.Delete(_tempDir, true);
        }
        catch (IOException)
        {
            // cleanup best-effort
        }
    }

    private void Log(int day, string content)
    {
        string path = Path.Combine(_logs, $"DualSenseClient-2026-01-0{day}.log");
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, day, 0, 0, 0, DateTimeKind.Utc));
    }

    private Dictionary<string, string> Entries()
    {
        using ZipArchive archive = ZipFile.OpenRead(_zip);
        return archive.Entries.ToDictionary(e => e.FullName, e =>
        {
            using StreamReader reader = new StreamReader(e.Open(), Encoding.UTF8);
            return reader.ReadToEnd();
        });
    }

    [Test]
    public void Write_ContainsTheScrubbedReportAndTheThreeNewestLogs()
    {
        for (int day = 1; day <= 4; day++)
        {
            Log(day, $"day {day} user Sam\n");
        }

        File.WriteAllText(Path.Combine(_logs, "settings.json"), "{}");

        DiagnosticsArchive.Write(_zip, "report by Sam", _logs, Scrubber);

        Dictionary<string, string> entries = Entries();
        Assert.That(entries.Keys, Is.EquivalentTo(new[]
        {
            "report.txt", "logs/DualSenseClient-2026-01-04.log", "logs/DualSenseClient-2026-01-03.log", "logs/DualSenseClient-2026-01-02.log"
        }));
        Assert.That(entries["report.txt"], Is.EqualTo("report by <user>"));
        Assert.That(entries["logs/DualSenseClient-2026-01-04.log"], Is.EqualTo("day 4 user <user>\n"));
    }

    [Test]
    public void Write_KeepsTheEndOfTooLargeLogsWithinFiveMegabytes()
    {
        string line = new string('x', 99) + "\n";
        Log(1, "old\n");
        Log(2, "start\n" + string.Concat(Enumerable.Repeat(line, 60_000)) + "the end\n");

        DiagnosticsArchive.Write(_zip, "report", _logs, Scrubber);

        Dictionary<string, string> entries = Entries();
        string log = entries["logs/DualSenseClient-2026-01-02.log"];
        Assert.That(log, Does.EndWith("the end\n"));
        Assert.That(log, Does.StartWith("xxx").And.Not.Contain("start"));
        Assert.That(entries.Where(e => e.Key.StartsWith("logs/")).Sum(e => e.Value.Length), Is.LessThanOrEqualTo(5 * 1024 * 1024));
    }

    [Test]
    public void Write_ReadsALogThatIsStillOpenForWriting()
    {
        using FileStream writer = new FileStream(Path.Combine(_logs, "DualSenseClient-2026-01-01.log"), FileMode.Create,
            FileAccess.Write, FileShare.Read);
        writer.Write("still writing"u8);
        writer.Flush();

        DiagnosticsArchive.Write(_zip, "report", _logs, Scrubber);

        Assert.That(Entries()["logs/DualSenseClient-2026-01-01.log"], Is.EqualTo("still writing"));
    }

    [Test]
    public void Write_Failure_LeavesNoFile()
    {
        using FileStream locked = new FileStream(Path.Combine(_logs, "DualSenseClient-2026-01-01.log"), FileMode.Create,
            FileAccess.Write, FileShare.None);

        Assert.That(() => DiagnosticsArchive.Write(_zip, "report", _logs, Scrubber), Throws.InstanceOf<IOException>());
        Assert.That(Directory.GetFiles(_tempDir), Is.Empty);
    }

    [Test]
    public void Report_NamesTheValues()
    {
        string report = DiagnosticsReport.Build(new DiagnosticsSnapshot(DateTimeOffset.UnixEpoch, "1.2.3", "Windows", ".NET",
            [new ControllerDiagnostics("Usb", "0x0458", 250, 80, new ConnectionQuality(9, 2))], true, false,
            [new LogProblem(DateTimeOffset.UnixEpoch, LogLevel.Error, "Hid", "broke")]));

        Assert.That(report, Does.Contain("Application: 1.2.3")
            .And.Contain("HidHide available: yes")
            .And.Contain("USB/IP driver present: no")
            .And.Contain("- Usb; firmware 0x0458; 250 Hz; battery 80%; longest gap 9 ms; lost reports 2")
            .And.Contain("Error Hid: broke"));
    }
}