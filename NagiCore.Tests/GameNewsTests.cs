using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class GameNewsTests
    {
        private const string Answer = @"{""appnews"":{""appid"":1172470,""newsitems"":[
            {""gid"":""1"",""title"":""Season 23 &amp; more"",""url"":""https://steamstore-a.akamaihd.net/news/externalpost/steam_community_announcements/1"",
             ""contents"":""[img]{STEAM_CLAN_IMAGE}/1/banner.png[/img]\n[h2]What's new[/h2]\nA new map.\n[list][*]Faster queues[*]New skins[/list]"",
             ""feedname"":""steam_community_announcements"",""date"":1734480000,""tags"":[""patchnotes""]},
            {""gid"":""2"",""title"":""Press review"",""url"":""https://example.com/review"",""contents"":""An article"",
             ""feedname"":""pcgamer"",""date"":1734490000},
            {""gid"":""3"",""title"":""Community spotlight"",""url"":""https://steamstore-a.akamaihd.net/news/externalpost/steam_community_announcements/3"",
             ""contents"":""Thanks for playing!"",""feedname"":""steam_community_announcements"",""date"":1734300000}
        ]}}";

        [Fact]
        public void OnlyTheDevelopersPostsAreKeptNewestFirst()
        {
            var posts = NewsClient.Parse(Answer);

            Assert.Equal(new[] { "Season 23 & more", "Community spotlight" }, posts.Select(p => p.Title));
            Assert.Equal(NewsKind.PatchNotes, posts[0].Kind);
            Assert.Equal(NewsKind.News, posts[1].Kind);
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1734480000).LocalDateTime, posts[0].Date);
        }

        [Fact]
        public void APostsPictureIsItsFirstPictureOrTheHeaderArt()
        {
            const string header = "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/1172470/abc/header.jpg?t=1";
            var posts = NewsClient.Parse(Answer, header);

            Assert.Equal("https://clan.akamai.steamstatic.com/images//1/banner.png", posts[0].PictureUrl);
            Assert.Equal(header, posts[1].PictureUrl);
            Assert.Null(NewsClient.Parse(Answer)[1].PictureUrl);
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("{}")]
        [InlineData(@"{""appnews"":{""newsitems"":""nope""}}")]
        [InlineData(@"{""appnews"":{""newsitems"":[null]}}")]
        [InlineData(@"{""appnews"":{""newsitems"":[{""feedname"":""steam_community_announcements"",""title"":""Post"",""date"":999999999999}]}}")]
        public void AnUnusableAnswerIsNotAnEmptyFeed(string json)
        {
            Assert.Null(NewsClient.Parse(json));
        }

        [Theory]
        [InlineData(@"{""appnews"":{""newsitems"":[]}}")]
        [InlineData(@"{""appnews"":{""newsitems"":[{""feedname"":""pcgamer""}]}}")]
        public void AFeedWithoutOfficialPostsCanBeSavedAsEmpty(string json) =>
            Assert.Empty(NewsClient.Parse(json));

        [Fact]
        public void MarkupBecomesHeadingsParagraphsItemsAndPictures()
        {
            var blocks = NewsText.Blocks("[img]https://x.test/a.png[/img]\n[h2]What's [b]new[/b][/h2]\nA [url=https://x.test]new map[/url].\n\n[list][*]Faster queues\n[*]New skins[/list]Thanks!");

            Assert.Equal(new[] { NewsBlockKind.Picture, NewsBlockKind.Heading, NewsBlockKind.Paragraph, NewsBlockKind.Item, NewsBlockKind.Item, NewsBlockKind.Paragraph },
                blocks.Select(b => b.Kind));
            Assert.Equal("https://x.test/a.png", blocks[0].PictureUrl);
            Assert.Equal("What's new", blocks[1].Text);
            Assert.Equal("A new map.", blocks[2].Text);
            Assert.Equal("Faster queues", blocks[3].Text);
            Assert.Equal("New skins", blocks[4].Text);
            Assert.Equal("Thanks!", blocks[5].Text);
        }

        [Fact]
        public void NewerPictureTagsAndVideosAreRead()
        {
            var blocks = NewsText.Blocks("[img src=\"{STEAM_CLAN_IMAGE}/9/a.jpg\"][/img][previewyoutube=dQw4w9WgXcQ;full][/previewyoutube][video mp4=\"x.mp4\" poster=\"https://x.test/p.jpg\"][/video]");

            Assert.Equal(new[] { NewsBlockKind.Picture, NewsBlockKind.Video, NewsBlockKind.Video }, blocks.Select(b => b.Kind));
            Assert.Equal("https://clan.akamai.steamstatic.com/images//9/a.jpg", blocks[0].PictureUrl);
            Assert.Equal("https://img.youtube.com/vi/dQw4w9WgXcQ/hqdefault.jpg", blocks[1].PictureUrl);
            Assert.Equal("https://x.test/p.jpg", blocks[2].PictureUrl);
        }

        [Fact]
        public void QuotedVideosAndRetiredPictureHostsStillLoad()
        {
            var blocks = NewsText.Blocks("[previewyoutube=\"c5oHb1s-aiQ;full\"][/previewyoutube]"
                + "[img]http://cdn.edgecast.steamstatic.com/steamcommunity/public/images/clans/27062031/94da.jpg[/img]"
                + "[img]https://steamcdn-a.akamaihd.net/steamcommunity/public/images/clans/27062031/7966.gif[/img]");

            Assert.Equal(new[]
            {
                "https://img.youtube.com/vi/c5oHb1s-aiQ/hqdefault.jpg",
                "https://clan.akamai.steamstatic.com/images/27062031/94da.jpg",
                "https://clan.akamai.steamstatic.com/images/27062031/7966.gif"
            }, blocks.Select(b => b.PictureUrl));
        }

        [Fact]
        public void EveryPostKeepsTheHeaderArtToFallBackOn()
        {
            const string header = "https://x.test/header.jpg";
            var posts = NewsClient.Parse(Answer, header);

            Assert.All(posts, p => Assert.Equal(header, p.HeaderUrl));
        }

        [Fact]
        public void TablesReadAsOneLinePerRow()
        {
            var blocks = NewsText.Blocks("[table][tr][th]Mode[/th][th]Players[/th][/tr][tr][td]Duo[/td][td]2[/td][/tr][/table]");

            Assert.Equal(new[] { "Mode · Players", "Duo · 2" }, blocks.Select(b => b.Text));
        }

        [Fact]
        public void ANestedListReadsAsItemsThenTheTextAfterIt()
        {
            var blocks = NewsText.Blocks("[list][*]Combat[list][*]Parry window[*]Dodge[/list][*]Audio[/list]Done.");

            Assert.Equal(new[] { "Combat", "Parry window", "Dodge", "Audio", "Done." }, blocks.Select(b => b.Text));
            Assert.Equal(NewsBlockKind.Item, blocks[3].Kind);
            Assert.Equal(NewsBlockKind.Paragraph, blocks[4].Kind);
        }

        [Fact]
        public void UnknownTagsKeepTheirTextAndBadPicturesAreDropped()
        {
            var blocks = NewsText.Blocks("[spoiler]Hidden [i]words[/i][/spoiler] &amp; more[img]not a link[/img]");

            Assert.Single(blocks);
            Assert.Equal("Hidden words & more", blocks[0].Text);
        }

        [Fact]
        public void TheSummaryJoinsTheTextAndStopsAtItsLength()
        {
            var blocks = NewsText.Blocks("[h2]Title[/h2]\nFirst.\n[*]Second\n" + new string('a', 400));
            var summary = NewsText.Summary(blocks);

            Assert.StartsWith("First. Second · aaa", summary);
            Assert.EndsWith("…", summary);
            Assert.True(summary.Length <= 281);
        }

        [Fact]
        public void TheReaderLeavesOutThePictureShownAtItsTop()
        {
            var post = NewsClient.Parse(Answer)[0];

            Assert.DoesNotContain(NewsWords.ReaderBlocks(post), b => b.Kind == NewsBlockKind.Picture);
            Assert.Equal(NewsBlockKind.Heading, NewsWords.ReaderBlocks(post).First().Kind);
        }

        [Fact]
        public void OnlyAPostFromTheLast30DaysIsLatest()
        {
            var now = new DateTime(2026, 12, 21);
            var recent = Post(now.AddDays(-4));
            var old = Post(now.AddDays(-90));

            Assert.Same(recent, GameNews.Latest(new[] { recent, old }, now));
            Assert.Null(GameNews.Latest(new[] { old }, now));
            Assert.Null(GameNews.Latest(new NewsPost[0], now));
        }

        [Fact]
        public async Task NewsIsKeptAcrossRestartsUntilExactlyTwentyFourHours()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nagi-news-" + Guid.NewGuid().ToString("N"));
            try
            {
                var clock = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
                var asked = 0;
                var online = true;
                GameNews NewSession() => new GameNews(id =>
                {
                    asked++;
                    return Task.FromResult<IReadOnlyList<NewsPost>>(asked == 1
                        ? new[] { Post(clock) } : Array.Empty<NewsPost>());
                }, _ => throw new InvalidOperationException("The saved name match should be used"), () => online,
                    folder, remembered: name => name == "Game" ? 10 : (int?)null, utcNow: () => clock);

                Assert.Equal(NewsState.Posts, (await NewSession().For(10, false, "Game")).State);
                clock = clock.AddHours(24).AddMilliseconds(-1);
                Assert.Equal(NewsState.Posts, (await NewSession().For(10, false, "Game")).State);
                Assert.Equal(1, asked);

                clock = clock.AddMilliseconds(1);
                online = false;
                var reopened = NewSession();
                Assert.Equal(NewsState.Posts, (await reopened.For(10, false, "Game")).State);
                Assert.Equal(NewsState.Posts, (await reopened.For(null, true, "Game")).State);
                Assert.Equal(NewsState.Offline, (await reopened.For(20, false, "Other game")).State);
                Assert.Equal(1, asked);

                online = true;
                Assert.Equal(NewsState.Empty, (await reopened.For(10, false, "Game")).State);
                Assert.Equal(NewsState.Empty, (await NewSession().For(10, false, "Game")).State);
                Assert.Equal(2, asked);
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
        }

        [Fact]
        public async Task TwoOpensUseSavedPostsWhileSharingARefresh()
        {
            var clock = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
            var savedPost = Post(clock);
            var updatedPost = Post(clock.AddDays(1));
            var reply = new TaskCompletionSource<IReadOnlyList<NewsPost>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstSaved = new TaskCompletionSource<NewsRead>(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondSaved = new TaskCompletionSource<NewsRead>(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var asked = 0;
            var news = new GameNews(_ =>
            {
                if (System.Threading.Interlocked.Increment(ref asked) == 1)
                    return Task.FromResult<IReadOnlyList<NewsPost>>(new[] { savedPost });
                started.TrySetResult(true);
                return reply.Task;
            }, _ => Task.FromResult<int?>(null), () => true, utcNow: () => clock);

            await news.For(10, false, "Game");
            clock = clock.AddHours(24);
            var first = news.For(10, false, "Game", read =>
            {
                firstSaved.SetResult(read);
                return Task.CompletedTask;
            });
            await started.Task;
            var second = news.For(10, false, "Game", read =>
            {
                secondSaved.SetResult(read);
                return Task.CompletedTask;
            });

            Assert.Same(savedPost, Assert.Single((await firstSaved.Task).Posts));
            Assert.Same(savedPost, Assert.Single((await secondSaved.Task).Posts));
            Assert.False(first.IsCompleted);
            Assert.False(second.IsCompleted);
            reply.SetResult(new[] { updatedPost });
            Assert.Same(updatedPost, Assert.Single((await first).Posts));
            Assert.Same(await first, await second);
            Assert.Equal(2, asked);
        }

        [Fact]
        public async Task FailedRefreshKeepsTheSavedAnswerAndCanRetry()
        {
            var clock = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
            var asked = 0;
            var original = Post(clock);
            var newer = Post(clock.AddDays(1));
            var news = new GameNews(_ =>
            {
                asked++;
                IReadOnlyList<NewsPost> posts = asked == 2 ? null : new[] { asked == 1 ? original : newer };
                return Task.FromResult(posts);
            }, _ => Task.FromResult<int?>(null), () => true, utcNow: () => clock);

            var saved = await news.For(10, false, "Game");
            clock = clock.AddHours(24);
            Assert.Same(saved, await news.For(10, false, "Game"));
            Assert.Same(newer, Assert.Single((await news.For(10, false, "Game")).Posts));
            Assert.Equal(3, asked);
        }

        [Fact]
        public async Task NoRequestWithoutAnAppIdOrWhileOffline()
        {
            var asked = 0;
            var searched = 0;
            Func<int, Task<IReadOnlyList<NewsPost>>> fetch = id => { asked++; return Task.FromResult<IReadOnlyList<NewsPost>>(new NewsPost[0]); };

            var console = new GameNews(fetch, name => { searched++; return Task.FromResult<int?>(1); }, () => true);
            Assert.Equal(NewsState.Empty, (await console.For(null, false, "Zelda")).State);

            var offline = new GameNews(fetch, name => { searched++; return Task.FromResult<int?>(1); }, () => false);
            Assert.Equal(NewsState.Offline, (await offline.For(10, false, "Game")).State);
            Assert.Equal(NewsState.Offline, (await offline.For(null, true, "Game")).State);

            Assert.Equal(0, asked);
            Assert.Equal(0, searched);
        }

        [Fact]
        public async Task AGameFoundByNameGetsItsNews()
        {
            int? fetched = null;
            var news = new GameNews(id => { fetched = id; return Task.FromResult<IReadOnlyList<NewsPost>>(new NewsPost[0]); },
                name => Task.FromResult<int?>(1172470), () => true);

            Assert.Equal(NewsState.Empty, (await news.For(null, true, "Apex Legends")).State);
            Assert.Equal(1172470, fetched);
        }

        [Fact]
        public async Task AFailedRequestShowsNoNewsAndIsAskedAgain()
        {
            var asked = 0;
            var news = new GameNews(id => { asked++; return Task.FromResult<IReadOnlyList<NewsPost>>(null); }, name => Task.FromResult<int?>(null), () => true);

            Assert.Equal(NewsState.Empty, (await news.For(10, false, "Game")).State);
            await news.For(10, false, "Game");
            Assert.Equal(2, asked);
        }

        [Fact]
        public void NewsIsTheLastTab()
        {
            Assert.Equal(new[] { GamePageTab.Overview, GamePageTab.About, GamePageTab.Trophies, GamePageTab.Captures, GamePageTab.Timeline, GamePageTab.News },
                PageTabs.For(true, true));
            Assert.Equal(new[] { GamePageTab.Overview, GamePageTab.About, GamePageTab.Trophies, GamePageTab.Captures, GamePageTab.News },
                PageTabs.For(false, true));
            Assert.Equal(new[] { GamePageTab.Overview, GamePageTab.About, GamePageTab.Trophies, GamePageTab.Captures, GamePageTab.Timeline },
                PageTabs.For(true));
            Assert.Equal(GamePageTab.News, PageTabs.Step(PageTabs.For(true, true), GamePageTab.Timeline, 1));
            Assert.Equal(GamePageTab.News, PageTabs.Step(PageTabs.For(true, true), GamePageTab.News, 1));
        }

        [Fact]
        public void LatestNewsTakesTheFriendsCardsPlaceOnlyWhenAllFiveHaveData()
        {
            Assert.False(OverviewCardRules.ShowsFriends(true, true, true, true, true));
            Assert.True(OverviewCardRules.ShowsFriends(true, true, true, true, false));
            Assert.True(OverviewCardRules.ShowsFriends(false, true, true, true, true));
            Assert.False(OverviewCardRules.ShowsFriends(true, true, true, false, true));
        }

        [Fact]
        public void SteamNewsIsOnByDefault()
        {
            Assert.True(new NagiSettings().SteamNews);
        }

        private static NewsPost Post(DateTime date) =>
            new NewsPost("id", "Title", "https://x.test", date, NewsKind.News, new NewsBlock[0], null, "");
    }
}
