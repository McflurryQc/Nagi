using Xunit;

namespace Nagi.Core.Tests
{
    public class SectionPrewarmTests
    {
        [Fact]
        public void EachSectionIsTakenOnceInStartupOrder()
        {
            var prewarm = new SectionPrewarm();
            foreach (var screen in new[] { NagiScreen.Friends, NagiScreen.Trophies, NagiScreen.Store, NagiScreen.Activity })
                Assert.Equal(screen, prewarm.TakeNext());
            Assert.False(prewarm.HasNext);
            Assert.Null(prewarm.TakeNext());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(3)]
        public void SwitchStopsQueuedAndFutureIdleWork(int started)
        {
            var prewarm = new SectionPrewarm();
            for (var i = 0; i < started; i++) prewarm.TakeNext();
            prewarm.Stop();
            Assert.False(prewarm.HasNext);
            Assert.Null(prewarm.TakeNext());
        }
    }
}
