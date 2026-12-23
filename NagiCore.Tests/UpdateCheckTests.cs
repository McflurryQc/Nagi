using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class UpdateCheckTests : IDisposable
    {
        private const string Theme = "Nagi_1a652947-0ebe-4c0d-b161-cded20bbdee6";
        private static readonly string CoreSum = new string('a', 64);
        private static readonly string ThemeSum = new string('b', 64);
        private readonly string folder = Path.Combine(Path.GetTempPath(), "NagiUpdateTests", Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        private static string Asset(string name, string tag, string digest) =>
            "{\"name\":\"" + name + "\",\"browser_download_url\":\"https://github.com/McflurryQc/Nagi/releases/download/" + tag + "/" + name + "\"" +
            (digest == null ? "" : ",\"digest\":\"" + digest + "\"") + "}";

        private static string Json(string tag = "v1.1.0", string body = "Notes", bool draft = false, bool prerelease = false, string assets = null) =>
            "{\"tag_name\":\"" + tag + "\",\"html_url\":\"https://github.com/McflurryQc/Nagi/releases/tag/" + tag + "\",\"draft\":" +
            (draft ? "true" : "false") + ",\"prerelease\":" + (prerelease ? "true" : "false") + ",\"body\":\"" + body + "\",\"assets\":[" +
            (assets ?? Asset("NagiCore_1.1.0.pext", tag, "sha256:" + CoreSum) + "," + Asset("Nagi_1.1.0.pthm", tag, "sha256:" + ThemeSum)) + "]}";

        [Theory]
        [InlineData("1.0.0", true)]
        [InlineData("1.0.9", true)]
        [InlineData("1.1.0", false)]
        [InlineData("1.2.0", false)]
        public void OnlyAHigherVersionIsAnUpdate(string installed, bool newer)
        {
            var release = UpdateCheck.Parse(Json());
            Assert.Equal(new Version(1, 1, 0), release.Version);
            Assert.Equal(newer, UpdateCheck.IsNewer(release, new Version(installed + ".0")));
        }

        [Theory]
        [InlineData("1.1.0")]
        [InlineData("v1.1")]
        [InlineData("nightly")]
        [InlineData("v1.1.0-beta")]
        [InlineData("")]
        public void TagsThatAreNotPlainVersionsAreIgnored(string tag)
        {
            if (tag == "1.1.0") Assert.NotNull(UpdateCheck.Parse(Json(tag)));
            else Assert.Null(UpdateCheck.Parse(Json(tag)));
        }

        [Fact]
        public void DraftsPreReleasesAndUnreadableAnswersAreNoRelease()
        {
            Assert.Null(UpdateCheck.Parse(Json(draft: true)));
            Assert.Null(UpdateCheck.Parse(Json(prerelease: true)));
            Assert.Null(UpdateCheck.Parse("{\"message\":\"API rate limit exceeded\"}"));
            Assert.Null(UpdateCheck.Parse("<html>"));
            Assert.Null(UpdateCheck.Parse(""));
        }

        [Fact]
        public void BothPackagesComeFromNagisReleaseWithTheirChecksums()
        {
            var packages = UpdateCheck.Packages(UpdateCheck.Parse(Json()), Theme);

            Assert.Equal(new[] { UpdatePackageKind.Core, UpdatePackageKind.Theme }, packages.Select(p => p.Kind));
            Assert.Equal(UpdateCheck.CoreId, packages[0].Id);
            Assert.Equal(Theme, packages[1].Id);
            Assert.Equal(CoreSum, packages[0].Asset.Sha256);
            Assert.Equal("https://github.com/McflurryQc/Nagi/releases/download/v1.1.0/Nagi_1.1.0.pthm", packages[1].Asset.Url);
        }

        [Fact]
        public void AMissingPackageAForeignAddressOrAMissingChecksumGivesNoPackages()
        {
            var core = Asset("NagiCore_1.1.0.pext", "v1.1.0", "sha256:" + CoreSum);
            var theme = Asset("Nagi_1.1.0.pthm", "v1.1.0", "sha256:" + ThemeSum);
            var foreign = "{\"name\":\"Nagi_1.1.0.pthm\",\"browser_download_url\":\"https://example.com/Nagi_1.1.0.pthm\",\"digest\":\"sha256:" + ThemeSum + "\"}";

            Assert.Null(UpdateCheck.Packages(UpdateCheck.Parse(Json(assets: core)), Theme));
            Assert.Null(UpdateCheck.Packages(UpdateCheck.Parse(Json(assets: core + "," + foreign)), Theme));
            Assert.Null(UpdateCheck.Packages(UpdateCheck.Parse(Json(assets: core + "," + Asset("Nagi_1.1.0.pthm", "v1.1.0", null))), Theme));
            Assert.Null(UpdateCheck.Packages(UpdateCheck.Parse(Json(assets: core + "," + Asset("Nagi_1.1.0.pthm", "v1.1.0", "md5:abc"))), Theme));
            Assert.Null(UpdateCheck.Packages(UpdateCheck.Parse(Json(assets: core + "," + Asset("Nagi_1.0.0.pthm", "v1.1.0", "sha256:" + ThemeSum))), Theme));
            Assert.NotNull(UpdateCheck.Packages(UpdateCheck.Parse(Json(assets: core + "," + theme)), Theme));
        }

        [Fact]
        public void AFileMatchesOnlyItsOwnChecksum()
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "package.pext");
            File.WriteAllText(file, "Nagi", new UTF8Encoding(false));
            const string sum = "c305615bfb135c3d055eef1e5a7fdfdbe73d8df91b87833a81dc0b9a672b34d0";

            Assert.Equal(sum, UpdateCheck.Sha256Of(new MemoryStream(Encoding.UTF8.GetBytes("Nagi"))));
            Assert.True(UpdateCheck.Matches(file, sum));
            Assert.True(UpdateCheck.Matches(file, sum.ToUpperInvariant()));
            Assert.False(UpdateCheck.Matches(file, new string('0', 64)));
            Assert.False(UpdateCheck.Matches(file, null));
            Assert.False(UpdateCheck.Matches(Path.Combine(folder, "missing.pext"), sum));
        }

        [Fact]
        public void ReleaseNotesAreShownAsPlainText()
        {
            var notes = UpdateCheck.PlainNotes("## What’s new\r\n\r\n- **Home.** See [the guide](https://example.com) and `code`.\r\n\r\n\r\n<!-- hidden -->*Quiet* end");

            Assert.Equal("What’s new\n\n• Home. See the guide and code.\n\nQuiet end", notes);
            Assert.Equal("From the couch.\n\nIncluded\n\n• Home", UpdateCheck.PlainNotes("From the couch.\r\n\r\n## Included\r\n\r\n- Home"));
            Assert.Equal("", UpdateCheck.PlainNotes(null));
            Assert.Equal("", UpdateCheck.PlainNotes("  "));
        }

        [Fact]
        public void LongNotesAreCutAtAWord()
        {
            var notes = UpdateCheck.PlainNotes(string.Join(" ", Enumerable.Repeat("calm", 400)), 100);

            Assert.True(notes.Length <= 101);
            Assert.EndsWith("calm…", notes);
            Assert.Equal("One sentence…", UpdateCheck.PlainNotes("One sentence. Two sentences follow here", 14));
        }

        [Fact]
        public void AFullReleaseBodyIsShownWhole()
        {
            var body = string.Join("\r\n", Enumerable.Repeat("- Text stays readable on the launch screen and in the profile switcher.", 50));

            var notes = UpdateCheck.PlainNotes(body);

            Assert.True(notes.Length > 3000);
            Assert.EndsWith("profile switcher.", notes);
        }

        [Fact]
        public void TheCheckRunsOnceADayAndSurvivesARestart()
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "update-check.json");
            var now = new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);
            var state = new UpdateCheckState(path);
            Assert.True(state.IsDue(now));

            state.Checked(now);
            var again = new UpdateCheckState(path);
            Assert.False(again.IsDue(now.AddHours(3)));
            Assert.True(again.IsDue(now.AddHours(24)));
            Assert.True(again.IsDue(now.AddDays(-1)));
        }

        [Fact]
        public void EachVersionIsOfferedAutomaticallyOnce()
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "update-check.json");
            var state = new UpdateCheckState(path);
            Assert.True(state.ShouldTell(new Version(1, 1, 0)));

            state.Tell(new Version(1, 1, 0));
            var again = new UpdateCheckState(path);
            Assert.False(again.ShouldTell(new Version(1, 1, 0)));
            Assert.True(again.ShouldTell(new Version(1, 2, 0)));
        }

        [Fact]
        public void AnUnreadableStateFileStartsAfresh()
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "update-check.json");
            File.WriteAllText(path, "not json");

            var state = new UpdateCheckState(path);
            Assert.Null(state.LastChecked);
            Assert.True(state.ShouldTell(new Version(1, 0, 1)));
        }

        [Fact]
        public void NothingIsScheduledUnlessPlayniteAcceptsBothPackages()
        {
            var packages = UpdateCheck.Packages(UpdateCheck.Parse(Json()), Theme);
            var files = packages.Reverse().Select(p => new KeyValuePair<UpdatePackage, string>(p, p.Asset.Name)).ToList();

            var refusing = new FakeInstaller { Refuse = "Nagi_1.1.0.pthm" };
            Assert.Throws<InvalidOperationException>(() => UpdateInstall.Schedule(refusing, files));
            Assert.Empty(refusing.Scheduled);

            var accepting = new FakeInstaller();
            UpdateInstall.Schedule(accepting, files);
            Assert.Equal(new[] { "NagiCore_1.1.0.pext", "Nagi_1.1.0.pthm" }, accepting.Scheduled);
        }

        private sealed class FakeInstaller : IPackageInstaller
        {
            public string Refuse { get; set; }
            public List<string> Scheduled { get; } = new List<string>();

            public void Check(UpdatePackage package, string file)
            {
                if (file == Refuse) throw new InvalidOperationException("refused");
            }

            public void Schedule(string file) => Scheduled.Add(file);
        }
    }
}
