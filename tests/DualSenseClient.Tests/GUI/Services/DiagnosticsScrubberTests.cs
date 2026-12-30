using DualSenseClient.GUI.Services;

namespace DualSenseClient.Tests.GUI.Services;

/// <summary>
/// What a diagnostics export removes. All values are invented.
/// </summary>
[TestFixture]
public sealed class DiagnosticsScrubberTests
{
    private static readonly DiagnosticsScrubber Scrubber = new DiagnosticsScrubber(
        "Sam", @"C:\Users\Sam", "SAM-DESKTOP", [("Sam's pad", "<controller>"), ("Racing", "<profile>")]);

    [TestCase("MAC AA:BB:CC:DD:EE:FF.", "MAC <mac>.")]
    [TestCase("MAC aa-bb-cc-dd-ee-ff", "MAC <mac>")]
    [TestCase("/org/bluez/hci0/dev_AA_BB_CC_DD_EE_FF", "/org/bluez/hci0/dev_<mac>")]
    [TestCase("serial a1b2c3d4e5f6 ok", "serial <mac> ok")]
    [TestCase("address 0xAABBCCDDEEFF", "address 0x<mac>")]
    [TestCase(@"BTHENUM\x\8&1&0&AABBCCDDEEFF_C00000000", @"BTHENUM\x\8&1&0&<mac>_C00000000")]
    [TestCase(@"USB\VID_054C&PID_0CE6\E6614103E7", @"USB\VID_054C&PID_0CE6\<serial>")]
    [TestCase(@"\\?\usb#vid_2e8a&pid_000f#E6614103E7#{guid}", @"\\?\usb#vid_2e8a&pid_000f#<serial>#{guid}")]
    [TestCase("Serial Number: XY12345678", "Serial Number: <serial>")]
    [TestCase(@"C:\Users\Sam\app.exe", @"%USERPROFILE%\app.exe")]
    [TestCase("c:/users/SAM/app.exe", "%USERPROFILE%/app.exe")]
    [TestCase(@"""C:\\Users\\Sam\\app.exe""", @"""%USERPROFILE%\\app.exe""")]
    [TestCase(@"'C:\Users\Sam\Games\Secret\game.exe'", @"'%USERPROFILE%\...\game.exe'")]
    [TestCase(@"'D:\Private\Games\game.exe' failed", @"'D:\...\game.exe' failed")]
    [TestCase(@"C:\Users\Alex Smith\x.log", @"%USERPROFILE%\x.log")]
    [TestCase("/home/alex/x.log", "%USERPROFILE%/x.log")]
    [TestCase("user sam on sam-desktop", "user <user> on <machine>")]
    [TestCase("Sample samurai balsam", "Sample samurai balsam")]
    [TestCase("Registered controller 'Sam's pad' now", "Registered controller '<controller>' now")]
    [TestCase("Applying profile 'racing'", "Applying profile '<profile>'")]
    [TestCase("Racing is a word", "Racing is a word")]
    [TestCase("Opened 'my holiday song.mp3' (3.0s)", "Opened '<audio file>' (3.0s)")]
    [TestCase("Playback started (song.flac)", "Playback started (<audio file>)")]
    public void Scrub_RemovesPersonalData(string input, string expected) => Assert.That(Scrubber.Scrub(input), Is.EqualTo(expected));

    [TestCase("{00001124-0000-1000-8000-00805f9b34fb}")]
    [TestCase("Input report: 01-80-7F-80-80-00-00-2A-08-00")]
    [TestCase("2026-12-30 10:11:12.123 1234567 reports, 0x0DF2, **:**:**:**:EE:FF")]
    public void Scrub_LeavesOrdinaryTextAlone(string input) => Assert.That(Scrubber.Scrub(input), Is.EqualTo(input));
}