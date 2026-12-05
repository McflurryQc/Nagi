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
