using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Nagi.Core
{
    public enum PadConnection { Unknown, Bluetooth, Adapter, Usb }

    public sealed class PadReading
    {
        public string Name { get; set; }

        public PadConnection Connection { get; set; }

        // Only when the source gives a real percentage; a level is never turned into one.
        public int Percent { get; set; } = -1;

        // 0 empty, 1 low, 2 medium, 3 full.
        public int Level { get; set; } = -1;

        // The source's own steps as 0..1 (the wireless adapter's capacity ratio).
        public double Fraction { get; set; } = -1;

        public bool Charging { get; set; }

        public string Source { get; set; }

        public bool Exact => Percent >= 0;

        public int Cells
        {
            get
            {
                if (Exact) return Percent < 5 ? 0 : Math.Min(4, (Percent + 24) / 25);
                if (Fraction >= 0) return (int)Math.Round(Math.Max(0, Math.Min(1, Fraction)) * 4, MidpointRounding.AwayFromZero);
                return Level >= 3 ? 4 : Level == 2 ? 2 : Level == 1 ? 1 : 0;
            }
        }

        public bool Low => Exact ? Percent <= 20 : Level >= 0 && Level <= 1;

        public string ChargeText
        {
            get
            {
                if (Exact) return Words.Say("NagiCoreTextPercent", Percent);
                switch (Level)
                {
                    case 3: return Words.Say("NagiCoreTextHigh");
                    case 2: return Words.Say("NagiCoreTextMedium");
                    case 1: return Words.Say("NagiCoreTextLow");
                    default: return Words.Say("NagiCoreTextAlmostEmpty");
                }
            }
        }

        public string ConnectionText
        {
            get
            {
                switch (Connection)
                {
                    case PadConnection.Bluetooth: return "Bluetooth";
                    case PadConnection.Adapter: return Words.Say("NagiCoreTextWirelessAdapter");
                    case PadConnection.Usb: return "USB";
                    default: return Words.Say("NagiCoreTextConnected");
                }
            }
        }

        public static int LevelOf(int percent) => percent > 66 ? 3 : percent > 33 ? 2 : percent > 10 ? 1 : 0;

        public bool SameAs(PadReading other) =>
            other != null && other.Name == Name && other.Connection == Connection && other.Percent == Percent && other.Level == Level &&
            other.Cells == Cells && other.Charging == Charging;

        public override string ToString() => (Name ?? "Controller") + ", " + ConnectionText + ", " + ChargeText + (Charging ? ", charging" : "") + " (" + Source + ")";
    }

    // The battery bytes of the pads' own input reports, as every open driver reads them.
    public static class PadReports
    {
        public const ushort Sony = 0x054C;
        public const ushort Nintendo = 0x057E;

        public static bool IsDualSense(ushort product) => product == 0x0CE6 || product == 0x0DF2;

        public static bool IsDualShock4(ushort product) => product == 0x05C4 || product == 0x09CC;

        public static bool IsSwitchPad(ushort product) => product == 0x2009 || product == 0x2006 || product == 0x2007;

        public static string SwitchName(ushort product) => product == 0x2009 ? "Pro Controller" : "Joy-Con";

        public static PadReading DualSense(byte[] report, bool bluetooth)
        {
            var at = report == null || report.Length == 0 ? -1 : report[0] == 0x01 && !bluetooth ? 53 : report[0] == 0x31 ? 54 : -1;
            if (at < 0 || at >= report.Length) return null;
            int status = report[at], level = status & 0x0F, state = status >> 4;
            var percent = state == 2 ? 100 : Math.Min(100, level * 10 + 5);
            return new PadReading
            {
                Name = "DualSense", Percent = percent, Level = PadReading.LevelOf(percent), Charging = state == 1,
                Connection = bluetooth ? PadConnection.Bluetooth : PadConnection.Usb, Source = "pad report"
            };
        }

        public static PadReading DualShock4(byte[] report, bool bluetooth)
        {
            var at = report == null || report.Length == 0 ? -1 : report[0] == 0x01 && !bluetooth ? 30 : report[0] == 0x11 ? 32 : -1;
            if (at < 0 || at >= report.Length) return null;
            int status = report[at], level = status & 0x0F;
            var cable = (status & 0x10) != 0;
            var percent = Math.Min(100, cable ? level * 10 : (level + 1) * 10);
            return new PadReading
            {
                Name = "DualShock 4", Percent = percent, Level = PadReading.LevelOf(percent), Charging = cable && level < 11,
                Connection = bluetooth ? PadConnection.Bluetooth : PadConnection.Usb, Source = "pad report"
            };
        }

        // Byte 2's high nibble: the battery in steps of two (8 full, 6 medium, 4 low, 2 critical, 0 empty), and bit 0 of
        // it while charging.
        public static PadReading Switch(byte[] report, ushort product)
        {
            if (report == null || report.Length < 3 || (report[0] != 0x30 && report[0] != 0x21)) return null;
            var nibble = report[2] >> 4;
            var step = Math.Min(4, nibble >> 1);
            return new PadReading
            {
                Name = SwitchName(product), Level = step >= 4 ? 3 : step == 3 ? 2 : step == 2 ? 1 : 0,
                Charging = (nibble & 1) != 0, Connection = PadConnection.Bluetooth, Source = "pad report"
            };
        }
    }

    public static class PadChoice
    {
        private static readonly Regex PadName = new Regex(
            @"xbox|controller|gamepad|8bitdo|dualsense|dualshock|pro controller|joy-con", RegexOptions.IgnoreCase);

        public static bool LooksLikePad(string name) => !string.IsNullOrWhiteSpace(name) && PadName.IsMatch(name);

        // XInput battery types: 0 disconnected (virtual pads say this), 1 wired, 2 alkaline, 3 NiMH, 255 unknown.
        public static bool HasCharge(byte type) => type == 2 || type == 3;

        public static int FirstChargedSlot(IList<byte> types)
        {
            if (types == null) return -1;
            for (var i = 0; i < types.Count; i++)
            {
                if (HasCharge(types[i])) return i;
            }

            return -1;
        }

        public static PadReading XInput(byte level) =>
            new PadReading { Name = "Controller", Level = Math.Min(3, (int)level), Source = "XInput" };

        // Windows.Gaming.Input's capacities are steps (a full pad on the adapter reads 1000 of 1000), so they give a
        // level and cells, never a percentage. Status: 0 not present, 1 discharging, 2 idle, 3 charging. A pad on a cable counts
        // only while it charges: virtual pads report a full wired battery.
        public static PadReading GamingInput(string name, bool wireless, int status, int remaining, int full)
        {
            if (status == 0 || full <= 0 || remaining < 0) return null;
            if (!wireless && status != 3) return null;
            var fraction = Math.Max(0, Math.Min(1, (double)remaining / full));
            return new PadReading
            {
                Name = string.IsNullOrWhiteSpace(name) ? "Controller" : name, Fraction = fraction,
                Level = PadReading.LevelOf((int)Math.Round(fraction * 100)), Charging = status == 3,
                Connection = wireless ? PadConnection.Adapter : PadConnection.Usb, Source = "Windows.Gaming.Input"
            };
        }
    }
}
