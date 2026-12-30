using System.Collections.Concurrent;
using DualSenseClient.Controllers;
using DualSenseClient.GUI.Services;
using DualSenseClient.Settings;

namespace DualSenseClient.Tests.GUI.Services;

[TestFixture]
public sealed class NotificationPopupServiceTests
{
    [TestCase("https://github.com/sponsors", true)]
    [TestCase("HTTPS://example.com", true)]
    [TestCase("http://example.com", false)]
    [TestCase("file:///C:/Windows/System32/calc.exe", false)]
    [TestCase("C:\\Windows\\System32\\calc.exe", false)]
    [TestCase("ms-settings:display", false)]
    [TestCase("docs/page.html", false)]
    [TestCase("", false)]
    public void IsHttpsUrl_AcceptsOnlyAbsoluteHttps(string url, bool expected) =>
        Assert.That(NotificationPopupService.IsHttpsUrl(url), Is.EqualTo(expected));

    private const int Busy = 2;
    private const int Direct3DFullScreen = 3;
    private const int Presentation = 4;
    private const int Free = 5;

    private string _tempDir = null!;
    private ControllerTracker _tracker = null!;
    private NotificationPopupService _service = null!;
    private ConcurrentQueue<FakeWindow> _windows = null!;
    private int _state;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotificationPopupServiceTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _tracker = new ControllerTracker();
        _windows = new ConcurrentQueue<FakeWindow>();
        _state = Free;
        _service = new NotificationPopupService(new SettingsService(settingsPath: Path.Combine(_tempDir, "config.json")), _tracker,
            new ControllerInfoService(controllersPath: Path.Combine(_tempDir, "controllers.json")))
        {
            QueryNotificationState = () => Volatile.Read(ref _state),
            RunOnUiThread = action =>
            {
                action();
                return Task.CompletedTask;
            },
            CreateWindow = item =>
            {
                FakeWindow window = new FakeWindow(item.Message);
                _windows.Enqueue(window);
                return window;
            },
            VisibleCheckInterval = TimeSpan.FromMilliseconds(10),
            PendingCheckInterval = TimeSpan.FromMilliseconds(10)
        };
    }

    [TearDown]
    public void TearDown()
    {
        _service.Dispose();
        foreach (FakeWindow window in _windows)
        {
            window.Close();
        }

        _tracker.Dispose();
        try
        {
            Directory.Delete(_tempDir, true);
        }
        catch
        {
            // best-effort cleanup
        }
    }

    [TestCase(Busy)]
    [TestCase(Direct3DFullScreen)]
    [TestCase(Presentation)]
    public void Popup_WhileAGameIsInFront_IsDroppedForGood(int state)
    {
        _state = state;
        _service.ShowMessage("title", "dropped");
        Assert.That(_windows, Is.Empty);

        _state = Free;
        Thread.Sleep(100);
        Assert.That(_windows, Is.Empty);
    }

    [TestCase(1)]
    [TestCase(Free)]
    [TestCase(6)]
    [TestCase(7)]
    [TestCase(null)]
    public void Popup_InAnOrdinaryStateOrAfterAFailedQuery_IsShown(int? state)
    {
        _service.QueryNotificationState = () => state;
        _service.ShowMessage("title", "message");

        Assert.That(_windows, Has.Count.EqualTo(1));
    }

    [Test]
    public void LowBattery_WhileAGameIsInFront_IsShownOnceAfterwards()
    {
        _state = Direct3DFullScreen;
        _service.ShowLowBattery("pad", 20);
        _service.ShowLowBattery("pad", 10);
        Thread.Sleep(100);
        Assert.That(_windows, Is.Empty);

        _state = Free;
        Assert.That(SpinWait.SpinUntil(() => !_windows.IsEmpty, 5000), Is.True);
        Assert.That(_windows.Single().IsVisible, Is.True);
        _windows.Single().Close();
        Thread.Sleep(100);
        Assert.That(_windows, Has.Count.EqualTo(1));
    }

    [Test]
    public void QueuedPopup_IsCheckedWhenItIsShown_NotWhenItIsQueued()
    {
        _service.VisibleCheckInterval = TimeSpan.FromSeconds(30);
        _service.ShowMessage("title", "first");
        _service.ShowMessage("title", "queued while free");
        _state = Direct3DFullScreen;
        _windows.Single().Close();
        Thread.Sleep(100);

        Assert.That(_windows, Has.Count.EqualTo(1));
    }

    [Test]
    public void VisiblePopup_IsTakenDownWhenAGameComesToTheFront()
    {
        _service.ShowMessage("title", "message", TimeSpan.FromSeconds(30));
        FakeWindow window = _windows.Single();

        _state = Direct3DFullScreen;

        Assert.That(SpinWait.SpinUntil(() => !window.IsVisible, 5000), Is.True);
        Assert.That(window.WasHidden, Is.True, "no closing animation over the game");
    }

    [Test]
    public void StickyPopup_WhileAGameIsInFront_IsNotShownAndCanBeDismissed()
    {
        _state = Direct3DFullScreen;
        Guid id = _service.ShowStickyNotification("title", "message");

        Assert.That(_windows, Is.Empty);
        Assert.That(() => _service.DismissStickyNotification(id), Throws.Nothing);
    }

    [Test]
    public void Dispose_StopsWaitingForTheGame()
    {
        _state = Direct3DFullScreen;
        _service.ShowLowBattery("pad", 10);
        _service.Dispose();

        _state = Free;
        Thread.Sleep(100);
        Assert.That(_windows, Is.Empty);
    }

    private sealed class FakeWindow : IPopupWindow
    {
        public FakeWindow(string message)
        {
            Message = message;
        }

        public event EventHandler? Closed;

        public string Message { get; }

        public bool IsVisible { get; private set; }

        public bool WasHidden { get; private set; }

        public void Show() => IsVisible = true;

        public void Hide()
        {
            WasHidden = true;
            IsVisible = false;
        }

        public void Close()
        {
            IsVisible = false;
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }
}