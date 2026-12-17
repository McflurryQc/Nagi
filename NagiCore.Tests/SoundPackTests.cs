using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class SoundPackTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "nagi-sounds-" + Guid.NewGuid().ToString("N"));
        private readonly SoundPacks packs;

        public SoundPackTests()
        {
            packs = new SoundPacks(Path.Combine(root, "theme"), Path.Combine(root, "data"));
            foreach (var file in SoundPacks.Files.Values) CopyCue(Path.Combine(root, "theme", "Audio"), file);
        }

        [Fact]
        public void RemovedBundledUnslotSelectionKeepsItsPreferenceAndUsesNagi()
        {
            var store = new SettingsStore(Path.Combine(root, "player.json"));
            File.WriteAllText(store.FilePath, "{\"SoundPack\":\"bundled:unslot\"}");
            store.Load();
            packs.Refresh();

            Assert.Equal("bundled:unslot", store.Current.SoundPack);
            Assert.Null(packs.Find(store.Current.SoundPack));
            Assert.Same(packs.DefaultClip(InterfaceSound.Move), packs.Resolve(store.Current.SoundPack, InterfaceSound.Move));
        }

        [Fact]
        public void NagiIsAvailableWithNoOtherPacks()
        {
            packs.Refresh();

            Assert.Equal(SoundPacks.DefaultId, Assert.Single(packs.Available).Id);
            Assert.EndsWith("activation.wav", packs.Resolve(null, InterfaceSound.Select).Path);
            Assert.False(Directory.Exists(packs.CustomFolder));
        }

        [Fact]
        public void OlderConsoleSelectionsFindTheirDownloadOrFallBackToNagi()
        {
            var featured = DeckThemesAudio.ConsolePacks.Single(pack => pack.Name == "PS5");
            var store = new SettingsStore(Path.Combine(root, "player.json"));
            File.WriteAllText(store.FilePath, "{\"SoundPack\":\"bundled:ps5\"}");
            store.Load();
            packs.Refresh();

            Assert.Equal(featured.SoundPackId, store.Current.SoundPack);
            Assert.Same(packs.DefaultClip(InterfaceSound.Move), packs.Resolve(store.Current.SoundPack, InterfaceSound.Move));

            var downloaded = DeckThemesImport.Folder(packs.DownloadedFolder, featured.Id);
            var move = CopyCue(downloaded, "navigation.wav");
            File.WriteAllText(Path.Combine(downloaded, DeckThemesImport.NameFile), "PS5");
            CopyCue(Path.Combine(root, "theme", "SoundPacks", "PS5"), "navigation.wav");
            packs.Refresh();

            Assert.Equal(move, packs.Resolve(store.Current.SoundPack, InterfaceSound.Move).Path);
            Assert.Equal("PS5", SettingsCatalog.SoundPackOption(packs.Find(store.Current.SoundPack)).Label);
            Assert.Single(packs.Available, pack => pack.Id == featured.SoundPackId);
        }

        [Fact]
        public void BundledAndCustomPacksHaveSeparateIdsAndStableOrder()
        {
            CopyCue(Path.Combine(root, "theme", "SoundPacks", "Arcade"), "navigation.wav");
            CopyCue(Path.Combine(root, "theme", "SoundPacks", "Handheld"), "startup.wav");
            CopyCue(Path.Combine(packs.CustomFolder, "Arcade"), "activation.wav");
            CopyCue(Path.Combine(packs.CustomFolder, "nagi"), "back.wav");
            Directory.CreateDirectory(Path.Combine(packs.CustomFolder, "Empty"));
            packs.Refresh();

            Assert.Equal(new[] { "nagi", "bundled:arcade", "bundled:handheld", "custom:arcade", "custom:nagi" },
                packs.Available.Select(pack => pack.Id));
            Assert.Equal("Arcade", packs.Find("custom:ARCADE").Name);
            Assert.NotEqual(packs.Resolve("bundled:Arcade", InterfaceSound.Move).Path, packs.Resolve("custom:Arcade", InterfaceSound.Move).Path);
        }

        [Fact]
        public void EachMissingOrCorruptCueUsesTheNagiClip()
        {
            var folder = Path.Combine(packs.CustomFolder, "Quiet");
            var move = CopyCue(folder, "navigation.wav");
            File.WriteAllText(Path.Combine(folder, "activation.wav"), "corrupt");
            packs.Refresh();

            Assert.Equal(move, packs.Resolve("custom:Quiet", InterfaceSound.Move).Path);
            Assert.Same(packs.DefaultClip(InterfaceSound.Select), packs.Resolve("custom:Quiet", InterfaceSound.Select));
            Assert.Same(packs.DefaultClip(InterfaceSound.Startup), packs.Resolve("custom:Quiet", InterfaceSound.Startup));

            File.Delete(move);
            packs.Refresh();

            Assert.Null(packs.Find("custom:Quiet"));
            Assert.Same(packs.DefaultClip(InterfaceSound.Move), packs.Resolve("custom:Quiet", InterfaceSound.Move));
        }

        [Theory]
        [InlineData(20, 22050)]
        [InlineData(34, 8)]
        [InlineData(4, int.MaxValue)]
        [InlineData(40, int.MaxValue)]
        public void UnsupportedAndTruncatedWaveFilesAreSkipped(int offset, int invalid)
        {
            var file = CopyCue(Path.Combine(packs.CustomFolder, "Broken"), "navigation.wav");
            using (var writer = new BinaryWriter(File.OpenWrite(file)))
            {
                writer.BaseStream.Position = offset;
                if (offset == 34) writer.Write((short)invalid);
                else writer.Write(invalid);
            }

            packs.Refresh();
            Assert.Single(packs.Available);
        }

        [Fact]
        public void StartupLengthIsAcceptedOnlyForStartup()
        {
            var folder = Path.Combine(packs.CustomFolder, "Long");
            var startup = CopyCue(folder, "startup.wav");
            File.Copy(startup, Path.Combine(folder, "panel.wav"));
            packs.Refresh();

            Assert.Equal(startup, packs.Resolve("custom:Long", InterfaceSound.Startup).Path);
            Assert.Same(packs.DefaultClip(InterfaceSound.Panel), packs.Resolve("custom:Long", InterfaceSound.Panel));
        }

        private static string CopyCue(string folder, string file)
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, file);
            File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Audio", file), path);
            return path;
        }

        public void Dispose() => Directory.Delete(root, recursive: true);
    }
}
