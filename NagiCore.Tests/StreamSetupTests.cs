using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Threading;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class StreamSetupTests : IDisposable
    {
        private const string SavedToken = "saved-fixture-token";
        private readonly string folder = Path.Combine(Path.GetTempPath(), "nagi-stream-setup-tests-" + Guid.NewGuid().ToString("N"));
        private readonly List<(int Port, string Token, string Pin)> checks = new List<(int, string, string)>();
        private readonly Queue<StreamResult> answers = new Queue<StreamResult>();
        private readonly SettingRow row = SettingRow.Entry("Vibepollo token", "", s => "", s => false, s => { });
        private string typed;
        private bool trusts;
        private string shownFingerprint;

        public StreamSetupTests() => Words.Use("en");

        [Theory]
        [InlineData(StreamStatus.TokenRejected, "Vibepollo rejected the token")]
        [InlineData(StreamStatus.Unavailable, "Vibepollo is unavailable")]
        [InlineData(StreamStatus.InvalidResponse, "Vibepollo client list could not be read")]
        public async Task AFailedCheckKeepsTheSavedConnection(StreamStatus status, string said)
        {
            using (var streams = Streams(Saved(port: 47990, pin: "PIN")))
            {
                typed = "new-token";
                answers.Enqueue(new StreamResult(status));
                await Setup(streams).EnterToken(row);
                Assert.Equal(said, row.ValueText);
                var saved = streams.SavedConnection();
                Assert.Equal(SavedToken, Secret.Unprotect(saved.ProtectedToken, SecretPurpose.Vibepollo));
                Assert.Equal("PIN", saved.Pin);
            }
        }

        [Fact]
        public async Task AnAcceptedTokenIsSavedWithThePortAndPin()
        {
            using (var streams = Streams(Saved(port: 48000, pin: "PIN")))
            {
                typed = " new-token ";
                answers.Enqueue(new StreamResult(StreamStatus.Offline));
                await Setup(streams).EnterToken(row);
                Assert.Equal((48000, "new-token", "PIN"), Assert.Single(checks));
                var saved = streams.SavedConnection();
                Assert.Equal("new-token", Secret.Unprotect(saved.ProtectedToken, SecretPurpose.Vibepollo));
                Assert.Equal(48000, saved.Port);
                Assert.Equal("PIN", saved.Pin);
                Assert.DoesNotContain("new-token", File.ReadAllText(Path.Combine(folder, "stream-connection.json")));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AnUntrustedCertificateIsKeptOnlyOnceThePlayerTrustsIt(bool trusted)
        {
            using (var streams = Streams(new StreamConnection()))
            {
                typed = "new-token";
                trusts = trusted;
                answers.Enqueue(new StreamResult(StreamStatus.CertificateRejected, fingerprint: "626AEE49C5FC"));
                answers.Enqueue(new StreamResult(StreamStatus.Offline));
                await Setup(streams).EnterToken(row);
                Assert.Equal("626A EE49 C5FC", shownFingerprint);
                var saved = streams.SavedConnection();
                if (trusted)
                {
                    Assert.Equal((47990, "new-token", "626AEE49C5FC"), checks[1]);
                    Assert.Equal("626AEE49C5FC", saved.Pin);
                    Assert.Equal("new-token", Secret.Unprotect(saved.ProtectedToken, SecretPurpose.Vibepollo));
                }
                else
                {
                    Assert.Single(checks);
                    Assert.Equal("Certificate not trusted", row.ValueText);
                    Assert.True(string.IsNullOrEmpty(saved.ProtectedToken));
                }
            }
        }

        [Fact]
        public async Task ANewPortIsCheckedWithTheSavedToken()
        {
            using (var streams = Streams(Saved(port: 47990, pin: "PIN")))
            {
                var setup = Setup(streams);
                typed = "port";
                await setup.EnterPort(row);
                Assert.Equal("Not a port number", row.ValueText);
                Assert.Empty(checks);

                typed = "48000";
                answers.Enqueue(new StreamResult(StreamStatus.Offline));
                await setup.EnterPort(row);
                Assert.Equal((48000, SavedToken, "PIN"), Assert.Single(checks));
                Assert.Equal(48000, streams.SavedConnection().Port);

                answers.Enqueue(new StreamResult(StreamStatus.Offline));
                await setup.ResetPort(row);
                Assert.Equal(47990, streams.SavedConnection().Port);
            }
        }

        [Fact]
        public async Task RemovingTheTokenKeepsThePortAndForgetsTheCertificate()
        {
            using (var streams = Streams(Saved(port: 48000, pin: "PIN")))
            {
                await Setup(streams).RemoveToken(row);
                var saved = streams.SavedConnection();
                Assert.True(string.IsNullOrEmpty(saved.ProtectedToken));
                Assert.Null(saved.Pin);
                Assert.Equal(48000, saved.Port);
            }
        }

        [Fact]
        public void FingerprintsReadInGroupsOfFour() =>
            Assert.Equal("626A EE49 C5", VibepolloClient.Grouped("626AEE49C5"));

        private StreamConnection Saved(int port, string pin) =>
            new StreamConnection { Port = port, Pin = pin, ProtectedToken = Secret.Protect(SavedToken, SecretPurpose.Vibepollo) };

        private StreamDevices Streams(StreamConnection saved)
        {
            var store = new StreamDeviceStore(folder);
            store.WriteConnection(saved);
            return new StreamDevices(store, Dispatcher.CurrentDispatcher, (p, t, pin, ct) => Task.FromResult(new StreamResult(StreamStatus.Offline)));
        }

        private StreamSetup Setup(StreamDevices streams) => new StreamSetup(streams, (prompt, caption, prefill) => typed,
            fingerprint =>
            {
                shownFingerprint = fingerprint;
                return trusts;
            }, r => { }, (port, token, pin, ct) =>
            {
                checks.Add((port, token, pin));
                return Task.FromResult(answers.Dequeue());
            });

        public void Dispose()
        {
            if (!Directory.Exists(folder)) return;
            foreach (var path in Directory.GetFiles(folder)) File.Delete(path);
            Directory.Delete(folder);
        }
    }
}
