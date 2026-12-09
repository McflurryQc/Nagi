using System.Collections.Generic;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class QuickSoundTests
    {
        private static readonly List<string> Three = new List<string> { "headset", "tv", "speakers" };

        [Theory]
        [InlineData(64, 1, 66)]
        [InlineData(64, -1, 62)]
        [InlineData(99, 1, 100)]
        [InlineData(100, 1, 100)]
        [InlineData(1, -1, 0)]
        [InlineData(0, -1, 0)]
        public void TheVolumeStepsByTwoBetweenZeroAndAHundred(int volume, int direction, int expected)
        {
            Assert.Equal(expected, QuickVolume.Step(volume, direction));
        }

        [Fact]
        public void OutputsStepToTheirNeighboursAndStopAtTheEnds()
        {
            Assert.Equal("tv", QuickVolume.Neighbour(Three, "headset", 1));
            Assert.Equal("headset", QuickVolume.Neighbour(Three, "tv", -1));
            Assert.Null(QuickVolume.Neighbour(Three, "speakers", 1));
            Assert.Null(QuickVolume.Neighbour(Three, "headset", -1));
            Assert.Null(QuickVolume.Neighbour(new List<string> { "headset" }, "headset", 1));
            Assert.Null(QuickVolume.Neighbour(Three, "gone", 1));
        }

        [Fact]
        public void TheOutputShowsItsPlaceOnlyAmongSeveral()
        {
            Assert.Equal("· 2 of 3", QuickVolume.Place(Three, "tv"));
            Assert.Equal("", QuickVolume.Place(new List<string> { "headset" }, "headset"));
        }

        [Fact]
        public void TheCardShowsTheVolumeMutedAndTheOutput()
        {
            var sound = new QuickSound();
            var outputs = new List<AudioOutput> { new AudioOutput("headset", "Headset"), new AudioOutput("tv", "LG TV (HDMI)") };
            sound.Show(new AudioState { Id = "tv", Name = "LG TV (HDMI)", Volume = 64 }, outputs);

            Assert.True(sound.Available);
            Assert.Equal("64 · LG TV (HDMI)", sound.VolumeText);
            Assert.Equal("64", sound.VolumeValue);
            Assert.Equal("Output · 2 of 2", sound.OutputDetail);
            Assert.Equal(0.64, sound.Level, 3);
            Assert.Equal("LG TV (HDMI)", sound.OutputName);
            Assert.Equal("· 2 of 2", sound.OutputPlace);

            sound.Show(new AudioState { Id = "tv", Name = "LG TV (HDMI)", Volume = 64, Muted = true }, null);
            Assert.Equal("Muted · LG TV (HDMI)", sound.VolumeText);
            Assert.Equal("Muted", sound.VolumeValue);
            Assert.Equal(0, sound.Level);
            Assert.Equal(2, sound.Outputs.Count);

            sound.Show(null, null);
            Assert.False(sound.Available);
        }

        [Fact]
        public void VolumeAndOutputHintsSayWhatLeftAndRightDo()
        {
            var volume = HintSets.For(HintPlace.QuickVolume, ButtonStyle.Xbox, false, "Unmute");
            Assert.Equal(new[] { "Volume", "Unmute", "Close" }, new[] { volume[0].Label, volume[1].Label, volume[2].Label });
            Assert.Equal(HintSets.LeftRight, volume[0].Key);

            var output = HintSets.For(HintPlace.QuickOutput, ButtonStyle.Xbox);
            Assert.Equal(new[] { "Output", "Close" }, new[] { output[0].Label, output[1].Label });
        }
    }
}
