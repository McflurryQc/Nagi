using System;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace Nagi.Core.Tests
{
    public class SteamDlcOwnershipTests
    {
        [Fact]
        public void OnlyPermanentOwnershipCounts()
        {
            var answer = new SteamPacket { EResult = 1, Body = new SteamProtoWriter().Int(9, 1).ToArray() };
            Assert.False(SteamDlcOwnership.Read(answer));

            answer.Body = new SteamProtoWriter().Int(1, 1).ToArray();
            Assert.True(SteamDlcOwnership.Read(answer));

            answer.EResult = 15;
            Assert.Null(SteamDlcOwnership.Read(answer));
        }

        [Fact]
        public async Task TheSameLicenseCheckIsSharedAndDiscardedOnProfileChange()
        {
            var calls = 0;
            var pending = new TaskCompletionSource<bool?>();
            var ownership = new SteamDlcOwnership(() => 123, () => true, id => { calls++; return pending.Task; });
            var first = ownership.Check(42);
            Assert.Same(first, ownership.Check(42));

            ownership.Forget();
            var next = ownership.Check(42);
            pending.SetResult(true);

            Assert.Null(await first);
            Assert.True(await next);
            Assert.True(ownership.Kept(42, out _));
            Assert.Equal(2, calls);
        }

        [Fact]
        public async Task ANewSessionUsesOnlyTheActiveAccountsSavedOwnership()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nagi-dlc-ownership-" + Guid.NewGuid().ToString("N"));
            try
            {
                var path = Path.Combine(folder, "ownership.json");
                var now = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
                ulong account = 123;
                var connected = true;
                var calls = 0;
                bool? owned = true;
                SteamDlcOwnership NewSession() => new SteamDlcOwnership(() => account, () => connected, id =>
                {
                    calls++;
                    return Task.FromResult(owned);
                }, () => now, path);

                Assert.True(await NewSession().Check(42));
                now = now.AddHours(23);
                var restarted = NewSession();
                Assert.True(restarted.Kept(42, out var fresh));
                Assert.True(fresh);
                Assert.True(await restarted.Check(42));
                Assert.Equal(1, calls);

                account = 456;
                restarted.Forget();
                Assert.Null(restarted.Kept(42, out _));
                owned = false;
                Assert.False(await restarted.Check(42));
                Assert.False(NewSession().Kept(42, out _));

                account = 0;
                restarted.Forget();
                Assert.Null(restarted.Kept(42, out _));
                Assert.Null(await restarted.Check(42));

                account = 123;
                restarted.Forget();
                now = now.AddHours(1);
                connected = false;
                Assert.True(restarted.Kept(42, out fresh));
                Assert.False(fresh);
                Assert.True(await restarted.Check(42));
                Assert.Equal(2, calls);

                connected = true;
                owned = null;
                Assert.True(await restarted.Check(42));
                owned = false;
                Assert.False(await restarted.Check(42));
                Assert.Equal(4, calls);
                Assert.False(NewSession().Kept(42, out fresh));
                Assert.True(fresh);
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task UnavailableAnswersAreRetriedAndVerifiedAnswersExpire()
        {
            var online = false;
            var calls = 0;
            var now = DateTime.UtcNow;
            var ownership = new SteamDlcOwnership(() => 123, () => online, id => Task.FromResult<bool?>(++calls == 1 ? (bool?)null : false), () => now);

            Assert.Null(await ownership.Check(42));
            Assert.Equal(0, calls);
            online = true;
            Assert.Null(await ownership.Check(42));
            Assert.False(await ownership.Check(42));
            Assert.False(await ownership.Check(42));
            Assert.Equal(2, calls);

            now = now.AddHours(24);
            Assert.False(ownership.Kept(42, out var fresh));
            Assert.False(fresh);
            Assert.False(await ownership.Check(42));
            Assert.Equal(3, calls);
        }
    }
}
