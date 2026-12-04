using System;
using System.Collections.Generic;
using Xunit;

namespace Nagi.Core.Tests
{
    public class ChatTests
    {
        [Fact]
        public void SteamFormattingBecomesPlainText()
        {
            Assert.Equal("gg :steamhappy: well played", SteamRules.PlainText("[b]gg[/b] [emoticon]steamhappy[/emoticon] well played"));
            Assert.Equal("look (picture)", SteamRules.PlainText("look [img src=\"x\"][/img]"));
            Assert.Equal("join me (invite)", SteamRules.PlainText("join me [lobbyinvite id=\"1\"][/lobbyinvite]"));
            Assert.Equal("[like this] stays", SteamRules.PlainText("[like this] stays"));
            Assert.Equal("[b] typed", SteamRules.PlainText("\\[b\\] typed"));
            Assert.Equal("", SteamRules.PlainText(null));
        }

        [Fact]
        public void APreviewIsOneShortLine()
        {
            Assert.Equal("You up for a game?", SteamRules.Preview("You up\nfor a  game?", 60));
            Assert.Equal("abcdefghi…", SteamRules.Preview("abcdefghijklmnop", 10));
        }

        [Fact]
        public void AWebPostCarriesTheTokenInItsBody()
        {
            var form = SteamConnection.PostForm("a+b/c", new Dictionary<string, string> { ["steamid_friend"] = "76561198000000001" });
            Assert.Equal("access_token=a%2Bb%2Fc&steamid_friend=76561198000000001", form);
        }

        [Fact]
        public void BlankAndOverlongMessagesAreNotSent()
        {
            Assert.True(SteamRules.Sendable("hi"));
            Assert.False(SteamRules.Sendable(null));
            Assert.False(SteamRules.Sendable("   "));
            Assert.True(SteamRules.Sendable(new string('a', SteamRules.MaxMessage)));
            Assert.False(SteamRules.Sendable(new string('a', SteamRules.MaxMessage + 1)));
        }
    }
}
