using System;
using System.Collections.ObjectModel;

namespace Nagi.Core
{
    public sealed class StreamingSettings
    {
        private readonly StreamDevices streams;
        private readonly Action<SettingsGroup> open;
        private readonly ObservableCollection<SettingRow> rows = new ObservableCollection<SettingRow>();

        public StreamingSettings(StreamDevices streams, Action<SettingsGroup> open)
        {
            this.streams = streams;
            this.open = open;
            Group = new SettingsGroup("Streaming", rows);
            var status = SettingRow.Info("Connection", null, StatusText);
            status.Explain = settings => NeedsSetup(streams.Status)
                ? "Set up Vibepollo in the Nagi Core desktop add-on settings." : null;
            rows.Add(status);
        }

        public SettingsGroup Group { get; }

        public void AddDevices(Action<SettingRow, int> bind)
        {
            while (rows.Count - 1 < streams.Devices.Count)
            {
                var device = streams.Devices[rows.Count - 1];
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
            return new SettingsGroup(device.Id, new[] { look, size }, () => device.Label);
        }

        private string StatusText() => streams.Active == null ? StatusOf(streams.Status)
            : Words.Say("Streaming to {0}", streams.Active.Label);

        private static bool NeedsSetup(StreamStatus status) => status == StreamStatus.NotConfigured ||
            status == StreamStatus.TokenRejected || status == StreamStatus.CertificateRejected;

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
