using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public class SoundFileTests
    {
        private static string PathOf(string name) => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Audio", name);

        [Fact]
        public void TheThemeShipsNagisFiveSoundsAndASilentBackgroundTrack()
        {
            var names = Directory.GetFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Audio")).Select(Path.GetFileName).OrderBy(n => n);

            Assert.Equal(new[] { "activation.wav", "back.wav", "background.wav", "navigation.wav", "panel.wav", "startup.wav" }, names);
        }

        [Theory]
        [InlineData("navigation.wav", 60, false)]
        [InlineData("activation.wav", 160, false)]
        [InlineData("back.wav", 160, false)]
        [InlineData("panel.wav", 260, false)]
        [InlineData("startup.wav", 1700, false)]
        [InlineData("background.wav", 1000, true)]
        public void AudioFilesAreShortPcmAtTheExpectedLevel(string name, int milliseconds, bool silent)
        {
            using (var reader = new BinaryReader(File.OpenRead(PathOf(name))))
            {
                Assert.Equal("RIFF", new string(reader.ReadChars(4)));
                reader.ReadInt32();
                Assert.Equal("WAVEfmt ", new string(reader.ReadChars(8)));
                Assert.Equal(16, reader.ReadInt32());
                Assert.Equal(1, reader.ReadInt16());
                Assert.Equal(1, reader.ReadInt16());
                Assert.Equal(44100, reader.ReadInt32());
                reader.ReadInt32();
                reader.ReadInt16();
                Assert.Equal(16, reader.ReadInt16());
                Assert.Equal("data", new string(reader.ReadChars(4)));
                var samples = reader.ReadInt32() / 2;
                Assert.Equal(milliseconds, (int)Math.Round(samples * 1000.0 / 44100));

                var peak = 0;
                for (var i = 0; i < samples; i++) peak = Math.Max(peak, Math.Abs((int)reader.ReadInt16()));
                if (silent) Assert.Equal(0, peak);
                else Assert.InRange(peak, 1, 32767 / 2 + 1);
            }
        }
    }
}
