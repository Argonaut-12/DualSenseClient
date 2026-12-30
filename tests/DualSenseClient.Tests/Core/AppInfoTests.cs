using DualSenseClient.Core.Utilities;

namespace DualSenseClient.Tests.Core;

[TestFixture]
public sealed class AppInfoTests
{
    [TestCase("1.1.0-beta+0123456789abcdef", "v1.1.0-beta")]
    [TestCase("1.1.0-beta", "v1.1.0-beta")]
    [TestCase(null, "v1.1.0")]
    public void DisplayVersion_KeepsThePreReleaseSuffix(string? informationalVersion, string expected) =>
        Assert.That(AppInfo.DisplayVersion(informationalVersion, new Version(1, 1, 0, 0)), Is.EqualTo(expected));
}