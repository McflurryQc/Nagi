using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Xunit;

namespace Nagi.Core.Tests
{
    public class SteamPortTests
    {
        private const ulong Someone = 76561198000000000UL;
        private const string Token = "eyJhbGciOiJFZERTQSJ9.eyJzdWIiOiI3NjU2MTE5ODAwMDAwMDAwMCIsImV4cCI6MTc5MDAwMDAwMH0.c2lnbmF0dXJlLXBhcnQ";

        [Fact]
        public void TheSessionNeverHidesOrGoesOffline()
        {
            Assert.Equal(SteamRules.Online, SteamRules.ForSession(SteamRules.Online));
            Assert.Equal(SteamRules.Away, SteamRules.ForSession(SteamRules.Away));
            Assert.Equal(SteamRules.Busy, SteamRules.ForSession(SteamRules.Busy));
            Assert.Equal(SteamRules.Away, SteamRules.ForSession(SteamRules.Snooze));
            Assert.Equal(-1, SteamRules.ForSession(SteamRules.Invisible));
            Assert.Equal(-1, SteamRules.ForSession(SteamRules.Offline));
        }

        [Fact]
        public void SavedStatusRoundTripsAndFallsBackToOnline()
        {
            var at = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);
            Assert.Equal(SteamRules.Away, SteamRules.SavedStatus(SteamRules.SaveStatus(SteamRules.Away, at), out var read));
            Assert.Equal(at, read);
            Assert.Equal(SteamRules.Online, SteamRules.SavedStatus("nonsense", out _));
            Assert.Equal(SteamRules.Online, SteamRules.SavedStatus("5 123", out _));
            Assert.Equal(SteamRules.Online, SteamRules.SavedStatus(null, out _));
        }

        [Fact]
        public void SteamDesktopCanOnlyMakeNagiHide()
        {
            var picked = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            var later = picked.AddDays(1);
            Assert.Equal(SteamRules.Invisible, SteamRules.StatusAtConnect(SteamRules.Online, picked, SteamRules.Invisible, later));
            Assert.Equal(SteamRules.Online, SteamRules.StatusAtConnect(SteamRules.Online, later, SteamRules.Invisible, picked));
            Assert.Equal(SteamRules.Invisible, SteamRules.StatusAtConnect(SteamRules.Invisible, picked, SteamRules.Online, later));
            Assert.Equal(7, SteamRules.DesktopStatus("\"FriendStoreLocalPrefs_39734272\"  \"{\\\"ePersonaState\\\":7,\\\"x\\\":1}\"", 39734272));
            Assert.Equal(-1, SteamRules.DesktopStatus("", 1));
        }

        [Fact]
        public void TokensNeverReachTheLog()
        {
            var line = "renewed " + Token + " then GET ?access_token=abc123&steamid=1 and refresh_token=xyz";
            var said = SteamRules.Redact(line);
            Assert.DoesNotContain(Token, said);
            Assert.DoesNotContain("abc123", said);
            Assert.DoesNotContain("xyz", said);
            Assert.Contains("[steam token]", said);
            Assert.Contains("steamid=1", said);
        }

        [Fact]
        public void TokensIdsAndCodesAreChecked()
        {
            Assert.True(SteamRules.LooksLikeToken(Token));
            Assert.False(SteamRules.LooksLikeToken("not a token"));
            Assert.False(SteamRules.LooksLikeToken(Token + "\nmore"));
            Assert.Equal(Someone, SteamRules.TokenSteamId(Token));
            Assert.Equal(SteamRules.FromUnix(1790000000), SteamRules.TokenExpiry(Token));
            Assert.True(SteamRules.IsSteamId(Someone));
            Assert.False(SteamRules.IsSteamId(42));
            Assert.True(SteamRules.IsPerson(Someone));
            Assert.False(SteamRules.IsPerson(103582791429521408UL));
            Assert.True(SteamRules.IsChallengeUrl("https://s.team/q/1/4593047039024095834"));
            Assert.False(SteamRules.IsChallengeUrl("https://evil.example/q/1/2"));
            Assert.True(SteamRules.LoginRefused(26));
            Assert.False(SteamRules.LoginRefused(84));
        }

        [Fact]
        public void PersonaStatesAndAvatars()
        {
            Assert.Equal(FriendState.Online, SteamRules.StateOf(6));
            Assert.Equal(FriendState.Away, SteamRules.StateOf(4));
            Assert.Equal(FriendState.Busy, SteamRules.StateOf(2));
            Assert.Equal(FriendState.Offline, SteamRules.StateOf(0));
            Assert.Null(SteamRules.AvatarUrl(new string('0', 40)));
            Assert.Equal("https://avatars.steamstatic.com/" + new string('a', 40) + "_full.jpg", SteamRules.AvatarUrl(new string('a', 40)));
        }

