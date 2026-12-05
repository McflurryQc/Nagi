using Xunit;

namespace Nagi.Core.Tests
{
    public class BigPictureTests
    {
        [Fact]
        public void TheLinkWaitsForBigPicturesNotificationLayer()
        {
            var carry = "";
            var saw = false;
            Assert.False(BigPicture.Ready("[2026] name:notificationtoasts_uid created\n", ref carry, ref saw));
            Assert.False(BigPicture.Ready("[2026] window name:SP BPM_uid created\n", ref carry, ref saw));
            Assert.True(saw);
            Assert.True(BigPicture.Ready(carry + "[2026] name:notificationtoasts_uid created\n", ref carry, ref saw));
        }

        [Fact]
        public void BigPicturesTitleIsFoundInEnglishAndFrench()
        {
            Assert.True(BigPicture.IsBigPictureTitle("Steam Big Picture Mode"));
            Assert.True(BigPicture.IsBigPictureTitle("Steam : mode Big Picture"));
            Assert.False(BigPicture.IsBigPictureTitle("Steam"));
        }

        [Fact]
        public void LinksGoToTheGameOrTheStoreFront()
        {
            Assert.Equal("steam://store/1174180", BigPicture.StoreLink(1174180));
            Assert.Equal("steam://store", BigPicture.StoreLink(null));
            Assert.Equal("https://store.steampowered.com/app/1174180/", BigPicture.WebLink(1174180));
        }
    }
}
