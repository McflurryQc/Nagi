using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Nagi.Core
{
    public sealed class StreamingSettings
    {
        private readonly StreamDevices streams;
        private readonly Action<SettingsGroup> open;
        private readonly ObservableCollection<SettingRow> devices = new ObservableCollection<SettingRow>();
        private readonly SettingRow[] setup;

        public StreamingSettings(StreamDevices streams, Action<SettingsGroup> open)
        {
            this.streams = streams;
            this.open = open;
            var status = SettingRow.Info("NagiCoreTextConnection", null, StatusText);
            status.Explain = settings => Explanation(streams.Status);
            Port = SettingRow.Entry("NagiCoreTextHTTPSPort", "NagiCoreTextStreamingHTTPSPortDescription",
                s => streams.SavedConnection().Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                s => streams.SavedConnection().Port != VibepolloClient.DefaultPort, s => ResetPort?.Invoke());
            Port.ActionLabel = () => "NagiCoreTextChange";
            Token = SettingRow.Entry("NagiCoreTextVibepolloToken", "NagiCoreTextStreamingVibepolloTokenDescription",
                s => TokenText(), s => !string.IsNullOrEmpty(streams.SavedConnection().ProtectedToken), s => RemoveToken?.Invoke());
            setup = new[] { status, Port, Token };
            Group = new SettingsGroup("NagiCoreTextStreaming", new SettingsSection("NagiCoreTextSetup", setup),
                new SettingsSection("NagiCoreTextDevices", devices));
        }

        public SettingsGroup Group { get; }

        public SettingRow Port { get; }

        public SettingRow Token { get; }

        public Action ResetPort { get; set; }

        public Action RemoveToken { get; set; }

        public Func<IReadOnlyList<ProfileRecord>> Profiles { get; set; }

        public void AddDevices(Action<SettingRow, int> bind)
        {
            while (devices.Count < streams.Devices.Count)
            {
                var device = streams.Devices[devices.Count];
                var row = SettingRow.ActionRow(() => device.Label, () => streams.Active == device ? "NagiCoreTextNow" : null,
                    () => open(DeviceGroup(device)));
                bind(row, setup.Length + devices.Count);
                devices.Add(row);
            }
        }

        private SettingsGroup DeviceGroup(StreamDevice device)
        {
            var look = SettingRow.Switch("NagiCoreTextStreamLook", "NagiCoreTextStreamingStreamLookDescription",
                s => device.StreamLook, (s, v) => { })
                .UseDeviceValue(false, value => streams.SetPreference(() => device.StreamLook = (bool)value));
            var size = SettingRow.Choice<CoverSize?>("NagiCoreTextCoverSize", "NagiCoreTextStreamingCoverSizeDescription",
                s => device.CoverSize, (s, v) => { }, new SettingOption(null, "NagiCoreTextAsInLibrarySettings"),
                new SettingOption(CoverSize.Small, "NagiCoreTextSmall"), new SettingOption(CoverSize.Medium, "NagiCoreTextMedium"),
                new SettingOption(CoverSize.Large, "NagiCoreTextLarge"))
                .UseDeviceValue(null, value => streams.SetPreference(() => device.CoverSize = (CoverSize?)value));
            var rows = new List<SettingRow> { look, size };
            var profiles = Profiles?.Invoke() ?? new ProfileRecord[0];
            if (profiles.Count >= 2)
            {
                var options = new[] { new SettingOption(null, "NagiCoreTextAsk") }
                    .Concat(profiles.Select(p => new SettingOption(p.Id, p.Name, () => p.Name))).ToArray();
                rows.Add(SettingRow.Choice<Guid?>("NagiCoreTextProfile", "NagiCoreTextStreamingProfileDescription",
                        s => profiles.Any(p => p.Id == device.ProfileId) ? device.ProfileId : null, (s, v) => { }, options)
                    .UseDeviceValue(null, value => streams.SetPreference(() => device.ProfileId = (Guid?)value)));
            }

            return new SettingsGroup(device.Id, rows, () => device.Label);
        }

        private string StatusText() => streams.Active == null ? StatusOf(streams.Status)
            : Words.Say("NagiCoreTextStreamingTo0", streams.Active.Label);

        private string TokenText()
        {
            var token = Secret.Unprotect(streams.SavedConnection().ProtectedToken, SecretPurpose.Vibepollo);
            return string.IsNullOrEmpty(token) ? "NagiCoreTextNoToken" : Words.Say("NagiCoreTextTokenAdded0", Secret.LastFour(token));
        }

        public static string Explanation(StreamStatus status)
        {
            switch (status)
            {
                case StreamStatus.NotConfigured: return "NagiCoreTextCreateAnAPITokenInVibepollosWebUIThenEnterItIn";
                case StreamStatus.TokenRejected: return "NagiCoreTextEnterANewTokenInVibepolloTokenBelow";
                case StreamStatus.CertificateRejected: return "NagiCoreTextEnterTheTokenAgainInVibepolloTokenBelowToCheckVibepollosCertificate";
                default: return null;
            }
        }

        public static string StatusOf(StreamStatus status)
        {
            switch (status)
            {
                case StreamStatus.NotConfigured: return "NagiCoreTextSetupNeeded";
                case StreamStatus.Checking: return "NagiCoreTextCheckingVibepollo";
                case StreamStatus.Offline: return "NagiCoreTextNotStreaming";
                case StreamStatus.Multiple: return "NagiCoreTextMultipleDevicesConnected";
                case StreamStatus.UnknownDevice: return "NagiCoreTextStreamingDeviceCouldNotBeIdentified";
                case StreamStatus.TokenRejected: return "NagiCoreTextVibepolloRejectedTheToken";
                case StreamStatus.CertificateRejected: return "NagiCoreTextVibepolloCertificateNeedsChecking";
                case StreamStatus.InvalidResponse: return "NagiCoreTextVibepolloClientListCouldNotBeRead";
                default: return "NagiCoreTextVibepolloIsUnavailable";
            }
        }
    }
}
