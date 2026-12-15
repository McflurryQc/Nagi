using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Playnite.SDK;
using Xunit;

namespace Nagi.Core.Tests
{
    public class MetadataProgressTests
    {
        [Fact]
        public void TheWorkerCanUseTheDispatcherAndTheCallerWaitsForCompletion()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                var handledInput = false;
                dispatcher.BeginInvoke(new Action(() => handledInput = true), DispatcherPriority.Input);
                var result = MetadataProgress.Run(dispatcher, CancellationToken.None, async progress =>
                {
                    Assert.False(dispatcher.CheckAccess());
                    Assert.Equal("Fixture data", progress.Text);
                    await dispatcher.InvokeAsync(() => Assert.True(handledInput), DispatcherPriority.Background);
                }, new GlobalProgressOptions("Fixture data"));

                Assert.Null(result.Error);
                Assert.True(result.Result);
                Assert.False(result.Canceled);
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void FailureAndCancellationAreReturnedToTheAddOn()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                var error = new InvalidOperationException("Fixture failure");
                var failed = MetadataProgress.Run(dispatcher, CancellationToken.None,
                    _ => Task.FromException(error), new GlobalProgressOptions("Fixture data"));
                Assert.Same(error, failed.Error);
                Assert.False(failed.Result);

                var canceled = MetadataProgress.Run(dispatcher, new CancellationToken(true),
                    _ => throw new Xunit.Sdk.XunitException("Canceled work started"), new GlobalProgressOptions("Fixture data"));
                Assert.True(canceled.Canceled);
                Assert.Null(canceled.Error);
                return Task.CompletedTask;
            });
        }
    }
}
