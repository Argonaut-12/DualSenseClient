using System.Runtime.Versioning;
using DualSenseClient.GUI;
using DualSenseClient.GUI.Services;
using Microsoft.Win32;

namespace DualSenseClient.Tests.GUI.Services;

/// <summary>
/// Works on a throwaway key below HKEY_CURRENT_USER, never on the real Run key.
/// </summary>
[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public sealed class StartupServiceTests
{
    private const string Root = @"Software\DualSenseClientTests";

    private string _key = null!;
    private string _runKey = null!;
    private string _approvedKey = null!;
    private string _executable = null!;
    private string _tempDir = null!;

    [SetUp]
    public void Setup()
    {
        string id = Guid.NewGuid().ToString("N");
        _key = $@"{Root}\{id}";
        _runKey = _key + @"\Run";
        _approvedKey = _key + @"\Approved";
        _tempDir = Path.Combine(Path.GetTempPath(), $"Startup Service Tests {id}");
        Directory.CreateDirectory(_tempDir);
        _executable = Path.Combine(_tempDir, "Dual Sense Client.exe");
        File.WriteAllText(_executable, string.Empty);
    }

    [TearDown]
    public void TearDown()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_key, false);
        using (RegistryKey? root = Registry.CurrentUser.OpenSubKey(Root))
        {
            if (root is not null && root.SubKeyCount == 0)
            {
                Registry.CurrentUser.DeleteSubKey(Root, false);
            }
        }

        try
        {
            Directory.Delete(_tempDir, true);
        }
        catch
        {
            // best-effort cleanup
        }
    }

    private StartupService Create(string? executable = null) => new StartupService(_runKey, _approvedKey, executable ?? _executable);

    private string? RunValue
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(_runKey);
            return key?.GetValue(StartupService.ValueName) as string;
        }
    }

    private void Set(string keyPath, object value)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath);
        key.SetValue(StartupService.ValueName, value);
    }

    [Test]
    public void EnableThenDisable_WritesAQuotedCommandAndRemovesIt()
    {
        StartupService service = Create();
        Assert.That(service.IsEnabled, Is.False);

        Assert.That(service.TrySetEnabled(true), Is.True);
        Assert.That(RunValue, Is.EqualTo($"\"{_executable}\" --startup"));
        Assert.That(service.IsEnabled, Is.True);

        Assert.That(service.TrySetEnabled(false), Is.True);
        Assert.That(RunValue, Is.Null);
        Assert.That(service.IsEnabled, Is.False);
    }

    [Test]
    public void DisabledInTaskManager_IsOffUntilEnabledAgain()
    {
        StartupService service = Create();
        service.TrySetEnabled(true);
        Set(_approvedKey, new byte[]
        {
            3, 0, 0, 0
        });
        Assert.That(service.IsEnabled, Is.False);

        service.TrySetEnabled(true);

        Assert.That(service.IsEnabled, Is.True);
        using RegistryKey approved = Registry.CurrentUser.OpenSubKey(_approvedKey)!;
        Assert.That(approved.GetValue(StartupService.ValueName), Is.Null);
    }

    [Test]
    public void ApprovedByTaskManager_IsOn()
    {
        StartupService service = Create();
        service.TrySetEnabled(true);
        Set(_approvedKey, new byte[]
        {
            2, 0, 0, 0
        });

        Assert.That(service.IsEnabled, Is.True);
    }

    [Test]
    public void RefreshPath_NothingRegistered_CreatesNothing()
    {
        Create().RefreshPath();

        Assert.That(RunValue, Is.Null);
    }

    [Test]
    public void RefreshPath_AnotherCopyThatStillExists_IsLeftAlone()
    {
        string other = Path.Combine(_tempDir, "installed.exe");
        File.WriteAllText(other, string.Empty);
        Set(_runKey, $"\"{other}\" --startup");

        Create().RefreshPath();

        Assert.That(RunValue, Is.EqualTo($"\"{other}\" --startup"));
    }

    [Test]
    public void RefreshPath_DeadPath_IsRewrittenAndTaskManagerIsNotTouched()
    {
        Set(_runKey, $"\"{Path.Combine(_tempDir, "moved away", "x.exe")}\" --startup");
        Set(_approvedKey, new byte[]
        {
            3
        });

        Create().RefreshPath();

        Assert.That(RunValue, Is.EqualTo($"\"{_executable}\" --startup"));
        Assert.That(Create().IsEnabled, Is.False);
    }

    [Test]
    public void Failure_ReturnsFalseWithoutThrowing()
    {
        StartupService invalidKey = new StartupService(_key + "\\" + new string('k', 300), _approvedKey, _executable);
        StartupService noPath = new StartupService(_runKey, _approvedKey, null);

        Assert.That(invalidKey.TrySetEnabled(true), Is.False);
        Assert.That(noPath.TrySetEnabled(true), Is.False);
        Assert.That(() => invalidKey.RefreshPath(), Throws.Nothing);
        Assert.That(invalidKey.IsEnabled, Is.False);
    }

    [TestCase(new[]
    {
        "--startup"
    }, true)]
    [TestCase(new[]
    {
        "x", "--STARTUP"
    }, true)]
    [TestCase(new[]
    {
        "--startup-other"
    }, false)]
    [TestCase(new string[0], false)]
    public void IsStartupLaunch_LooksForTheArgument(string[] args, bool expected) =>
        Assert.That(Program.IsStartupLaunch(args), Is.EqualTo(expected));
}