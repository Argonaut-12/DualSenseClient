using DualSenseClient.Controllers.DualSense.Audio;
using DualSenseClient.Controllers.DualSense.Audio.Windows;

namespace DualSenseClient.Tests.Controllers.DualSense.Audio;

public class DualSenseAudioPlayerTests
{
    [TestCase(true, false, false, true)]
    [TestCase(false, true, false, true)]
    [TestCase(false, false, false, false)]
    [TestCase(true, true, true, false)]
    public void IsAudibleOnController_NeedsSpeakerOrHeadsetAndNotHapticsOnly(bool speaker, bool headset, bool hapticsOnly, bool audible)
    {
        // No device and no file: ApplyOptions touches neither the engine nor the finder.
        using DualSenseAudioPlayer player = new DualSenseAudioPlayer(null, null!, null!)
        {
            HapticsOnly = hapticsOnly
        };

        player.ApplyOptions(false, speaker, headset, true, 0x50, 1f);

        Assert.That(player.IsAudibleOnController, Is.EqualTo(audible));
    }

    [TestCase(4)]
    [TestCase(8)]
    public void ToUsbHapticChannels_PutsTheHapticPairAtHalfTheChannelCount(int channels)
    {
        float[] stereo = new float[DualSenseBtAudioPipeline.FramesPerBlock * 2];
        for (int i = 0; i < DualSenseBtAudioPipeline.FramesPerBlock; i++)
        {
            stereo[i * 2] = 0.5f;
            stereo[i * 2 + 1] = -0.25f;
        }

        float[] output = new float[DualSenseBtAudioPipeline.FramesPerBlock * channels];
        Array.Fill(output, 1f);
        float[] expected = new float[channels];
        expected[0] = 0.25f;
        expected[1] = -0.125f;
        expected[channels / 2] = 1f;
        expected[channels / 2 + 1] = -0.5f;

        DualSenseAudioPlayer.ToUsbHapticChannels(stereo, output, 0.5f, 2f);

        Assert.That(output[^channels..], Is.EqualTo(expected));

        DualSenseAudioPlayer.ToUsbHapticChannels(stereo, output, 0.5f, 0f);
        expected[channels / 2] = 0f;
        expected[channels / 2 + 1] = 0f;

        Assert.That(output[^channels..], Is.EqualTo(expected));
    }

    [TestCase(2)]
    [TestCase(4)]
    [TestCase(8)]
    public void UsbTargetExpandBlock_MapsTheFedChannelsIntoTheStreamLayout(int channels)
    {
        short[] quad = new short[DualSenseBtAudioPipeline.FramesPerBlock * 4];
        for (int i = 0; i < quad.Length; i++)
        {
            quad[i] = (short)((i % 4 + 1) * 1000);
        }

        float[] output = new float[DualSenseBtAudioPipeline.FramesPerBlock * channels];
        float[] expected = new float[channels];
        expected[0] = 1000 / 32768f;
        expected[1] = 2000 / 32768f;
        if (channels > 2)
        {
            expected[channels / 2] = 3000 / 32768f;
            expected[channels / 2 + 1] = 4000 / 32768f;
        }

        DualSenseUsbAudioTarget.ExpandBlock(quad, output);

        Assert.That(output[^channels..], Is.EqualTo(expected));
    }

    [Test]
    public void ToUsbFourChannel_AppliesSoftwareGainToAudioOnly()
    {
        float[] stereo = new float[DualSenseBtAudioPipeline.FramesPerBlock * 2];
        for (int i = 0; i < DualSenseBtAudioPipeline.FramesPerBlock; i++)
        {
            stereo[i * 2] = 0.5f;
            stereo[i * 2 + 1] = -0.5f;
        }

        float[] quad = new float[DualSenseBtAudioPipeline.FramesPerBlock * 4];

        DualSenseAudioPlayer.ToUsbHapticChannels(stereo, quad, 0.5f, 1f);

        Assert.Multiple(() =>
        {
            Assert.That(quad[0], Is.EqualTo(0.25f), "the front-left audio channel must be scaled");
            Assert.That(quad[1], Is.EqualTo(-0.25f), "the front-right audio channel must be scaled");
            Assert.That(quad[2], Is.EqualTo(0.5f), "the rear-left haptics channel must stay unscaled");
            Assert.That(quad[3], Is.EqualTo(-0.5f), "the rear-right haptics channel must stay unscaled");
        });
    }
}