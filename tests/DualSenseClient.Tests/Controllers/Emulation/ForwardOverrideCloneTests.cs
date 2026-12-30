using System.Reflection;
using DualSenseClient.Controllers.Emulation;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Tests.Controllers.Emulation;

[TestFixture]
public sealed class ForwardOverrideCloneTests
{
    [Test]
    public void CloneWithTemporaryOverride_KeepsEveryOtherForwardSetting()
    {
        // AudioFromSystemOutput is a view of AudioSource, so it follows the override.
        string[] overridden = [nameof(ForwardSettings.AudioSource), nameof(ForwardSettings.AudioApp), nameof(ForwardSettings.AudioFromSystemOutput)];
        PropertyInfo[] kept = typeof(ForwardSettings).GetProperties().Where(property => !overridden.Contains(property.Name)).ToArray();
        EmulationSettings stored = new EmulationSettings();
        ForwardSettings defaults = new ForwardSettings();
        foreach (PropertyInfo property in kept)
        {
            object value = property.GetValue(defaults)!;
            object changed = value switch
            {
                bool flag => !flag,
                int number => number + 1,
                double number => number + 1,
                Enum member => Enum.GetValues(property.PropertyType).Cast<object>().First(other => !other.Equals(member)),
                _ => throw new AssertionException($"Add a non-default value for {property.Name}")
            };
            property.SetValue(stored.Forward, changed);
        }

        EmulationSettings result = EmulationService.CloneWithTemporaryOverride(stored, stored.Mode, stored.Variant.DualSense,
            stored.Variant.DualShock4, EmulationAudioSource.Application, "game.exe");

        Assert.Multiple(() =>
        {
            Assert.That(result.Forward, Is.Not.SameAs(stored.Forward));
            Assert.That(result.Forward.AudioSource, Is.EqualTo(EmulationAudioSource.Application));
            Assert.That(result.Forward.AudioApp, Is.EqualTo("game.exe"));
            Assert.That(stored.Forward.AudioApp, Is.Empty, "the stored settings must not be mutated");
            foreach (PropertyInfo property in kept)
            {
                Assert.That(property.GetValue(result.Forward), Is.EqualTo(property.GetValue(stored.Forward)), property.Name);
                Assert.That(property.GetValue(result.Forward), Is.Not.EqualTo(property.GetValue(defaults)), property.Name);
            }
        });
    }
}