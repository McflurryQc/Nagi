using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

        [Theory]
        [InlineData(200, "{\"status\":true}", false, false, CloseResult.Closed)]
        [InlineData(200, "", false, false, CloseResult.Closed)]
        [InlineData(204, null, false, false, CloseResult.Closed)]
        [InlineData(200, "not json", false, false, CloseResult.Closed)]
        [InlineData(200, "{\"status\":false}", false, false, CloseResult.InvalidResponse)]
        [InlineData(401, null, false, false, CloseResult.TokenRejected)]
        [InlineData(403, null, false, false, CloseResult.NotAllowed)]
        [InlineData(404, null, false, false, CloseResult.InvalidResponse)]
        [InlineData(500, null, false, false, CloseResult.Unavailable)]
        [InlineData(null, null, false, false, CloseResult.Unavailable)]
        [InlineData(null, null, false, true, CloseResult.TimedOut)]
        [InlineData(null, null, true, false, CloseResult.CertificateRejected)]
        public void TellsWhatClosingTheStreamedAppDid(int? status, string content, bool rejectedCertificate, bool timedOut, CloseResult expected) =>
            Assert.Equal(expected, VibepolloClient.CloseOutcome(status, content, rejectedCertificate, timedOut));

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
                var profile = new NagiSettings { CoverSize = CoverSize.Small, LibrarySquareTiles = true };
                var effective = streams.Effective(profile);
                Assert.True(effective.PerformanceMode);
                Assert.Equal(CoverSize.Large, effective.CoverSize);
                Assert.True(effective.LibrarySquareTiles);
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
        [InlineData(StreamStatus.Connected, true)]
        [InlineData(StreamStatus.Multiple, true)]
        [InlineData(StreamStatus.UnknownDevice, true)]
        [InlineData(StreamStatus.Offline, false)]
        [InlineData(StreamStatus.Unavailable, false)]
        [InlineData(StreamStatus.TokenRejected, false)]
        public async Task OffersToEndTheStreamOnlyWhileADeviceIsConnected(StreamStatus status, bool streaming)
        {
            var result = new StreamResult(status, status == StreamStatus.Connected ? "deck" : null);
            var closes = 0;
            using (var streams = new StreamDevices(ConfiguredStore(), Dispatcher.CurrentDispatcher, (p, t, pin, ct) => Task.FromResult(result),
                (p, t, pin, ct) => { closes++; Assert.Equal("read-only-fixture-token", t); return Task.FromResult(CloseResult.Closed); }))
            {
                var checks = 0;
                streams.Checked += () => checks++;
                await streams.Poll();
                Assert.Equal(1, checks);
                Assert.Equal(streaming, streams.Streaming);
                Assert.Equal(streaming ? CloseResult.Closed : CloseResult.NotStreaming, await streams.CloseApp());
                Assert.Equal(streaming ? 1 : 0, closes);
            }
        }

        [Fact]
        public async Task StreamStripFollowsRenamesAndInvalidatesOnlyStaleStreamPrompts()
        {
            var result = new StreamResult(StreamStatus.Connected, "deck", "Deck");
            using (var streams = new StreamDevices(ConfiguredStore(), Dispatcher.CurrentDispatcher,
                (p, t, pin, ct) => Task.FromResult(result)))
            {
                var item = new QuickItem(QuickAction.ExitStream, "NagiCoreTextExitStream", null, _ => { });
                var menu = new QuickMenuModel { StreamItem = item };
                streams.Changed += () => menu.UpdateStream(streams, true, Array.Empty<QuickItem>(), true);
                await streams.Poll();
                Assert.Contains("Deck", menu.StreamLine);
                menu.Confirm = new QuickConfirm(item, "", null, Array.Empty<QuickItem>());
                result = new StreamResult(StreamStatus.Connected, "deck", "Handheld");
                await streams.Poll();
                Assert.Contains("Handheld", menu.StreamLine);
                Assert.True(menu.Confirming);
                result = new StreamResult(StreamStatus.Connected, "tv", "TV");
                await streams.Poll();
                Assert.False(menu.Confirming);
                Assert.Contains("TV", menu.StreamLine);
                menu.Confirm = new QuickConfirm(item, "", null, Array.Empty<QuickItem>());
                result = new StreamResult(StreamStatus.Offline);
                await streams.Poll();
                Assert.False(menu.HasStream);
                Assert.False(menu.Confirming);
                menu.Confirm = new QuickConfirm(new QuickItem(QuickAction.Sleep, "NagiCoreTextSleep", null, _ => { }), "", null, Array.Empty<QuickItem>());
                result = new StreamResult(StreamStatus.Multiple);
                await streams.Poll();
                Assert.True(menu.HasStream);
                Assert.True(menu.Confirming);
            }
        }

        [Fact]
        public async Task DelayedCloseCannotQuitAReplacementSessionEvenOnTheSameDevice()
        {
            var result = new StreamResult(StreamStatus.Connected, "deck");
            var closing = new TaskCompletionSource<CloseResult>();
            using (var streams = new StreamDevices(ConfiguredStore(), Dispatcher.CurrentDispatcher,
                (p, t, pin, ct) => Task.FromResult(result), (p, t, pin, ct) => closing.Task))
            {
                await streams.Poll();
                var pending = streams.CloseApp();
                result = new StreamResult(StreamStatus.Offline);
                await streams.Poll();
                result = new StreamResult(StreamStatus.Connected, "deck");
                await streams.Poll();
                closing.SetResult(CloseResult.Closed);
                Assert.Equal(CloseResult.NotStreaming, await pending);
                Assert.True(streams.Streaming);
            }
        }

        [Fact]
        public void ADeviceSignsItsProfileInOnlyFromAnEarlyCheck()
        {
            var mia = Guid.NewGuid();
            var handheld = new StreamDevice { Id = "deck", ProfileId = mia };
            Func<Guid, bool> exists = id => id == mia;
            var soon = TimeSpan.FromSeconds(2);
            Assert.Equal(mia, StreamDevices.StartupProfile(StreamStatus.Connected, handheld, soon, exists));
            Assert.Null(StreamDevices.StartupProfile(StreamStatus.Connected, handheld, TimeSpan.FromSeconds(6), exists));
            Assert.Null(StreamDevices.StartupProfile(StreamStatus.Multiple, null, soon, exists));
            Assert.Null(StreamDevices.StartupProfile(StreamStatus.UnknownDevice, null, soon, exists));
            Assert.Null(StreamDevices.StartupProfile(StreamStatus.Unavailable, null, soon, exists));
            Assert.Null(StreamDevices.StartupProfile(StreamStatus.Connected, new StreamDevice { Id = "tv" }, soon, exists));
            Assert.Null(StreamDevices.StartupProfile(StreamStatus.Connected, new StreamDevice { Id = "tv", ProfileId = Guid.NewGuid() }, soon, exists));
        }

        [Fact]
        public async Task KeepsADevicesProfileAcrossRestarts()
        {
            var store = ConfiguredStore();
            var mia = Guid.NewGuid();
            store.WriteDevices(new List<StreamDevice> { new StreamDevice { Id = "deck", Name = "Steam Deck", ProfileId = mia } });
            using (var streams = new StreamDevices(store, Dispatcher.CurrentDispatcher,
                (p, t, pin, ct) => Task.FromResult(new StreamResult(StreamStatus.Connected, "deck", "Steam Deck"))))
            {
                Assert.False(streams.HasChecked);
                await streams.Poll();
                Assert.True(streams.HasChecked);
                Assert.Equal(mia, streams.Active.ProfileId);
            }
        }

        [Fact]
        public async Task DoesNotOfferToEndTheStreamWithoutAConnection()
        {
            var store = new StreamDeviceStore(folder);
            using (var streams = new StreamDevices(store, Dispatcher.CurrentDispatcher,
                (p, t, pin, ct) => Task.FromResult(new StreamResult(StreamStatus.Connected, "deck"))))
            {
                var checks = 0;
                streams.Checked += () => checks++;
                await streams.Poll();
                Assert.Equal(1, checks);
                Assert.False(streams.Streaming);
                Assert.Equal(StreamStatus.NotConfigured, streams.Status);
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

        [Fact]
        public async Task RememberedDevicesFollowTheSetupRowsInTheirOwnSection()
        {
            var result = new StreamResult(StreamStatus.Connected, "deck", "Steam Deck");
            using (var streams = new StreamDevices(ConfiguredStore(), Dispatcher.CurrentDispatcher, (p, t, pin, ct) => Task.FromResult(result)))
            {
                var settings = new StreamingSettings(streams, page => { });
                var bound = new List<int>();
                Assert.Equal(new[] { "Setup", "Devices" }, settings.Group.Sections.Select(s => s.Name));
                Assert.False(settings.Group.Sections[1].ShowsHeader);
                Assert.Equal(3, settings.Group.Rows.Count);

                await streams.Poll();
                settings.AddDevices((row, index) => bound.Add(index));

                Assert.Equal(new[] { 3 }, bound);
                Assert.True(settings.Group.Sections[1].ShowsHeader);
                Assert.Equal(settings.Group.Sections[1].Rows[0], settings.Group.Rows[3]);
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
