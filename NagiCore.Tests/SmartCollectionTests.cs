using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class SmartCollectionTests
    {
        private static readonly DateTime Today = new DateTime(2026, 12, 27);

        [Fact]
        public void DefinitionsRoundTripWithoutComputedMembers()
        {
            var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(folder);
            try
            {
                var store = new ProfileStore(folder);
                var owner = store.Add("Tester", AvatarChoice.Color(0), Today);
                store.SignedInId = owner.Id;
                var list = new GameCollection { Id = Guid.NewGuid(), Name = "Again", Smart = SmartDefinition.Template(1) };
                var status = Guid.NewGuid();
                list.Definition.Rules[0].Mapping.Add(status);
                list.Matches.Add(Guid.NewGuid());
                owner.Personal.Lists.Add(list);
                owner.Personal.Lists.Add(new GameCollection { Id = Guid.NewGuid(), Name = "Custom" });
                owner.Personal.Lists.Add(new GameCollection { Id = Guid.NewGuid(), Name = "Future", Smart = new { Version = 99 } });
                Assert.True(store.Save());
                Assert.Equal(ProfilesLoad.Loaded, store.Load(Today));
                var data = store.SignedIn.Personal;
                var copy = data.Lists[0].Copy();
                Assert.Equal(status, Assert.Single(copy.Definition.Rules[0].Mapping));
                copy.Definition.Rules.Clear();
                Assert.Equal(2, data.Lists[0].Definition.Rules.Count);
                Assert.Empty(data.Members(list.Id));
                Assert.False(data.Valid("again", Guid.Empty));
                Assert.Null(data.Lists[1].Smart);
                Assert.NotNull(data.Lists[2].Smart);
                Assert.Null(data.Lists[2].Definition);
                File.Delete(store.FilePath);
                Directory.CreateDirectory(store.FilePath);
                Assert.False(PersonalGames.Edit(store, store.SignedIn, d => d.Lists.Clear()));
                Assert.Same(data, store.SignedIn.Personal);
            }
            finally { Directory.Delete(folder, true); }
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(1, false)]
        [InlineData(2, true)]
        [InlineData(3, true)]
        [InlineData(4, true)]
        [InlineData(5, false)]
        public void TemplatesExcludeHiddenAndDeduplicate(int template, bool expected)
        {
            var game = new SmartGame(new Game("A")) { Installed = true, Added = Today.AddDays(-29), Seconds = 17999, Unlocked = 4, Total = 5 };
            var d = SmartDefinition.Template(template);
            Assert.Equal(expected ? 1 : 0, d.Evaluate(new[] { game, game }, Today).Count);
            game.Hidden = true;
            Assert.Empty(d.Evaluate(new[] { game }, Today));
        }

        [Fact]
        public void UnknownFieldsFailIndependentlyAndCutoffsAreExact()
        {
            var g = new SmartGame(new Game("A"));
            var d = SmartDefinition.Template(1);
            var status = Guid.NewGuid();
            d.Rules[0].Mapping.Add(status);
            g.Played = true;
            g.Last = Today.AddDays(-90);
            Assert.Empty(d.Evaluate(new[] { g }, Today));
            g.Status = Guid.NewGuid();
            Assert.Single(d.Evaluate(new[] { g }, Today));
            g.Last = Today.AddDays(-89);
            Assert.Empty(d.Evaluate(new[] { g }, Today));
            d.Any = true;
            Assert.Single(d.Evaluate(new[] { g }, Today));
            g.Status = status;
            Assert.Empty(d.Evaluate(new[] { g }, Today));
            var story = SmartDefinition.Template(2).Rules[1];
            Assert.False(story.Matches(g, Today));
            g.Seconds = 18000;
            Assert.False(story.Matches(g, Today));
            g.Total = 1000;
            foreach (var n in new[] { 799, 800, 999, 1000 })
            {
                g.Unlocked = n;
                Assert.Equal(n >= 800 && n < 1000, SmartDefinition.Template(3).Rules[0].Matches(g, Today));
            }
            g.Added = Today.AddDays(-30);
            Assert.False(SmartDefinition.Template(4).Rules[0].Matches(g, Today));
        }

        [Fact]
        public void RenamedMetadataKeepsItsIdentityAndDeletedMappingsCannotBroadenMembership()
        {
            var snapshot = new SmartSnapshot { Today = Today };
            var status = Guid.NewGuid();
            var feature = Guid.NewGuid();
            snapshot.Statuses[status] = "Finished";
            snapshot.Features[feature] = "Local";
            var game = new SmartGame(new Game("A")) { Status = status, Features = new[] { feature } };
            snapshot.Games.Add(game.Id, game);
            var d = SmartDefinition.Template(5);
            d.Rules[0].Mapping.Add(feature);
            d.Rules.Add(new SmartRule { Field = SmartField.Completion, Option = 1, Mapping = new List<Guid> { status } });
            Assert.Single(snapshot.Evaluate(d));
            snapshot.Statuses[status] = "Custom";
            Assert.Contains("Custom", SmartLabels.Facts(snapshot, d, game));
            snapshot.Features.Clear();
            Assert.Empty(snapshot.Evaluate(d));
            d.Any = true;
            Assert.Single(snapshot.Evaluate(d));
            snapshot.Statuses.Clear();
            Assert.Empty(snapshot.Evaluate(d));
            Assert.Single(d.Rules[0].Mapping);
        }

        [Theory]
        [InlineData(14, false)]
        [InlineData(15, true)]
        [InlineData(-1, true)]
        public void OptionalRefreshIsBoundedAndAlsoRunsAtMidnight(int minutes, bool due)
        {
            Assert.Equal(due, SmartLibrary.Expired(Today.AddMinutes(minutes), Today));
            Assert.True(SmartLibrary.Expired(Today, Today.AddSeconds(-1)));
        }

        [Fact]
        public void LibraryIntersectionLeavesHomeSortIntact()
        {
            var data = new PersonalGames();
            var d = SmartDefinition.Template(0);
            var a = new SmartGame(new Game("Same")) { Installed = true, Seconds = 300 };
            var b = new SmartGame(new Game("Same")) { Installed = true, Seconds = 0 };
            var games = new[] { a, b };
            Assert.Equal(d.Evaluate(games, Today), d.Evaluate(games.Reverse(), Today));
            d.Sort = SmartSort.Story;
            var list = new GameCollection { Id = Guid.NewGuid(), Smart = d, Matches = d.Evaluate(games, Today) };
            data.Lists.Add(list);
            Assert.Equal(new[] { a.Id, b.Id }, data.Members(list.Id));
            var view = new[] { new { Id = a.Id }, new { Id = b.Id } };
            var visible = PersonalGames.Restrict(new HashSet<Guid>(list.Matches), item => item == view[1]);
            Assert.Single(view, item => visible(item));
            Assert.Equal(a.Id, data.Members(list.Id)[0]);
            b.Played = true;
            Assert.Equal(a.Id, Assert.Single(d.Evaluate(games, Today)));
        }

        [Fact]
        public void StaleRefreshesCannotPublishAfterAnEditSwitchMidnightOrShutdown()
        {
            var data = new PersonalGames();
            var token = System.Threading.CancellationToken.None;
            Assert.True(SmartLibrary.CanPublish(data, data, Today, Today, false, token));
            Assert.False(SmartLibrary.CanPublish(data, data, Today, Today, true, token));
            Assert.False(SmartLibrary.CanPublish(data, new PersonalGames(), Today, Today, false, token));
            Assert.False(SmartLibrary.CanPublish(data, data, Today, Today.AddDays(1), false, token));
            Assert.False(SmartLibrary.CanPublish(data, data, Today, Today, false, new System.Threading.CancellationToken(true)));
        }

        [Fact]
        public void MissingSourcesAreExplainedAndAllRuleChoicesAreLocalized()
        {
            var snapshot = new SmartSnapshot { Today = Today };
            var template = SmartDefinition.Template(2);
            Assert.Contains("HowLongToBeat", SmartLabels.Problem(snapshot, template));
            Assert.NotNull(SmartLabels.Problem(snapshot, SmartDefinition.Template(3)));
            Assert.NotNull(SmartLabels.Problem(snapshot, SmartDefinition.Template(6)));
            Assert.Null(SmartLabels.Problem(snapshot, SmartDefinition.Template(0)));
            foreach (var key in SmartLabels.Fields.Concat(SmartLabels.Sorts).Concat(SmartLabels.Templates))
                Assert.Equal(7, Words.InEveryLanguage(key).Count());
            foreach (SmartField field in Enum.GetValues(typeof(SmartField)))
            {
                var rule = new SmartRule { Field = field };
                for (int i = 0; i < rule.Choices; i++)
                {
                    rule.Option = i;
                    Assert.DoesNotContain("NagiCoreText", SmartLabels.Value(rule));
                }
            }
        }

        [Fact]
        public void OptionalDataCanAppearAfterAnUnavailableRead()
        {
            var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            var id = Guid.NewGuid();
            var path = Path.Combine(folder, "HowLongToBeat", id + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            try
            {
                Assert.Null(new HltbReader(folder).Read(id));
                File.WriteAllText(path, "broken");
                Assert.Null(new HltbReader(folder).Read(id));
                File.WriteAllText(path, @"{""Items"":[{""Name"":""A"",""GameHltbData"":{""GameType"":0,""MainStoryClassic"":3600}}],""GameExist"":true}");
                Assert.Equal(3600, new HltbReader(folder).Read(id).MainStory);
            }
            finally { Directory.Delete(folder, true); }
        }
    }
}
