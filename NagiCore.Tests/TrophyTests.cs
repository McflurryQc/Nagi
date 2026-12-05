using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;

namespace Nagi.Core.Tests
{
    public enum FakeTier { Common, Uncommon, Rare, UltraRare }

    public class FakeItem
    {
        public string DisplayName { get; set; }
        public string Description { get; set; } = "";
        public bool Unlocked { get; set; }
        public bool Hidden { get; set; }
        public string TrophyType { get; set; }
        public FakeTier Rarity { get; set; }
        public int DefaultOrderIndex { get; set; }
        public DateTime? UnlockTimeUtc { get; set; }
        public int? ProgressNum { get; set; }
        public int? ProgressDenom { get; set; }
        public double? GlobalPercentUnlocked { get; set; }
        public string UnlockedIconPath { get; set; }
    }

    public class FakeGameData
    {
        public Guid PlayniteGameId { get; set; }
        public string GameName { get; set; }
        public List<FakeItem> Achievements { get; set; } = new List<FakeItem>();
    }

    public class AllGamesService
    {
        public List<FakeGameData> Games { get; } = new List<FakeGameData>();

        public List<FakeGameData> GetAllVisibleGameAchievementDataForTheme() => Games;

        public FakeGameData GetVisibleGameAchievementData(Guid id) => Games.FirstOrDefault(g => g.PlayniteGameId == id);
    }

    public class GameIdsService
    {
        public List<FakeGameData> Games { get; } = new List<FakeGameData>();

        public List<string> GetCachedGameIds() => Games.Select(g => g.PlayniteGameId.ToString()).Concat(new[] { "broken" }).ToList();

        public FakeGameData GetVisibleGameAchievementData(string id)
        {
            if (id == "broken") throw new InvalidOperationException("no data");
            return Games.FirstOrDefault(g => g.PlayniteGameId.ToString() == id);
        }
    }

    public class NoReadService
    {
        public int Version => 5;
    }

    [Collection("Words")]
    public class TrophyTests : IDisposable
    {
        private static readonly Guid Hades = new Guid("11111111-1111-1111-1111-111111111111");
        private static readonly Guid Celeste = new Guid("22222222-2222-2222-2222-222222222222");

        public void Dispose() => Words.Use("en");

        private static FakeGameData Game(Guid id, string name, int unlocked, int locked) => new FakeGameData
        {
            PlayniteGameId = id,
            GameName = name,
            Achievements = Enumerable.Range(0, unlocked + locked).Select(i => new FakeItem
            {
                DisplayName = name + " " + i,
                Unlocked = i < unlocked,
                DefaultOrderIndex = i,
                GlobalPercentUnlocked = 10 + i,
                UnlockTimeUtc = i < unlocked ? new DateTime(2026, 12, 1, 12, 0, 0).AddHours(i) : (DateTime?)null,
            }).ToList(),
        };

        private static TrophyStore Store(object service) =>
            new TrophyStore(() => new TrophySource(service, null, exists: path => false), action => action());

        private static void WaitForRead(TrophyStore store)
        {
            var clock = Stopwatch.StartNew();
            while (!store.HasRead && clock.ElapsedMilliseconds < 5000) Thread.Sleep(10);
            Assert.True(store.HasRead);
        }

        [Fact]
        public void TheSourcesOwnGradeComesFirst()
        {
            Assert.Equal(TrophyGrade.Platinum, new Trophy { SourceGrade = "Platinum", Rarity = 80 }.Grade);
            Assert.Equal(TrophyGrade.Bronze, new Trophy { SourceGrade = " bronze ", Rarity = 1 }.Grade);
        }

        [Fact]
        public void RarityGivesTheGradeWithoutOne()
        {
            Assert.Equal(TrophyGrade.Gold, new Trophy { Rarity = 3.2 }.Grade);
            Assert.Equal(TrophyGrade.Silver, new Trophy { Rarity = 5 }.Grade);
            Assert.Equal(TrophyGrade.Silver, new Trophy { Rarity = 24.9 }.Grade);
            Assert.Equal(TrophyGrade.Bronze, new Trophy { Rarity = 25 }.Grade);
        }

        [Fact]
        public void TheTierGivesTheGradeWithoutRarity()
        {
            Assert.Equal(TrophyGrade.Gold, new Trophy { Tier = "UltraRare" }.Grade);
            Assert.Equal(TrophyGrade.Silver, new Trophy { Tier = "Rare" }.Grade);
            Assert.Equal(TrophyGrade.Silver, new Trophy { Tier = "Uncommon" }.Grade);
            Assert.Equal(TrophyGrade.Bronze, new Trophy { Tier = "Common" }.Grade);
            Assert.Equal(TrophyGrade.Bronze, new Trophy().Grade);
        }

        [Fact]
        public void AGameEarnsOnePlatinum()
        {
            var complete = new TrophySet(Hades, "Hades", new[] { new Trophy { Unlocked = true }, new Trophy { Unlocked = true } });
            var withSourcePlatinum = new TrophySet(Celeste, "Celeste", new[] { new Trophy { Unlocked = true, SourceGrade = "Platinum" }, new Trophy() });
            var partial = new TrophySet(Celeste, "Celeste", new[] { new Trophy { Unlocked = true }, new Trophy() });
            var empty = new TrophySet(Celeste, "Celeste", new Trophy[0]);

            Assert.True(complete.Platinum);
            Assert.True(withSourcePlatinum.Platinum);
            Assert.False(partial.Platinum);
            Assert.False(empty.Platinum);
        }

