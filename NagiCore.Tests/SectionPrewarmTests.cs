using Xunit;

namespace Nagi.Core.Tests
{
    public class SectionPrewarmTests
    {
        [Fact]
        public void EachSectionIsTakenOnceInStartupOrder()
        {
            var prewarm = new SectionPrewarm(TopBar.VisibleOrder(new NagiSettings()));
            foreach (var screen in new[] { NagiScreen.Friends, NagiScreen.Trophies, NagiScreen.Store, NagiScreen.Activity })
                Assert.Equal(screen, prewarm.TakeNext());
            Assert.False(prewarm.HasNext);
            Assert.Null(prewarm.TakeNext());
        }

        [Fact]
        public void OnlyVisibleOptionalSectionsAreQueued()
        {
            var order = TopBar.VisibleOrder(new NagiSettings { ShowFriendsSection = false, ShowStoreSection = false });
            var prewarm = new SectionPrewarm(order);

            Assert.Equal(NagiScreen.Trophies, prewarm.TakeNext());
            Assert.Equal(NagiScreen.Activity, prewarm.TakeNext());
            Assert.Null(prewarm.TakeNext());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(3)]
        public void SwitchStopsQueuedAndFutureIdleWork(int started)
        {
            var prewarm = new SectionPrewarm(TopBar.VisibleOrder(new NagiSettings()));
            for (var i = 0; i < started; i++) prewarm.TakeNext();
            prewarm.Stop();
            Assert.False(prewarm.HasNext);
            Assert.Null(prewarm.TakeNext());
        }
    }
}
