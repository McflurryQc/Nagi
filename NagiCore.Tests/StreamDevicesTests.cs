using System;
using System.IO;
using System.Net.Security;
using System.Threading.Tasks;
using System.Windows.Threading;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class StreamDevicesTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "nagi-stream-tests-" + Guid.NewGuid().ToString("N"));

        [Theory]
        [InlineData("[]", StreamStatus.Offline)]
        [InlineData("[{\"uuid\":\"deck\",\"connected\":true}]", StreamStatus.Connected)]
        [InlineData("[{\"uuid\":\"deck\",\"connected\":false}]", StreamStatus.Offline)]
        [InlineData("[{\"connected\":true}]", StreamStatus.UnknownDevice)]
        [InlineData("[{\"uuid\":\"deck\",\"connected\":true},{\"uuid\":\"tv\",\"connected\":true}]", StreamStatus.Multiple)]
        [InlineData("[{\"uuid\":\"Deck\",\"connected\":true},{\"uuid\":\"deck\",\"connected\":false}]", StreamStatus.InvalidResponse)]
        [InlineData("[{\"uuid\":\"deck\"}]", StreamStatus.InvalidResponse)]
        [InlineData("[{\"uuid\":\"deck\",\"connected\":\"true\"}]", StreamStatus.InvalidResponse)]
        [InlineData("{}", StreamStatus.InvalidResponse)]
        public void ReadsTheLiveClientList(string clients, StreamStatus status) =>
            Assert.Equal(status, VibepolloClient.Parse("{\"status\":true,\"named_certs\":" + clients + "}").Status);

        [Fact]
        public void DoesNotTreatErrorsOrIncompleteListsAsAnOfflineHost()
        {
            Assert.Equal(StreamStatus.InvalidResponse, VibepolloClient.Parse("{broken").Status);
            Assert.Equal(StreamStatus.InvalidResponse, VibepolloClient.Parse("{\"status\":false,\"named_certs\":[]}").Status);
            Assert.Equal(StreamStatus.InvalidResponse, VibepolloClient.Parse("{\"status\":true}").Status);
        }

        [Fact]
        public void ConfirmedFingerprintIsRequiredWhenTrustFailsAndStillAppliesAfterRotation()
        {
            const SslPolicyErrors untrusted = SslPolicyErrors.RemoteCertificateChainErrors | SslPolicyErrors.RemoteCertificateNameMismatch;
            Assert.False(VibepolloClient.AcceptsCertificate(null, "CURRENT", untrusted));
            Assert.True(VibepolloClient.AcceptsCertificate(null, "CURRENT", SslPolicyErrors.None));
            Assert.True(VibepolloClient.AcceptsCertificate("CURRENT", "current", untrusted));
            Assert.False(VibepolloClient.AcceptsCertificate("OLD", "CURRENT", untrusted));
            Assert.False(VibepolloClient.AcceptsCertificate("OLD", "CURRENT", SslPolicyErrors.None));
            Assert.False(VibepolloClient.AcceptsCertificate("CURRENT", "CURRENT", SslPolicyErrors.RemoteCertificateNotAvailable));
        }

        [Fact]
        public async Task AppliesAndRestoresTheLatestProfileWhileKeepingDevicePreferences()
        {
            var store = ConfiguredStore();
            var result = new StreamResult(StreamStatus.Connected, "deck", "Steam Deck");
            using (var streams = new StreamDevices(store, Dispatcher.CurrentDispatcher, (p, t, pin, ct) => Task.FromResult(result)))
            {
                await streams.Poll();
                var device = Assert.Single(streams.Devices);
                Assert.Equal("Steam Deck", device.Name);
                Assert.False(device.StreamLook);
                Assert.Null(device.CoverSize);
                streams.SetPreference(() => device.StreamLook = true);
                streams.SetPreference(() => device.CoverSize = CoverSize.Large);
                var profile = new NagiSettings { CoverSize = CoverSize.Small };
                var effective = streams.Effective(profile);
                Assert.True(effective.PerformanceMode);
                Assert.Equal(CoverSize.Large, effective.CoverSize);
                Assert.False(profile.PerformanceMode);
                Assert.Equal(CoverSize.Small, profile.CoverSize);

                result = new StreamResult(StreamStatus.Unavailable);
                await streams.Poll();
                Assert.Null(streams.Active);
                Assert.Same(profile, streams.Effective(profile));

                result = new StreamResult(StreamStatus.Connected, "DECK", "Handheld");
                await streams.Poll();
                Assert.Same(device, Assert.Single(streams.Devices));
                Assert.Equal("Handheld", device.Name);
                Assert.Equal(CoverSize.Large, streams.Effective(new NagiSettings()).CoverSize);
                Assert.True(streams.Effective(new NagiSettings { PerformanceMode = true }).PerformanceMode);
                var remembered = Assert.Single(store.ReadDevices());
                Assert.True(remembered.StreamLook);
                Assert.Equal(CoverSize.Large, remembered.CoverSize);
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public async Task IgnoresAnOldCompletionAfterConfigurationChangesOrShutdown(bool stop, bool pollAgain)
        {
            var store = ConfiguredStore();
            var completion = new TaskCompletionSource<StreamResult>();
            var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var polls = 0;
            using (var streams = new StreamDevices(store, Dispatcher.CurrentDispatcher, (p, t, pin, ct) =>
            {
                polls++;
                started.SetResult(true);
                return completion.Task;
            }))
            {
                var pending = streams.Poll();
                await started.Task;
                if (stop) streams.Dispose();
                else store.WriteConnection(new StreamConnection());
                if (pollAgain) await streams.Poll();
                completion.SetResult(new StreamResult(StreamStatus.Connected, "deck", "Steam Deck"));
                await pending;
                Assert.Equal(1, polls);
                Assert.Empty(streams.Devices);
                Assert.Null(streams.Active);
            }
        }

        private StreamDeviceStore ConfiguredStore()
        {
            var store = new StreamDeviceStore(folder);
            const string token = "read-only-fixture-token";
            store.WriteConnection(new StreamConnection { ProtectedToken = Secret.Protect(token, SecretPurpose.Vibepollo) });
            var saved = File.ReadAllText(Path.Combine(folder, "stream-connection.json"));
            Assert.DoesNotContain(token, saved);
            Assert.Equal(token, Secret.Unprotect(store.ReadConnection().ProtectedToken, SecretPurpose.Vibepollo));
            Assert.Null(Secret.Unprotect(store.ReadConnection().ProtectedToken, SecretPurpose.GgDeals));
            return store;
        }

        public void Dispose()
        {
            if (!Directory.Exists(folder)) return;
            foreach (var path in Directory.GetFiles(folder)) File.Delete(path);
            Directory.Delete(folder);
        }
    }
}
