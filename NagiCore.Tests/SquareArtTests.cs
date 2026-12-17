using System;
using System.IO;
using System.Linq;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class SquareArtTests : IDisposable
    {
        private const string Key = "0123456789abcdef0123456789ABCDEF";
        private readonly string folder = Path.Combine(Path.GetTempPath(), "NagiSquareTests", Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [Fact]
        public void SquareTilesStartOffWithNoKey()
        {
            var settings = new NagiSettings();

            Assert.False(settings.SquareTiles);
            Assert.Equal("", settings.SteamGridDbKey);
        }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(true, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, true, true)]
        public void EitherScreenCanEnableSquareArtwork(bool home, bool library, bool enabled)
        {
            var settings = new NagiSettings { SquareTiles = home, LibrarySquareTiles = library };

            Assert.Equal(enabled, settings.UsesSquareArt);
        }

        [Fact]
        public void AManualSquareTakesPriorityOverTheDownloadedFileWithoutAKey()
        {
            Directory.CreateDirectory(folder);
            var squares = new SquareArt(folder, null, null);
            var game = Guid.NewGuid();
            var downloaded = Path.Combine(folder, game + ".jpg");
            File.WriteAllText(downloaded, "");
            Assert.Equal(downloaded, squares.FileFor(game));

            var picked = squares.ManualPath(game);
            Directory.CreateDirectory(Path.GetDirectoryName(picked));
            File.WriteAllText(picked, "");
            Assert.Equal(picked, squares.FileFor(game));
        }

        [Fact]
        public void TheKeyIsSavedSealedAndReadBack()
        {
            var file = Path.Combine(folder, "settings.json");
            var store = new SettingsStore(file);
            store.Load();

            store.Update(s => s.SteamGridDbKey = Secret.Protect(Key));
            var text = File.ReadAllText(file);
            var again = new SettingsStore(file);
            again.Load();

            Assert.DoesNotContain(Key, text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("SteamGridDbKey", text);
            Assert.Equal(Key, SquareKeys.OwnKey(again.Current));
        }

        [Fact]
        public void AKeyThatCannotBeUnsealedCountsAsNone()
        {
            Assert.Null(SquareKeys.OwnKey(new NagiSettings { SteamGridDbKey = "bm90IGEgc2VhbGVkIGtleQ==" }));
            Assert.Null(SquareKeys.OwnKey(new NagiSettings { SteamGridDbKey = "not base64" }));
            Assert.Null(Secret.Unprotect(""));
        }

        [Theory]
        [InlineData(Key, true)]
        [InlineData(" " + Key + " ", true)]
        [InlineData("0123456789abcdef0123456789abcde", false)]
        [InlineData("0123456789abcdef0123456789abcdefg", false)]
        [InlineData("0123456789abcdef0123456789abcdez", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void AKeyIs32HexCharacters(string key, bool looksRight) => Assert.Equal(looksRight, SquareKeys.LooksLikeKey(key));

        [Fact]
        public void TheAddOnsKeyComesFromItsConfig()
        {
            Assert.Equal(Key, SquareKeys.KeyInAddonConfig("{\"ApiKey\": \"" + Key + "\", \"Other\": 1}"));
            Assert.Null(SquareKeys.KeyInAddonConfig("{\"ApiKey\": \"\"}"));
            Assert.Null(SquareKeys.KeyInAddonConfig("{\"ApiKey\": null}"));
            Assert.Null(SquareKeys.KeyInAddonConfig("{\"Other\": 1}"));
            Assert.Null(SquareKeys.KeyInAddonConfig("not json"));
            Assert.Null(SquareKeys.KeyInAddonConfig(null));
        }

        [Fact]
        public void TheOwnKeyComesBeforeTheAddOns()
        {
            var data = Path.Combine(folder, "ExtensionsData");
            var addon = Path.Combine(data, SquareKeys.AddonId);
            Directory.CreateDirectory(addon);
            var addonKey = new string('a', 32);
            File.WriteAllText(Path.Combine(addon, "config.json"), "{\"ApiKey\": \"" + addonKey + "\"}");
            var keys = new SquareKeys(data);

            Assert.Equal(KeySource.Addon, keys.SourceFor(new NagiSettings()));
            Assert.Equal(addonKey, keys.KeyFor(new NagiSettings()));
            var own = new NagiSettings { SteamGridDbKey = Secret.Protect(Key) };
            Assert.Equal(KeySource.Own, keys.SourceFor(own));
            Assert.Equal(Key, keys.KeyFor(own));
            Assert.Equal(KeySource.None, new SquareKeys(Path.Combine(folder, "nothing")).SourceFor(new NagiSettings()));
        }

        [Fact]
        public void TheKeyRowShowsWhereTheKeyComesFromNeverTheKey()
        {
            var source = KeySource.Addon;
            var row = SettingsCatalog.Build(new Palette[0], "", s => source).SelectMany(g => g.Rows).Single(r => r.Label == "SteamGridDB key");
            var settings = new NagiSettings();

            row.Refresh(settings);
            Assert.Equal("Using the SteamGridDB add-on’s key", row.ValueText);
            Assert.False(row.IsChanged);

            source = KeySource.Own;
            settings.SteamGridDbKey = Secret.Protect(Key);
            row.Refresh(settings);
            Assert.Equal("Key added", row.ValueText);
            Assert.True(row.IsChanged);

            row.Write(settings, null);
            Assert.Equal("", settings.SteamGridDbKey);
        }

        [Theory]
        [InlineData("Home")]
        [InlineData("Library")]
        public void SquareTilesWithoutAKeySayOneIsNeeded(string group)
        {
            var row = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == group).Rows.Single(r => r.Label == "Square tiles");
            var plain = row.Description;
            var settings = new NagiSettings { SquareTiles = group == "Home", LibrarySquareTiles = group == "Library" };

            row.Refresh(settings);
            Assert.Equal(SettingsCatalog.SquareTilesNeedAKey, row.Description);

            settings.SteamGridDbKey = Secret.Protect(Key);
            row.Refresh(settings);
            Assert.Equal(plain, row.Description);
        }

        [Fact]
        public void ANonSteamGameNeedsItsExactName()
        {
            const string answer = "{\"success\":true,\"data\":[{\"id\":5021,\"name\":\"Hades\"},{\"id\":5309,\"name\":\"Hades II\"},{\"id\":77,\"name\":\"Hades: Starter\"}]}";

            Assert.Equal(5309, SquareMatch.GameId(answer, "hades ii"));
            Assert.Equal(5021, SquareMatch.GameId(answer, " Hades "));
            Assert.Null(SquareMatch.GameId("{\"success\":true,\"data\":[{\"id\":5021,\"name\":\"Hades\"}]}", "Hades II"));
            Assert.Null(SquareMatch.GameId("{\"success\":true,\"data\":[]}", "Hades"));
            Assert.Null(SquareMatch.GameId("<html>", "Hades"));
            Assert.Null(SquareMatch.GameId(answer, ""));
        }

        [Fact]
        public void TheBestScoredStaticCleanSquareIsPicked()
        {
            const string answer = "{\"success\":true,\"data\":[" +
                "{\"id\":1,\"score\":40,\"width\":1024,\"height\":1024,\"mime\":\"image/webp\",\"nsfw\":false,\"humor\":false,\"epilepsy\":false,\"url\":\"https://cdn2.steamgriddb.com/a.webp\"}," +
                "{\"id\":2,\"score\":30,\"width\":1024,\"height\":1024,\"mime\":\"image/png\",\"nsfw\":false,\"humor\":true,\"epilepsy\":false,\"url\":\"https://cdn2.steamgriddb.com/b.png\"}," +
                "{\"id\":3,\"score\":5,\"width\":512,\"height\":512,\"mime\":\"image/jpeg\",\"nsfw\":false,\"humor\":false,\"epilepsy\":false,\"url\":\"https://cdn2.steamgriddb.com/c.jpg\"}," +
                "{\"id\":4,\"score\":12,\"width\":1024,\"height\":1024,\"mime\":\"image/png\",\"nsfw\":false,\"humor\":false,\"epilepsy\":false,\"url\":\"https://cdn2.steamgriddb.com/d.png\"}" +
                "]}";

            var pick = SquareMatch.Best(answer);

            Assert.Equal("https://cdn2.steamgriddb.com/d.png", pick.Url);
            Assert.Equal("image/png", pick.Mime);
        }

        [Fact]
        public void MarkedTallOrPlainHttpImagesAreLeftOut()
        {
            string Grid(int id, string extra) => "{\"id\":" + id + ",\"score\":" + (10 - id) + ",\"width\":512,\"height\":512,\"mime\":\"image/png\",\"url\":\"https://cdn2.steamgriddb.com/" + id + ".png\"" + extra + "}";
            var answer = "{\"data\":[" + string.Join(",",
                Grid(1, ",\"nsfw\":true"), Grid(2, ",\"epilepsy\":true"), Grid(3, ",\"width\":600,\"height\":900"),
                "{\"id\":4,\"score\":9,\"width\":512,\"height\":512,\"mime\":\"image/png\",\"url\":\"http://cdn2.steamgriddb.com/4.png\"}",
                Grid(5, ",\"width\":256,\"height\":256"), Grid(6, "")) + "]}";

            Assert.Equal("https://cdn2.steamgriddb.com/6.png", SquareMatch.Best(answer).Url);
            Assert.Null(SquareMatch.Best("{\"data\":[]}"));
            Assert.Null(SquareMatch.Best("{\"success\":false,\"errors\":[\"Game not found\"]}"));
        }

        [Fact]
        public void AGameWithNoMatchIsAskedAgainAfterSevenDays()
        {
            var now = new DateTime(2026, 12, 10);

            Assert.True(SquareIndex.IsDue(null, false, now));
            Assert.False(SquareIndex.IsDue(null, true, now));
            Assert.False(SquareIndex.IsDue(new SquareRecord { NoMatch = new DateTime(2026, 12, 4) }, false, now));
            Assert.True(SquareIndex.IsDue(new SquareRecord { NoMatch = new DateTime(2026, 12, 3) }, false, now));
            Assert.True(SquareIndex.IsDue(new SquareRecord { Source = "steam:730" }, false, now));
        }

        [Fact]
        public void TheIndexSurvivesARoundTrip()
        {
            var a = Guid.NewGuid();
            var b = Guid.NewGuid();
            var records = new System.Collections.Generic.Dictionary<Guid, SquareRecord>
            {
                [a] = new SquareRecord { Source = "steam:730" },
                [b] = new SquareRecord { NoMatch = new DateTime(2026, 12, 3) }
            };

            var again = SquareIndex.Parse(SquareIndex.Write(records));

            Assert.Equal("steam:730", again[a].Source);
            Assert.Null(again[a].NoMatch);
            Assert.Equal(new DateTime(2026, 12, 3), again[b].NoMatch);
            Assert.Empty(SquareIndex.Parse("garbage"));
            Assert.Empty(SquareIndex.Parse("{\"not-a-guid\":{\"source\":\"x\"}}"));
        }

        [Fact]
        public void TiesKeepSteamGridDbsOrder()
        {
            const string answer = "{\"data\":[" +
                "{\"upvotes\":3,\"downvotes\":1,\"width\":512,\"height\":512,\"mime\":\"image/jpeg\",\"url\":\"https://cdn2.steamgriddb.com/first.jpg\"}," +
                "{\"upvotes\":2,\"downvotes\":0,\"width\":512,\"height\":512,\"mime\":\"image/jpeg\",\"url\":\"https://cdn2.steamgriddb.com/second.jpg\"}]}";

            Assert.Equal("https://cdn2.steamgriddb.com/first.jpg", SquareMatch.Best(answer).Url);
        }
    }
}
