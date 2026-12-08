using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace Nagi.Core
{
    // Nagi settings > Streaming > HTTPS port and Vibepollo token: Playnite's own text entry, then a read of Vibepollo's
    // client list before anything is kept. A failed check leaves the saved connection as it was. The token is never logged.
    public sealed class StreamSetup
    {
        private readonly StreamDevices streams;
        private readonly Func<string, string, string, string> ask;
        private readonly Func<string, bool> trust;
        private readonly Action<SettingRow> refresh;
        private readonly Func<int, string, string, CancellationToken, Task<StreamResult>> read;

        public StreamSetup(StreamDevices streams, Func<string, string, string, string> ask, Func<string, bool> trust, Action<SettingRow> refresh,
            Func<int, string, string, CancellationToken, Task<StreamResult>> read = null)
        {
            this.streams = streams;
            this.ask = ask;
            this.trust = trust;
            this.refresh = refresh;
            this.read = read ?? VibepolloClient.Read;
        }

        public async Task EnterToken(SettingRow row)
        {
            var token = ask(Words.Say("An API token from Vibepollo's web UI with GET access to /api/clients/list and POST access to /api/apps/close. It stays on this PC, sealed for your Windows account."),
                row.Label, "")?.Trim();
            if (string.IsNullOrEmpty(token)) return;
            if (!VibepolloClient.ValidToken(token))
            {
                row.Say("Not a Vibepollo token");
                return;
            }

            var saved = streams.SavedConnection();
            await Connect(row, saved.Port, token, saved.Pin);
        }

        public async Task EnterPort(SettingRow row)
        {
            var saved = streams.SavedConnection();
            var typed = ask(Words.Say("Vibepollo's local HTTPS port, 47990 unless you changed it in Vibepollo."), row.Label,
                saved.Port.ToString(CultureInfo.InvariantCulture))?.Trim();
            if (string.IsNullOrEmpty(typed)) return;
            if (!int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port < 1 || port > 65535)
            {
                row.Say("Not a port number");
                return;
            }

            if (port != saved.Port) await ChangePort(row, saved, port);
        }

        public Task ResetPort(SettingRow row)
        {
            var saved = streams.SavedConnection();
            return saved.Port == VibepolloClient.DefaultPort ? Task.CompletedTask : ChangePort(row, saved, VibepolloClient.DefaultPort);
        }

        public async Task RemoveToken(SettingRow row)
        {
            await Save(row, new StreamConnection { Port = streams.SavedConnection().Port });
            NagiLog.Info("Streaming: Vibepollo token removed");
        }

        private async Task ChangePort(SettingRow row, StreamConnection saved, int port)
        {
            var token = Secret.Unprotect(saved.ProtectedToken, SecretPurpose.Vibepollo);
            if (!VibepolloClient.ValidToken(token))
            {
                await Save(row, new StreamConnection { Port = port });
                NagiLog.Info("Streaming: Vibepollo port set to " + port);
                return;
            }

            await Connect(row, port, token, saved.Pin);
        }

        private async Task Connect(SettingRow row, int port, string token, string pin)
        {
            row.Say("Checking…");
            var result = await read(port, token, pin, CancellationToken.None);
            if (result.Status == StreamStatus.CertificateRejected && !string.IsNullOrEmpty(result.Fingerprint))
            {
                if (!trust(VibepolloClient.Grouped(result.Fingerprint)))
                {
                    row.Say("Certificate not trusted");
                    NagiLog.Info("Streaming: Vibepollo's certificate was not trusted; nothing was saved");
                    return;
                }

                pin = result.Fingerprint;
                row.Say("Checking…");
                result = await read(port, token, pin, CancellationToken.None);
            }

            if (!result.ReadClientList)
            {
                row.Say(StreamingSettings.StatusOf(result.Status));
                NagiLog.Info("Streaming: Vibepollo check failed (" + result.Status + "); the saved connection stays");
                return;
            }

            await Save(row, new StreamConnection { Port = port, Pin = pin, ProtectedToken = Secret.Protect(token, SecretPurpose.Vibepollo) });
            NagiLog.Info("Streaming: Vibepollo connection saved on port " + port);
        }

        private async Task Save(SettingRow row, StreamConnection connection)
        {
            try
            {
                await streams.SaveConnection(connection);
                refresh(row);
            }
            catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException)
            {
                NagiLog.Error("Streaming: the Vibepollo connection could not be saved", error);
                row.Say("Nagi could not save the Vibepollo connection.");
            }
        }
    }
}
