using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Nagi.Core
{
    public sealed class ActionCommand : ICommand
    {
        private readonly Action run;

        public ActionCommand(Action run) => this.run = run;

        public event EventHandler CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object parameter) => true;

        public void Execute(object parameter) => run();
    }

    public sealed class SectionItem : Observable
    {
        private bool isCurrent;

        public SectionItem(NagiScreen screen, string label, Action<NagiScreen> pick)
        {
            Screen = screen;
            Label = Words.Say(label);
            Pick = new ActionCommand(() => pick(screen));
        }

        public NagiScreen Screen { get; }

        public string Label { get; }

        public ICommand Pick { get; }

        public bool IsCurrent
        {
            get => isCurrent;
            set => Set(ref isCurrent, value);
        }
    }

    // Publishes what the theme's top bar shows: the sections (NagiSections) and the user's initial (NagiUserInitial)
    // once, and the clock, the status pill and the friends pill through NagiLive.
    public sealed class TopBar
    {
        public const string ElementName = "NagiTopBar";

        private readonly LiveState live;
        private readonly DispatcherTimer clock;
        private bool clockOn = true;
        private bool batteryShown;

        private static readonly NagiScreen[] SectionOrder =
            { NagiScreen.Home, NagiScreen.Library, NagiScreen.Friends, NagiScreen.Trophies, NagiScreen.Store, NagiScreen.Activity };

        public static string Name(NagiScreen screen) => Words.Say(SectionKey(screen));

        private static string SectionKey(NagiScreen screen)
        {
            switch (screen)
            {
                case NagiScreen.Home: return "NagiCoreTextHome";
                case NagiScreen.Library: return "NagiCoreTextLibrary";
                case NagiScreen.Friends: return "NagiCoreTextFriends";
                case NagiScreen.Trophies: return "NagiCoreTextAchievements";
                case NagiScreen.Store: return "NagiCoreTextStore";
                case NagiScreen.Activity: return "NagiCoreTextActivity";
                default: return screen.ToString();
            }
        }

        public TopBar(ResourceDictionary resources, LiveState live, Dispatcher dispatcher)
        {
            this.live = live;
            Sections = SectionOrder.Select(screen => new SectionItem(screen, SectionKey(screen), picked => Picked?.Invoke(picked))).ToList();
            ResourceWriter.Set(resources, "NagiSections", Sections);
            ResourceWriter.Set(resources, "NagiUserInitial", InitialOf(Environment.UserName));
            ResourceWriter.Set(resources, "NagiFriendsPillOpen", new ActionCommand(() => Picked?.Invoke(NagiScreen.Friends)));
            ShowFriends(null);
            ShowUnread(0);
            clock = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
            clock.Tick += (s, e) => Tick();
        }

        public event Action<NagiScreen> Picked;

        public IReadOnlyList<SectionItem> Sections { get; }

        public void SetCurrent(NagiScreen screen)
        {
            foreach (var section in Sections) section.IsCurrent = section.Screen == screen;
        }

        // LT and RT stop at the first and last section instead of wrapping.
        public NagiScreen Step(NagiScreen from, int by) => StepIn(Order(), from, by);

        public static NagiScreen StepIn(IList<NagiScreen> order, NagiScreen from, int by)
        {
            var at = order.IndexOf(from);
            if (at < 0) return from;
            return order[Math.Max(0, Math.Min(order.Count - 1, at + by))];
        }

        public int Direction(NagiScreen from, NagiScreen to) => Math.Sign(Order().IndexOf(to) - Order().IndexOf(from));

        public void Apply(NagiSettings settings)
        {
            clockOn = settings.Clock;
            live.ClockVisibility = clockOn ? Visibility.Visible : Visibility.Collapsed;
            PublishStatus();
            Tick();
        }

        // Null hides the pill: signed out of Steam, or the friend list not there yet.
        public void ShowFriends(int? online)
        {
            live.FriendsPillVisibility = online == null ? Visibility.Collapsed : Visibility.Visible;
            live.FriendsOnlineText = (online ?? 0).ToString(Words.Culture);
            live.FriendsOnlineDot = online > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        public void ShowUnread(int friends)
        {
            live.FriendsUnreadText = friends.ToString(Words.Culture);
            live.FriendsUnreadVisibility = friends > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        public void ShowBattery(bool shown)
        {
            batteryShown = shown;
            PublishStatus();
        }

        private void PublishStatus() => live.StatusVisibility = clockOn || batteryShown ? Visibility.Visible : Visibility.Collapsed;

        public static string InitialOf(string userName) =>
            string.IsNullOrWhiteSpace(userName) ? "?" : userName.Trim().Substring(0, 1).ToUpper(CultureInfo.CurrentCulture);

        // Playnite sets the thread culture to its own language, which loses the user's Windows time format (12 or 24
        // hours, AM/PM marks); the user's locale with its overrides brings it back.
        public static CultureInfo WindowsCulture()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\International"))
                {
                    if (key?.GetValue("LocaleName") is string name && name.Length > 0) return new CultureInfo(name, true);
                }
            }
            catch (Exception error) when (error is CultureNotFoundException || error is System.Security.SecurityException)
            {
            }

            return CultureInfo.CurrentCulture;
        }

        public static string ClockText(DateTime now, CultureInfo culture) => now.ToString(culture.DateTimeFormat.ShortTimePattern, culture);

        private List<NagiScreen> Order()
        {
            var order = new List<NagiScreen>();
            foreach (var section in Sections) order.Add(section.Screen);
            return order;
        }

        private void Tick()
        {
            clock.Stop();
            if (!clockOn) return;
            var now = DateTime.Now;
            live.ClockText = ClockText(now, WindowsCulture());
            clock.Interval = TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond) + TimeSpan.FromMilliseconds(50);
            clock.Start();
        }
    }
}