        [Fact]
        public void TheRarityLineReadsTierAndShare()
        {
            Words.Use("en");
            Assert.Equal("Ultra rare · 3.2%", TrophyGrades.RarityLine(new Trophy { Tier = "UltraRare", Rarity = 3.2 }));
            Assert.Equal("0.4%", TrophyGrades.RarityLine(new Trophy { Rarity = 0.43 }));
            Assert.Equal("Common · 48%", TrophyGrades.RarityLine(new Trophy { Tier = "Common", Rarity = 47.6 }));
            Assert.Equal("Rare", TrophyGrades.RarityLine(new Trophy { Tier = "Rare" }));
            Assert.Equal("", TrophyGrades.RarityLine(new Trophy()));

            Words.Use("fr");
            Assert.EndsWith("3,2\u00a0%", TrophyGrades.RarityLine(new Trophy { Tier = "UltraRare", Rarity = 3.2 }));
        }

        [Fact]
        public void IconPathsLoseTheAddonsPrefixesAndNeedAFile()
        {
            var folder = @"C:\Addon";
            Func<string, bool> exists = path => path == @"C:\Addon\icons\a.png" || path == @"D:\b.png";

            Assert.Equal(@"C:\Addon\icons\a.png", TrophyIcons.Clean(@"cachebust|123|gray:icons\a.png", folder, exists));
            Assert.Equal(@"D:\b.png", TrophyIcons.Clean(@"gray:D:\b.png", folder, exists));
            Assert.Null(TrophyIcons.Clean("https://cdn.example/a.png", folder, exists));
            Assert.Null(TrophyIcons.Clean(@"icons\missing.png", folder, exists));
            Assert.Null(TrophyIcons.Clean("", folder, exists));
            Assert.Null(TrophyIcons.Clean("cachebust|no-end", folder, exists));
        }

        [Fact]
        public void TheAddonsFieldsBecomeTrophies()
        {
            var data = new FakeGameData { PlayniteGameId = Hades, GameName = "Hades" };
            data.Achievements.Add(new FakeItem
            {
                DisplayName = "Escaped",
                Description = "Leave the Underworld",
                Unlocked = true,
                Hidden = true,
                TrophyType = "Gold",
                Rarity = FakeTier.UltraRare,
                DefaultOrderIndex = 4,
                UnlockTimeUtc = new DateTime(2026, 5, 12, 20, 0, 0),
                GlobalPercentUnlocked = 3.2,
                ProgressNum = 1,
                ProgressDenom = 1,
            });
            var service = new AllGamesService();
            service.Games.Add(data);

            var set = new TrophySource(service, null, exists: path => false).ReadGame(Hades);
            var trophy = set.Trophies.Single();

            Assert.Equal("Hades", set.Name);
            Assert.Equal("Escaped", trophy.Name);
            Assert.Equal("Leave the Underworld", trophy.Description);
            Assert.True(trophy.Unlocked);
            Assert.True(trophy.Hidden);
            Assert.Equal(TrophyGrade.Gold, trophy.Grade);
            Assert.Equal("UltraRare", trophy.Tier);
            Assert.Equal(4, trophy.Order);
            Assert.Equal(3.2, trophy.Rarity);
            Assert.Equal(DateTimeKind.Utc, trophy.UnlockedAt.Value.Kind);
            Assert.Equal(1, trophy.ProgressOf);
        }

        [Fact]
        public void EveryGameIsReadThroughTheThemeRead()
        {
            var service = new AllGamesService();
            service.Games.Add(Game(Hades, "Hades", 3, 2));
            service.Games.Add(Game(Celeste, "Celeste", 0, 4));
            service.Games.Add(new FakeGameData { PlayniteGameId = Guid.NewGuid(), GameName = "No trophies" });
            var store = Store(service);

            store.Refresh();
            WaitForRead(store);

            Assert.Equal(TrophyAvailability.Ready, store.Availability);
            Assert.Equal(new[] { "Hades", "Celeste" }, store.All.Select(s => s.Name));
        }

        [Fact]
        public void EveryGameIsReadByIdWhenTheThemeReadIsGone()
        {
            var service = new GameIdsService();
            service.Games.Add(Game(Hades, "Hades", 3, 2));
            service.Games.Add(Game(Celeste, "Celeste", 1, 1));
            var store = Store(service);

            store.Refresh();
            WaitForRead(store);

            Assert.Equal(new[] { "Hades", "Celeste" }, store.All.Select(s => s.Name));
        }

        [Fact]
        public void AMissingOrUnknownAddonReadsNothing()
        {
            var missing = new TrophyStore(() => null, action => action());
            var unknown = Store(new NoReadService());

            missing.Refresh();
            unknown.Refresh();

            Assert.Equal(TrophyAvailability.Missing, missing.Availability);
            Assert.Equal(TrophyAvailability.Unsupported, unknown.Availability);
            Assert.Null(missing.For(Hades));
            Assert.Null(unknown.For(Hades));
            Assert.False(missing.Reading);
        }

        [Fact]
        public void AGameReadNowJoinsTheLastRead()
        {
            var service = new AllGamesService();
            service.Games.Add(Game(Hades, "Hades", 1, 4));
            var store = Store(service);
            store.Refresh();
            WaitForRead(store);

            service.Games[0] = Game(Hades, "Hades", 3, 2);
            Assert.Equal(1, store.For(Hades).Unlocked);
            Assert.Equal(3, store.Read(Hades).Unlocked);
            Assert.Equal(3, store.For(Hades).Unlocked);
            Assert.Equal(3, store.All.Single().Unlocked);
        }

        [Fact]
        public void ACountFromASetMatchesTheGamesCount()
        {
            var set = new TrophySet(Hades, "Hades", Enumerable.Range(0, 49).Select(i => new Trophy { Unlocked = i < 38 }));

            Assert.Equal("38 / 49", set.Count.Text);
            Assert.Equal(38.0 / 49, set.Count.Fraction, 6);
            Assert.Equal(77, set.Share);
        }
    }
}
