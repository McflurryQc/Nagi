using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class DeckThemesAudioTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "nagi-deckthemes-" + Guid.NewGuid().ToString("N"));
        private static readonly DeckThemesPack Pack = new DeckThemesPack(Guid.NewGuid(), "Arcade", "Player");

        [Fact]
        public void CatalogKeepsAudioWithValidArchiveIdsAndReportsMorePages()
        {
            var ps5 = DeckThemesAudio.ConsolePacks.Single(featured => featured.Name == "PS5");
            const string blob = "20a65306-ad0b-43b7-9b5b-d3461e05a941";
            var json = $@"{{""total"":13,""items"":[
                {{""id"":""{ps5.Id}"",""name"":""PS5_Sounds"",""type"":""Audio"",""download"":{{""id"":""{blob}"",""blobType"":""Zip""}},""specifiedAuthor"":""theamanproject""}},
                {{""id"":""{Pack.Id}"",""name"":""Not Audio"",""type"":""CSS"",""download"":{{""id"":""{blob}"",""blobType"":""Zip""}}}},
                {{""id"":""{Pack.Id}"",""name"":""Invalid"",""type"":""Audio"",""download"":{{""id"":""bad"",""blobType"":""Zip""}}}}
            ]}}";

            var page = DeckThemesAudio.ParsePage(json, 1);
            Assert.True(page.HasMore);
            var pack = Assert.Single(page.Packs);
            Assert.Equal("PS5", pack.Name);
            Assert.Equal("theamanproject", pack.Author);
            Assert.Equal(Guid.Parse(blob), pack.Blob);
            Assert.False(DeckThemesAudio.ParsePage(json, 2).HasMore);
        }

        [Fact]
        public void ImportHonorsMappingsAndIgnoredCuesAndConvertsFloatWave()
        {
            var zip = MakeArchive(@"{
                ""music"":false,
                ""ignore"":[""deck_ui_hide_modal.wav""],
                ""mappings"":{""deck_ui_navigation.wav"":[""absent.wav"",""clips/move.wav""]}
            }", ("clips/move.wav", FloatWave()), ("deck_ui_hide_modal.wav", FloatWave()), ("../start.wav", FloatWave()));

            DeckThemesImport.Install(zip, root, Pack, CancellationToken.None);

            var path = DeckThemesImport.Folder(root, Pack.Id);
            var imported = new SoundPacks.Pack(Pack.SoundPackId, Pack.Name, false, path);
            var move = imported.ClipFor(InterfaceSound.Move);
            Assert.NotNull(move);
            Assert.Equal(44 + 48000 * 2, new FileInfo(move.Path).Length);
            Assert.Null(imported.ClipFor(InterfaceSound.Back));
            Assert.Null(imported.ClipFor(InterfaceSound.Startup));
            Assert.Single(Directory.GetDirectories(root));
            Assert.False(File.Exists(Path.Combine(root, "start.wav")));
        }

        [Fact]
        public void InvalidOrCancelledImportsLeaveInstalledPacksAlone()
        {
            var valid = MakeArchive("{}", ("deck_ui_navigation.wav", FloatWave()));
            DeckThemesImport.Install(valid, root, Pack, CancellationToken.None);
            var target = DeckThemesImport.Folder(root, Pack.Id);
            var installed = Path.Combine(target, "navigation.wav");
            var bytes = File.ReadAllBytes(installed);
            var invalid = MakeArchive("{}", ("deck_ui_navigation.wav", new byte[] { 1, 2, 3 }));

            Assert.Throws<InvalidDataException>(() => DeckThemesImport.Install(invalid, root, Pack, CancellationToken.None));
            Assert.Throws<OperationCanceledException>(() => DeckThemesImport.Install(valid, root, Pack, new CancellationToken(true)));
            Assert.Equal(bytes, File.ReadAllBytes(installed));
            Assert.Single(Directory.GetDirectories(root));
        }

        [Fact]
        public void AManifestCannotMapCuesOutsideItsOwnFolder()
        {
            var zip = MakeArchive(@"{""mappings"":{""deck_ui_navigation.wav"":[""../outside.wav""]}}",
                ("../outside.wav", FloatWave()));

            Assert.Throws<InvalidDataException>(() => DeckThemesImport.Install(zip, root, Pack, CancellationToken.None));
            Assert.Empty(Directory.GetDirectories(root));
        }

        [Fact]
        public void PreviewCanReadPreparedCuesWithoutInstallingAndPublishThemAfterwards()
        {
            var archive = MakeArchive("{}", ("deck_ui_navigation.wav", FloatWave()));
            var packs = new SoundPacks(root, root);
            var settings = new SettingsStore(Path.Combine(root, "profile.json"));
            settings.Load();

            using (var staged = DeckThemesImport.Prepare(archive, packs.DownloadedFolder, Pack, CancellationToken.None))
            {
                Assert.NotNull(staged.Read().ClipFor(InterfaceSound.Move));
                packs.Refresh();
                Assert.Null(packs.Find(Pack.SoundPackId));
                Assert.Equal(SoundPacks.DefaultId, settings.Current.SoundPack);
                Assert.Throws<OperationCanceledException>(() => staged.Publish(new CancellationToken(true)));
                Assert.False(Directory.Exists(DeckThemesImport.Folder(packs.DownloadedFolder, Pack.Id)));
                staged.Publish(CancellationToken.None);
            }

            packs.Refresh();
            Assert.NotNull(packs.Find(Pack.SoundPackId));
            Assert.Single(Directory.GetDirectories(packs.DownloadedFolder));
            Assert.Equal(SoundPacks.DefaultId, settings.Current.SoundPack);
        }

        [Fact]
        public void ClosingAStagedPreviewDiscardsIt()
        {
            var archive = MakeArchive("{}", ("deck_ui_navigation.wav", FloatWave()));
            using (var staged = DeckThemesImport.Prepare(archive, root, Pack, CancellationToken.None))
                Assert.NotNull(staged.Read().ClipFor(InterfaceSound.Move));

            Assert.Empty(Directory.GetDirectories(root));
        }

        [Fact]
        public void UninstallRemovesOnlyTheDownloadAndASavedProfileUsesNagiUntilReinstall()
        {
            var archive = MakeArchive("{}", ("deck_ui_navigation.wav", FloatWave()));
            var packs = new SoundPacks(AppDomain.CurrentDomain.BaseDirectory, root);
            var settings = new SettingsStore(Path.Combine(root, "player.json"));
            var other = new DeckThemesPack(Guid.NewGuid(), "Other", "Player");
            DeckThemesImport.Install(archive, packs.DownloadedFolder, Pack, CancellationToken.None);
            DeckThemesImport.Install(archive, packs.DownloadedFolder, other, CancellationToken.None);
            var custom = Path.Combine(packs.CustomFolder, Pack.Name);
            Directory.CreateDirectory(custom);
            File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Audio", "navigation.wav"), Path.Combine(custom, "navigation.wav"));
            settings.Load();
            Assert.True(settings.SaveSoundPack(Pack.SoundPackId));
            packs.Refresh();
            Assert.Equal(Pack.Id, packs.Find(settings.Current.SoundPack).DownloadId);
            Assert.Null(packs.Find("custom:arcade").DownloadId);
            Assert.Null(packs.Find(SoundPacks.DefaultId).DownloadId);

            DeckThemesImport.Uninstall(packs.DownloadedFolder, Pack.Id);
            DeckThemesImport.Uninstall(packs.DownloadedFolder, Pack.Id);
            packs.Refresh();

            Assert.Single(Directory.GetDirectories(packs.DownloadedFolder));
            Assert.Null(packs.Find(Pack.SoundPackId));
            Assert.NotNull(packs.Find(other.SoundPackId));
            Assert.NotNull(packs.Find("custom:arcade"));
            Assert.Equal(Pack.SoundPackId, settings.Current.SoundPack);
            Assert.Same(packs.DefaultClip(InterfaceSound.Move), packs.Resolve(settings.Current.SoundPack, InterfaceSound.Move));

            DeckThemesImport.Install(archive, packs.DownloadedFolder, Pack, CancellationToken.None);
            packs.Refresh();
            var restored = packs.Resolve(settings.Current.SoundPack, InterfaceSound.Move);
            Assert.Equal(Path.Combine(DeckThemesImport.Folder(packs.DownloadedFolder, Pack.Id), "navigation.wav"), restored.Path);
        }

        [Fact]
        public void ConsolePacksLeadOnlyTheFirstUnfilteredPage()
        {
            var ps5 = DeckThemesAudio.ConsolePacks.Single(featured => featured.Name == "PS5");
            var listed = new DeckThemesPack(ps5.Id, "PS5", "theamanproject", Guid.NewGuid());
            var online = new[] { Pack, listed };

            var first = DeckThemesAudio.Arrange(online, 1, unfiltered: true);
            Assert.Equal(DeckThemesAudio.ConsolePacks.Select(pack => pack.Id).Concat(new[] { Pack.Id }), first.Select(pack => pack.Id));
            Assert.Same(listed, first.Single(pack => pack.Id == ps5.Id));
            Assert.Equal(new[] { Pack }, DeckThemesAudio.Arrange(online, 2, unfiltered: true));
            Assert.Equal(online, DeckThemesAudio.Arrange(online, 2, unfiltered: false));
        }

        [Fact]
        public void ReinstallingRepairsADownloadedPackThatLostItsName()
        {
            var packs = new SoundPacks(root, root);
            var archive = MakeArchive("{}", ("deck_ui_navigation.wav", FloatWave()));
            DeckThemesImport.Install(archive, packs.DownloadedFolder, Pack, CancellationToken.None);
            File.Delete(Path.Combine(DeckThemesImport.Folder(packs.DownloadedFolder, Pack.Id), DeckThemesImport.NameFile));
            packs.Refresh();
            Assert.Null(packs.Find(Pack.SoundPackId));

            DeckThemesImport.Install(archive, packs.DownloadedFolder, Pack, CancellationToken.None);

            packs.Refresh();
            Assert.Equal(Pack.Name, packs.Find(Pack.SoundPackId)?.Name);
            Assert.Single(Directory.GetDirectories(packs.DownloadedFolder));
        }

        [Fact]
        public void LeftoverStagingFoldersAreRemovedAndInstalledPacksKept()
        {
            var archive = MakeArchive("{}", ("deck_ui_navigation.wav", FloatWave()));
            DeckThemesImport.Install(archive, root, Pack, CancellationToken.None);
            var abandoned = DeckThemesImport.Prepare(archive, root, Pack, CancellationToken.None);
            Directory.CreateDirectory(Path.Combine(root, ".import-0123-previous"));

            DeckThemesImport.RemoveLeftovers(root);
            DeckThemesImport.RemoveLeftovers(Path.Combine(root, "missing"));

            Assert.Equal(new[] { DeckThemesImport.Folder(root, Pack.Id) }, Directory.GetDirectories(root));
            Assert.Null(abandoned.Read().ClipFor(InterfaceSound.Move));
            abandoned.Dispose();
        }

        private static byte[] MakeArchive(string manifest, params (string Name, byte[] Data)[] files)
        {
            using (var stream = new MemoryStream())
            {
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
                {
                    Write(zip, "Pack/pack.json", Encoding.UTF8.GetBytes(manifest));
                    foreach (var file in files) Write(zip, "Pack/" + file.Name, file.Data);
                }
                return stream.ToArray();
            }
        }

        private static void Write(ZipArchive zip, string name, byte[] data)
        {
            using (var entry = zip.CreateEntry(name).Open()) entry.Write(data, 0, data.Length);
        }

        private static byte[] FloatWave()
        {
            const int frames = 60000;
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + frames * 4);
                writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                writer.Write(16);
                writer.Write((short)3);
                writer.Write((short)1);
                writer.Write(48000);
                writer.Write(48000 * 4);
                writer.Write((short)4);
                writer.Write((short)32);
                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(frames * 4);
                for (var i = 0; i < frames; i++) writer.Write(i % 2 == 0 ? 0.25f : -0.25f);
                return stream.ToArray();
            }
        }

        public void Dispose()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
