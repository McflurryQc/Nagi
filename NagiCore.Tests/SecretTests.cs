using System;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Nagi.Core.Tests
{
    public class SecretTests
    {
        [Fact]
        public void ASteamGridDbKeySealedBeforePurposesStillOpens()
        {
            var sealedBefore = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes("abc"),
                Encoding.UTF8.GetBytes("Nagi SteamGridDB key"), DataProtectionScope.CurrentUser));

            Assert.Equal("abc", Secret.Unprotect(sealedBefore));
            Assert.Equal("abc", Secret.Unprotect(sealedBefore, SecretPurpose.SteamGridDb));
        }

        [Fact]
        public void EachKeyOpensOnlyForItsOwnPurpose()
        {
            var gg = Secret.Protect("gg-key", SecretPurpose.GgDeals);
            var itad = Secret.Protect("itad-key", SecretPurpose.IsThereAnyDeal);

            Assert.Equal("gg-key", Secret.Unprotect(gg, SecretPurpose.GgDeals));
            Assert.Equal("itad-key", Secret.Unprotect(itad, SecretPurpose.IsThereAnyDeal));
            Assert.Null(Secret.Unprotect(gg, SecretPurpose.IsThereAnyDeal));
            Assert.Null(Secret.Unprotect(itad, SecretPurpose.GgDeals));
            Assert.Null(Secret.Unprotect(gg));
            Assert.DoesNotContain("gg-key", gg);
        }

        [Fact]
        public void OnlyTheLastFourCharactersShow()
        {
            Assert.Equal("…AB12", Secret.LastFour("0123456789AB12"));
            Assert.Equal("", Secret.LastFour(""));
        }
    }
}
