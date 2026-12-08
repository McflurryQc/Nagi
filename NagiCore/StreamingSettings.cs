using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Nagi.Core
{
    public sealed class StreamingSettings
    {
        private const int Head = 3;
        private readonly StreamDevices streams;
        private readonly Action<SettingsGroup> open;
        private readonly ObservableCollection<SettingRow> rows = new ObservableCollection<SettingRow>();

        public StreamingSettings(StreamDevices streams, Action<SettingsGroup> open)
        {
            this.streams = streams;
            this.open = open;
            Group = new SettingsGroup("Streaming", rows);
            var status = SettingRow.Info("Connection", null, StatusText);
            status.Explain = settings => Explanation(streams.Status);
            Port = SettingRow.Entry("HTTPS port", "Vibepollo's local HTTPS port.",
                s => streams.SavedConnection().Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                s => streams.SavedConnection().Port != VibepolloClient.DefaultPort, s => ResetPort?.Invoke());
            Port.ActionLabel = () => "Change";
            Token = SettingRow.Entry("Vibepollo token", "An API token with GET access to /api/clients/list and POST access to /api/apps/close.",
                s => TokenText(), s => !string.IsNullOrEmpty(streams.SavedConnection().ProtectedToken), s => RemoveToken?.Invoke());
            rows.Add(status);
            rows.Add(Port);
            rows.Add(Token);
        }

        public SettingsGroup Group { get; }

        public SettingRow Port { get; }

        public SettingRow Token { get; }

        public Action ResetPort { get; set; }

        public Action RemoveToken { get; set; }

        public Func<IReadOnlyList<ProfileRecord>> Profiles { get; set; }

        public void AddDevices(Action<SettingRow, int> bind)
        {
            while (rows.Count - Head < streams.Devices.Count)
            {
                var device = streams.Devices[rows.Count - Head];
                var row = SettingRow.ActionRow(() => device.Label, () => streams.Active == device ? "Now" : null,
                    () => open(DeviceGroup(device)));
                bind(row, rows.Count);
                rows.Add(row);
            }
        }

        private SettingsGroup DeviceGroup(StreamDevice device)
        {
            var look = SettingRow.Switch("Stream look", "Use Performance mode while this device is streaming.",
                s => device.StreamLook, (s, v) => { })
                .UseDeviceValue(false, value => streams.SetPreference(() => device.StreamLook = (bool)value));
            var size = SettingRow.Choice<CoverSize?>("Cover size", "Use this cover size in Library while this device is streaming.",
                s => device.CoverSize, (s, v) => { }, new SettingOption(null, "As in Library settings"),
                new SettingOption(CoverSize.Small, "Small"), new SettingOption(CoverSize.Medium, "Medium"),
                new SettingOption(CoverSize.Large, "Large"))
                .UseDeviceValue(null, value => streams.SetPreference(() => device.CoverSize = (CoverSize?)value));
            var rows = new List<SettingRow> { look, size };
            var profiles = Profiles?.Invoke() ?? new ProfileRecord[0];
            if (profiles.Count >= 2)
            {
                var options = new[] { new SettingOption(null, "Ask") }
                    .Concat(profiles.Select(p => new SettingOption(p.Id, p.Name, () => p.Name))).ToArray();
                rows.Add(SettingRow.Choice<Guid?>("Profile", "Sign in this profile when Playnite starts while this device is streaming.",
                        s => profiles.Any(p => p.Id == device.ProfileId) ? device.ProfileId : null, (s, v) => { }, options)
                    .UseDeviceValue(null, value => streams.SetPreference(() => device.ProfileId = (Guid?)value)));
            }

            return new SettingsGroup(device.Id, rows, () => device.Label);
        }

        private string StatusText() => streams.Active == null ? StatusOf(streams.Status)
            : Words.Say("Streaming to {0}", streams.Active.Label);

        private string TokenText()
        {
            var token = Secret.Unprotect(streams.SavedConnection().ProtectedToken, SecretPurpose.Vibepollo);
            return string.IsNullOrEmpty(token) ? "No token" : Words.Say("Token added ({0})", Secret.LastFour(token));
        }

        public static string Explanation(StreamStatus status)
        {
            switch (status)
            {
                case StreamStatus.NotConfigured: return "Create an API token in Vibepollo's web UI, then enter it in Vibepollo token below.";
                case StreamStatus.TokenRejected: return "Enter a new token in Vibepollo token below.";
                case StreamStatus.CertificateRejected: return "Enter the token again in Vibepollo token below to check Vibepollo's certificate.";
                default: return null;
            }
        }

        public static string StatusOf(StreamStatus status)
        {
            switch (status)
            {
                case StreamStatus.NotConfigured: return "Setup needed";
                case StreamStatus.Checking: return "Checking Vibepollo…";
                case StreamStatus.Offline: return "Not streaming";
                case StreamStatus.Multiple: return "Multiple devices connected";
                case StreamStatus.UnknownDevice: return "Streaming device could not be identified";
                case StreamStatus.TokenRejected: return "Vibepollo rejected the token";
                case StreamStatus.CertificateRejected: return "Vibepollo certificate needs checking";
                case StreamStatus.InvalidResponse: return "Vibepollo client list could not be read";
                default: return "Vibepollo is unavailable";
            }
        }
    }
}
