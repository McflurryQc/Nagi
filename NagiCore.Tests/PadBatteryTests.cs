using System.Linq;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class PadBatteryTests
    {
        [Theory]
        [InlineData(100, 4)]
        [InlineData(76, 4)]
        [InlineData(75, 3)]
        [InlineData(50, 2)]
        [InlineData(26, 2)]
        [InlineData(15, 1)]
        [InlineData(5, 1)]
        [InlineData(4, 0)]
        public void APercentFillsAQuarterPerCell(int percent, int cells)
        {
            Assert.Equal(cells, new PadReading { Percent = percent, Level = PadReading.LevelOf(percent) }.Cells);
        }

        [Theory]
        [InlineData(3, 4)]
        [InlineData(2, 2)]
        [InlineData(1, 1)]
        [InlineData(0, 0)]
        public void ALevelFillsItsCells(int level, int cells)
        {
            Assert.Equal(cells, new PadReading { Level = level }.Cells);
        }

        [Fact]
        public void TheAdaptersFractionFillsCells()
        {
            Assert.Equal(4, PadChoice.GamingInput("Xbox Wireless Controller", true, 1, 1000, 1000).Cells);
            Assert.Equal(2, PadChoice.GamingInput("Xbox Wireless Controller", true, 1, 500, 1000).Cells);
        }

        [Fact]
        public void LowIsTwentyPercentOrTheTwoLowestLevels()
        {
            Assert.True(new PadReading { Percent = 15, Level = 1 }.Low);
            Assert.True(new PadReading { Percent = 20, Level = 1 }.Low);
            Assert.False(new PadReading { Percent = 21, Level = 1 }.Low);
            Assert.True(new PadReading { Level = 1 }.Low);
            Assert.True(new PadReading { Level = 0 }.Low);
            Assert.False(new PadReading { Level = 2 }.Low);
        }

        [Fact]
        public void APercentIsShownOnlyWhenTheSourceGivesOne()
        {
            Assert.Equal("75%", new PadReading { Percent = 75, Level = 3 }.ChargeText);
            Assert.Equal("High", new PadReading { Level = 3 }.ChargeText);
            Assert.Equal("Medium", new PadReading { Level = 2 }.ChargeText);
            Assert.Equal("Low", new PadReading { Level = 1 }.ChargeText);
            Assert.Equal("Almost empty", new PadReading { Level = 0 }.ChargeText);
            Assert.Equal("Medium", PadChoice.GamingInput(null, true, 1, 500, 1000).ChargeText);
        }

        [Fact]
        public void ConnectionsReadPlainly()
        {
            Assert.Equal("Bluetooth", new PadReading { Connection = PadConnection.Bluetooth }.ConnectionText);
            Assert.Equal("Wireless adapter", new PadReading { Connection = PadConnection.Adapter }.ConnectionText);
            Assert.Equal("USB", new PadReading { Connection = PadConnection.Usb }.ConnectionText);
            Assert.Equal("Connected", new PadReading().ConnectionText);
        }

        [Fact]
        public void TheAdapterReportsChargingAndNoPadAtAll()
        {
            var charging = PadChoice.GamingInput("Xbox Wireless Controller", true, 3, 750, 1000);
            Assert.True(charging.Charging);
            Assert.Equal(PadConnection.Adapter, charging.Connection);
            Assert.False(charging.Exact);
            Assert.Null(PadChoice.GamingInput("Xbox Wireless Controller", true, 0, 0, 0));
            Assert.Null(PadChoice.GamingInput("Xbox 360 Controller for Windows", false, 2, 1000, 1000));
            var cable = PadChoice.GamingInput("Xbox Wireless Controller", false, 3, 500, 1000);
            Assert.Equal(PadConnection.Usb, cable.Connection);
            Assert.True(cable.Charging);
        }

        [Fact]
        public void DualSenseReportsOverUsbAndBluetooth()
        {
            var usb = new byte[64];
            usb[0] = 0x01;
            usb[53] = 0x07;
            var reading = PadReports.DualSense(usb, false);
            Assert.Equal(75, reading.Percent);
            Assert.False(reading.Charging);
            Assert.Equal(PadConnection.Usb, reading.Connection);

            var bluetooth = new byte[78];
            bluetooth[0] = 0x31;
            bluetooth[54] = 0x13;
            reading = PadReports.DualSense(bluetooth, true);
            Assert.Equal(35, reading.Percent);
            Assert.True(reading.Charging);
            Assert.Equal(PadConnection.Bluetooth, reading.Connection);

            usb[53] = 0x2A;
            Assert.Equal(100, PadReports.DualSense(usb, false).Percent);
        }

        [Fact]
        public void DualShock4ReportsOnBatteryAndOnTheCable()
        {
            var usb = new byte[64];
            usb[0] = 0x01;
            usb[30] = 0x05;
            var reading = PadReports.DualShock4(usb, false);
            Assert.Equal(60, reading.Percent);
            Assert.False(reading.Charging);

            usb[30] = 0x15;
            reading = PadReports.DualShock4(usb, false);
            Assert.Equal(50, reading.Percent);
            Assert.True(reading.Charging);

            usb[30] = 0x1B;
            Assert.False(PadReports.DualShock4(usb, false).Charging);

            var bluetooth = new byte[547];
            bluetooth[0] = 0x11;
            bluetooth[32] = 0x01;
            Assert.Equal(20, PadReports.DualShock4(bluetooth, true).Percent);
        }

        [Fact]
        public void OtherReportsAreNotReadAsABattery()
        {
            var report = new byte[64];
            report[0] = 0x05;
            Assert.Null(PadReports.DualSense(report, false));
            Assert.Null(PadReports.DualShock4(report, false));
            Assert.Null(PadReports.Switch(report, 0x2009));
            Assert.Null(PadReports.DualSense(new byte[0], false));
        }

        [Fact]
        public void SwitchPadsGiveALevelNotAPercent()
        {
            var report = new byte[49];
            report[0] = 0x30;
            report[2] = 0x80;
            var full = PadReports.Switch(report, 0x2009);
            Assert.Equal("Pro Controller", full.Name);
            Assert.False(full.Exact);
            Assert.Equal(4, full.Cells);
            Assert.False(full.Charging);

            report[2] = 0x50;
            var low = PadReports.Switch(report, 0x2006);
            Assert.Equal("Joy-Con", low.Name);
            Assert.Equal(1, low.Cells);
            Assert.True(low.Low);
            Assert.True(low.Charging);
        }

        [Theory]
        [InlineData("Xbox Wireless Controller", true)]
        [InlineData("DualSense Wireless Controller", true)]
        [InlineData("8BitDo Ultimate", true)]
        [InlineData("Pro Controller", true)]
        [InlineData("WH-1000XM5", false)]
        [InlineData("", false)]
        public void OnlyPadsCountAmongBluetoothDevices(string name, bool pad)
        {
            Assert.Equal(pad, PadChoice.LooksLikePad(name));
        }

        [Fact]
        public void AVirtualOrWiredPadIsLookedPast()
        {
            Assert.Equal(1, PadChoice.FirstChargedSlot(new byte[] { 0, 2, 0, 0 }));
            Assert.Equal(2, PadChoice.FirstChargedSlot(new byte[] { 1, 0, 3, 0 }));
            Assert.Equal(-1, PadChoice.FirstChargedSlot(new byte[] { 1, 0, 0, 255 }));
        }

        [Fact]
        public void ControllerBatteryIsOnAndFollowsClockInTopBar()
        {
            Assert.True(new NagiSettings().ControllerBattery);
            var topBar = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Top bar").Rows.Select(r => r.Label).ToList();
            Assert.Equal(topBar.IndexOf("Clock") + 1, topBar.IndexOf("Controller battery"));
            Assert.True(topBar.IndexOf("Clock") > 0);
        }

        [Fact]
        public void TheOpenCardOffersClose()
        {
            var hints = HintSets.For(HintPlace.TopBarCard, ButtonStyle.Xbox);
            Assert.Equal("Close", Assert.Single(hints).Label);
        }

        [Fact]
        public void TheCardSaysChargingAfterTheCharge()
        {
            var shown = new ControllerBatteryShown();
            shown.Show(new PadReading { Name = "DualShock 4", Percent = 50, Level = 2, Charging = true, Connection = PadConnection.Usb });
            Assert.Equal("50% · Charging", shown.ChargeText);
            Assert.False(shown.Low);
            shown.Show(new PadReading { Percent = 15, Level = 1 });
            Assert.True(shown.Low);
            Assert.Equal("Controller", shown.Name);
            shown.IsOpen = true;
            shown.Hide();
            Assert.False(shown.IsOpen);
            Assert.False(shown.Visible);
        }

        [Fact]
        public void XInputGivesALevelWithoutAName()
        {
            var reading = PadChoice.XInput(2);
            Assert.Equal(2, reading.Cells);
            Assert.Equal("Medium", reading.ChargeText);
            Assert.Equal("Connected", reading.ConnectionText);
        }
    }
}