        [Fact]
        public void ProtobufRoundTrips()
        {
            var inner = new SteamProtoWriter().String(1, "inner").ToArray();
            var bytes = new SteamProtoWriter()
                .Varint(1, 300).Int(2, -5).Bool(3, true).Fixed32(4, 7).Fixed64(5, Someone)
                .String(6, "héllo").Bytes(7, inner).Varint(99, 1).Varint(1, 301)
                .ToArray();
            var read = SteamProto.Parse(bytes);
            Assert.Equal(301UL, read.U64(1));
            Assert.Equal(-5, read.I32(2));
            Assert.True(read.Bool(3));
            Assert.Equal(7U, read.U32(4));
            Assert.Equal(Someone, read.U64(5));
            Assert.Equal("héllo", read.Str(6));
            Assert.Equal("inner", read.Message(7).Str(1));
            Assert.False(read.Has(8));
            Assert.Equal(new ulong[] { 300, 301 }, read.Numbers(1));
        }

        [Fact]
        public void PackedNumbersAreRead()
        {
            var packed = new SteamProtoWriter().Varint(1, 1).Varint(1, 200).ToArray();
            var read = SteamProto.Parse(new SteamProtoWriter().Bytes(4, packed.Where((b, i) => i != 0 && i != 2).ToArray()).ToArray());
            Assert.Equal(new ulong[] { 1, 200 }, read.Numbers(4));
        }

        [Fact]
        public void ABrokenMessageIsRefused()
        {
            Assert.Throws<InvalidDataException>(() => SteamProto.Parse(new byte[] { 0x0A, 0x10, 0x01 }));
            Assert.Throws<InvalidDataException>(() => SteamPacket.Parse(new byte[] { 1, 2, 3 }));
        }

        [Fact]
        public void PacketsRoundTrip()
        {
            var packet = new SteamPacket { EMsg = 151, SteamId = Someone, SessionId = 9, JobSource = 4, JobName = "Player.GetGameBadgeLevels#1", Body = new byte[] { 1, 2, 3 } };
            var read = SteamPacket.Parse(packet.ToBytes());
            Assert.Equal(151U, read.EMsg);
            Assert.True(read.IsProto);
            Assert.Equal(Someone, read.SteamId);
            Assert.Equal(9, read.SessionId);
            Assert.Equal(4UL, read.JobSource);
            Assert.Equal(SteamPacket.NoJob, read.JobTarget);
            Assert.Equal("Player.GetGameBadgeLevels#1", read.JobName);
            Assert.Equal(new byte[] { 1, 2, 3 }, read.Body);
        }

        [Fact]
        public void AGzippedMultiMessageSplitsIntoItsParts()
        {
            var first = new SteamPacket { EMsg = 766, Body = new byte[] { 8, 1 } }.ToBytes();
            var second = new SteamPacket { EMsg = 767, Body = new byte[] { 8, 2 } }.ToBytes();
            var payload = new MemoryStream();
            foreach (var part in new[] { first, second })
            {
                payload.Write(BitConverter.GetBytes(part.Length), 0, 4);
                payload.Write(part, 0, part.Length);
            }

            var zipped = new MemoryStream();
            using (var gzip = new GZipStream(zipped, CompressionMode.Compress, true)) payload.WriteTo(gzip);
            var body = new SteamProtoWriter().Varint(1, (ulong)payload.Length).Bytes(2, zipped.ToArray()).ToArray();
            var parts = SteamSocket.Unpack(body);
            Assert.Equal(2, parts.Count);
            Assert.Equal(766U, SteamPacket.Parse(parts[0]).EMsg);
            Assert.Equal(767U, SteamPacket.Parse(parts[1]).EMsg);
        }

        [Fact]
        public void TheLoginIsKeptSealedAndForgotten()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nagi-login-" + Guid.NewGuid().ToString("N"));
            var path = Path.Combine(folder, SteamLogin.FileName);
            try
            {
                var login = new SteamLogin(path);
                Assert.False(login.SignedIn);
                var changes = 0;
                login.Changed += () => changes++;
                Assert.True(login.Save("keven_account", Someone, Token, Token));
                Assert.Equal(1, changes);
                Assert.Equal(Token, login.AccessToken);

                var raw = Encoding.UTF8.GetString(File.ReadAllBytes(path));
                Assert.DoesNotContain("keven_account", raw);
                Assert.DoesNotContain(Token.Substring(0, 20), raw);

                var again = new SteamLogin(path);
                Assert.True(again.SignedIn);
                Assert.Equal("keven_account", again.AccountName);
                Assert.Equal(Someone, again.SteamId);
                Assert.Equal(Token, again.RefreshToken);
                Assert.Null(again.AccessToken);

                again.Forget("test");
                Assert.False(again.SignedIn);
                Assert.False(File.Exists(path));
                Assert.False(login.Save("", Someone, Token, null));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void ASteamLinkMakesAVersionThreeCode()
        {
            var code = new QrCode("https://s.team/q/1/4593047039024095834");
            Assert.Equal(29, code.Size);
            Assert.True(code[0, 0]);
            Assert.False(code[1, 1]);
            Assert.True(code[2, 2]);
            Assert.True(code[code.Size - 1, 0]);
            Assert.True(code[0, code.Size - 1]);
            Assert.False(code[7, 7]);
        }
    }
}
