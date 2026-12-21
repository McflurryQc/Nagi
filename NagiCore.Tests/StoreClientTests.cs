using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Nagi.Core.Tests
{
    public class StoreClientTests
    {
        [Fact]
        public async Task ABusySteamIsAskedAgainAfterAWait()
        {
            var asked = 0;
            var waits = new List<TimeSpan>();
            var client = new StoreClient(url =>
            {
                asked++;
                if (asked < 3) throw new StoreBusyException();
                return Task.FromResult("{\"specials\":{\"items\":[{\"id\":10,\"type\":0}]}}");
            }, wait: span =>
            {
                waits.Add(span);
                return Task.FromResult(0);
            });

            var ids = await client.FeaturedIds("CA");

            Assert.Equal(3, asked);
            Assert.Equal(new[] { 5, 15 }, waits.Select(w => (int)w.TotalSeconds));
            Assert.NotNull(ids);
        }

        [Fact]
        public async Task DlcIdsAndTheStorePageShareOneDetailsRequest()
        {
            var asked = new List<string>();
            var client = new StoreClient(url =>
            {
                asked.Add(url);
                return Task.FromResult("{\"9\":{\"success\":true,\"data\":{\"short_description\":\"Nine\",\"dlc\":[91,92]}}}");
            });

            Assert.Equal(new[] { 91, 92 }, await client.DlcIds(9, "CA"));
            Assert.Equal("Nine", (await client.Details(9, "CA")).Description);
            Assert.Single(asked);
        }

        [Fact]
        public async Task InvalidDlcAnswersAreFetchedAgain()
        {
            var lists = 0;
            var descriptions = 0;
            var client = new StoreClient(url => Task.FromResult(url.Contains("/appdetails?")
                ? ++lists == 1 ? "{}" : @"{""9"":{""success"":true,""data"":{""dlc"":[91]}}}"
                : ++descriptions == 1 ? "{}" : @"{""response"":{""store_items"":[{""appid"":91,""type"":4,""name"":""Expansion""}]}}"));

            Assert.Null(await client.DlcIds(9, "CA"));
            var ids = await client.DlcIds(9, "CA");
            Assert.Equal(new[] { 91 }, ids);
            Assert.Null(await client.Items(ids.ToList(), "CA", kinds: StoreItemKinds.Dlc));
            Assert.Equal("Expansion", Assert.Single(await client.Items(ids.ToList(), "CA", kinds: StoreItemKinds.Dlc)).Name);
        }

        [Fact]
        public async Task ASteamThatStaysBusyCountsAsUnreachable()
        {
            var asked = 0;
            var client = new StoreClient(url =>
            {
                asked++;
                throw new StoreBusyException();
            }, wait: span => Task.FromResult(0));

            Assert.Null(await client.FeaturedIds("CA"));
            Assert.Equal(4, asked);
        }
    }
}
