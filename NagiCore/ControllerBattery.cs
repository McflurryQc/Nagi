using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Nagi.Core
{
    public sealed class ControllerBatteryShown : Observable
    {
        private bool visible;
        private int cells;
        private bool charging;
        private bool low;
        private string name = "";
        private string connectionText = "";
        private string chargeText = "";
        private bool isOpen;

        public bool Visible
        {
            get => visible;
            set => Set(ref visible, value);
        }

        public int Cells
        {
            get => cells;
            set => SetCells(value);
        }

        public bool Cell1 => cells >= 1;

        public bool Cell2 => cells >= 2;

        public bool Cell3 => cells >= 3;

        public bool Cell4 => cells >= 4;

        public bool Charging
        {
            get => charging;
            set => Set(ref charging, value);
        }

        public bool Low
        {
            get => low;
            set => Set(ref low, value);
        }

        public string Name
        {
            get => name;
            set => Set(ref name, value);
        }

        public string ConnectionText
        {
            get => connectionText;
            set => Set(ref connectionText, value);
        }

        public string ChargeText
        {
            get => chargeText;
            set => Set(ref chargeText, value);
        }

        public bool IsOpen
        {
            get => isOpen;
            set => Set(ref isOpen, value);
        }

        private void SetCells(int value)
        {
            if (cells == value) return;
            cells = value;
            Notify(nameof(Cells));
            Notify(nameof(Cell1));
            Notify(nameof(Cell2));
            Notify(nameof(Cell3));
            Notify(nameof(Cell4));
        }

        public void Show(PadReading reading)
        {
            Cells = reading.Cells;
            Charging = reading.Charging;
            Low = reading.Low && !reading.Charging;
            Name = reading.Name ?? Words.Say("NagiCoreTextController");
            ConnectionText = reading.ConnectionText;
            ChargeText = reading.Charging ? Words.Say("NagiCoreText0Charging", reading.ChargeText) : reading.ChargeText;
            Visible = true;
        }

        public void Hide()
        {
            IsOpen = false;
            Visible = false;
        }
    }

    // The status pill's battery: read every 10 seconds off the UI thread while a Nagi screen is in front.
    public sealed class ControllerBattery
    {
        public const string ResourceName = "NagiControllerBattery";
        public const string OpenCommandName = "NagiControllerBatteryOpen";
        public const string PillName = "NagiStatusPill";

        private static readonly TimeSpan Every = TimeSpan.FromSeconds(10);

        private readonly Dispatcher dispatcher;
        private readonly DispatcherTimer timer;
        private Func<bool> mayRead = () => false;
        private PadReading last;
        private bool enabled;
        private bool reading;

        public ControllerBattery(ResourceDictionary resources, Dispatcher dispatcher, NagiSettings settings)
        {
            this.dispatcher = dispatcher;
            enabled = settings.ControllerBattery;
            ResourceWriter.Set(resources, ResourceName, Shown);
            ResourceWriter.Set(resources, OpenCommandName, new ActionCommand(Open));
            timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = Every };
            timer.Tick += (s, e) => Read();
        }

        public event Action Changed;

        public ControllerBatteryShown Shown { get; } = new ControllerBatteryShown();

        public bool IsOpen => Shown.IsOpen;

        public void Start(Window window, Func<bool> whenInFront)
        {
            mayRead = whenInFront;
            window.Activated += (s, e) => Read();
            timer.Start();
            Read();
        }

        public void Apply(NagiSettings settings)
        {
            if (enabled == settings.ControllerBattery) return;
            enabled = settings.ControllerBattery;
            NagiLog.Info("Controller battery: " + (enabled ? "on" : "off"));
            if (enabled)
            {
                Read();
                return;
            }

            last = null;
            Shown.Hide();
            Changed?.Invoke();
        }

        public void Open()
        {
            if (!Shown.Visible || Shown.IsOpen) return;
            Shown.IsOpen = true;
            Changed?.Invoke();
        }

        public void Close()
        {
            if (!Shown.IsOpen) return;
            Shown.IsOpen = false;
            Changed?.Invoke();
        }

        private void Read()
        {
            if (!enabled || reading || !mayRead()) return;
            reading = true;
            Task.Run(() => PadBattery.Read()).ContinueWith(t => dispatcher.BeginInvoke(new Action(() =>
            {
                reading = false;
                Arrived(t.Status == TaskStatus.RanToCompletion ? t.Result : null);
            })));
        }

        private void Arrived(PadReading now)
        {
            if (!enabled) return;
            if (now == null)
            {
                if (last == null) return;
                NagiLog.Info("Controller battery: none");
                last = null;
                Shown.Hide();
                Changed?.Invoke();
                return;
            }

            if (now.SameAs(last)) return;
            NagiLog.Info("Controller battery: " + now);
            var appeared = last == null;
            last = now;
            Shown.Show(now);
            if (appeared) Changed?.Invoke();
        }
    }
}
