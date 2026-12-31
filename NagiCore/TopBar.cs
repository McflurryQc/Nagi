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

    public sealed class SectionItem : SectionTab
    {
        public SectionItem(NagiScreen screen, string label, Action<NagiScreen> pick)
            : base(label, () => pick(screen), screen.ToString())
        {
            Screen = screen;
        }

        public NagiScreen Screen { get; }
    }

    public class SectionTab : Observable, ICurrentItem
    {
        private bool isCurrent;
        private SectionLabels labels;

        internal SectionTab(string label, Action pick, string kind = null)
        {
            Kind = kind;
            Label = Words.Say(label);
            Pick = new ActionCommand(pick);
        }

        public string Kind { get; }

        public string Label { get; }

        // The Section labels setting: text, text and icon, or icon only.
        public SectionLabels Labels
        {
            get => labels;
            set => Set(ref labels, value);
        }

        public ICommand Pick { get; }

        public bool IsCurrent
        {
            get => isCurrent;
            set => Set(ref isCurrent, value);
        }
    }

    // Which labels the top bar's sections show for the chosen Section labels: Text only and Text and icon give way to
    // Compact while they would run into the right side, and come back only with some room to spare, so a small change
    // on the right (a friend count) does not flip the bar back and forth.
    internal static class TopBarFit
    {
        internal const double Slack = 24;

        internal static SectionLabels Shown(SectionLabels chosen, double fullWidth, double available, bool compactNow)
        {
            if (chosen != SectionLabels.Text && chosen != SectionLabels.TextAndIcon) return chosen;
            if (double.IsNaN(fullWidth) || fullWidth <= 0 || available <= 0) return compactNow ? SectionLabels.Compact : chosen;
            return fullWidth > (compactNow ? available - Slack : available) ? SectionLabels.Compact : chosen;
        }
    }

    public sealed class TopBar
    {
        public const string ElementName = "NagiTopBar";
        public const string SectionGroupName = "NagiSectionGroup";

        // The space kept between the sections group and the right-side items.
        private const double RightGap = 16;

        private readonly ResourceDictionary resources;
        private readonly LiveState live;
        private readonly Dispatcher dispatcher;
        private readonly SectionItem[] sections;
        private SectionLabels chosenLabels;
        private SectionLabels shownLabels;
        private double fullWidth = double.NaN;
        private bool fitQueued;
        private FrameworkElement bar;
        private FrameworkElement statusRow;
        private FrameworkElement group;
        private NagiScreen[] visibleOrder = SectionOrder;
        private NagiScreen[] missingAddons = Array.Empty<NagiScreen>();
        private readonly DispatcherTimer clock;
        private bool clockOn = true;
        private bool batteryShown;
        private int? friendsOnline;

        private static readonly NagiScreen[] SectionOrder =
            { NagiScreen.Hub, NagiScreen.Home, NagiScreen.Library, NagiScreen.Friends, NagiScreen.Trophies, NagiScreen.Store, NagiScreen.Activity };

        public static string Name(NagiScreen screen) => Words.Say(SectionKey(screen));

        private static string SectionKey(NagiScreen screen)
        {
            switch (screen)
            {
                case NagiScreen.Hub: return "NagiCoreTextHub";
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
            this.resources = resources;
            this.live = live;
            this.dispatcher = dispatcher;
            sections = SectionOrder.Select(screen => new SectionItem(screen, SectionKey(screen), Pick)).ToArray();
            ResourceWriter.Set(resources, "NagiSections", sections);
            ResourceWriter.Set(resources, "NagiUserInitial", InitialOf(Environment.UserName));
            ResourceWriter.Set(resources, "NagiFriendsPillOpen", new ActionCommand(() => Pick(NagiScreen.Friends)));
            ShowFriends(null);
            ShowUnread(0);
            clock = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
            clock.Tick += (s, e) => Tick();
        }

        public event Action<NagiScreen> Picked;

        internal IEnumerable<NagiScreen> VisibleSections => visibleOrder;

        internal bool IsVisible(NagiScreen screen) => Array.IndexOf(visibleOrder, screen) >= 0;

        private void Pick(NagiScreen screen)
        {
            if (IsVisible(screen)) Picked?.Invoke(screen);
        }

        public void SetCurrent(NagiScreen screen)
        {
            foreach (var section in sections) section.IsCurrent = section.Screen == screen;
        }

        // LT and RT stop at the first and last section instead of wrapping.
        public NagiScreen Step(NagiScreen from, int by) => StepIn(visibleOrder, from, by);

        public static NagiScreen StepIn(IList<NagiScreen> order, NagiScreen from, int by)
        {
            var at = order.IndexOf(from);
            if (at < 0) return from;
            return order[Math.Max(0, Math.Min(order.Count - 1, at + by))];
        }

        public int Direction(NagiScreen from, NagiScreen to) =>
            Math.Sign(Array.IndexOf(SectionOrder, to) - Array.IndexOf(SectionOrder, from));

        // A section whose add-on is not ready stays out of the bar whatever its switch says.
        internal void HideWithoutAddon(IEnumerable<NagiScreen> screens) => missingAddons = screens.ToArray();

        internal static NagiScreen[] VisibleOrder(NagiSettings settings, IEnumerable<NagiScreen> missing = null) =>
            SectionOrder.Where(screen => IsEnabled(screen, settings) && (missing == null || !missing.Contains(screen))).ToArray();

        private static bool IsEnabled(NagiScreen screen, NagiSettings settings)
        {
            switch (screen)
            {
                case NagiScreen.Hub: return settings.ShowHubSection;
                case NagiScreen.Friends: return settings.ShowFriendsSection;
                case NagiScreen.Trophies: return settings.ShowAchievementsSection;
                case NagiScreen.Store: return settings.ShowStoreSection;
                case NagiScreen.Activity: return settings.ShowActivitySection;
                default: return true;
            }
        }

        public void Apply(NagiSettings settings)
        {
            var order = VisibleOrder(settings, missingAddons);
            if (!visibleOrder.SequenceEqual(order))
            {
                visibleOrder = order;
                ResourceWriter.Set(resources, "NagiSections", sections.Where(section => IsVisible(section.Screen)).ToArray());
            }

            chosenLabels = settings.SectionLabels;
            // The sections, their font or the labels may have changed, so the full width is measured again.
            fullWidth = double.NaN;
            if (group == null) ShowLabels(chosenLabels);
            else QueueFit();
            PublishFriendsVisibility();
            clockOn = settings.Clock;
            live.ClockVisibility = clockOn ? Visibility.Visible : Visibility.Collapsed;
            PublishStatus();
            Tick();
        }

        internal void Attach(Window window)
        {
            bar = VisualTree.Named<FrameworkElement>(window, ElementName);
            statusRow = VisualTree.Named<FrameworkElement>(window, GlassSurfaces.StatusRowName);
            group = VisualTree.Named<FrameworkElement>(window, SectionGroupName);
            if (bar == null || group == null)
            {
                group = null;
                return;
            }

            bar.SizeChanged += (s, e) => QueueFit();
            if (statusRow != null) statusRow.SizeChanged += (s, e) => QueueFit();
            group.IsVisibleChanged += (s, e) => QueueFit();
            QueueFit();
        }

        private void QueueFit()
        {
            if (fitQueued) return;
            fitQueued = true;
            dispatcher.BeginInvoke(new Action(Fit), DispatcherPriority.Loaded);
        }

        // Runs as one dispatcher step, so the chosen labels shown for measuring never reach the screen when they
        // don't fit. While a back pill hides the group, it keeps the labels it last showed.
        private void Fit()
        {
            fitQueued = false;
            if (chosenLabels != SectionLabels.Text && chosenLabels != SectionLabels.TextAndIcon)
            {
                ShowLabels(chosenLabels);
                return;
            }

            if (!group.IsVisible || bar.ActualWidth <= 0) return;
            var compactNow = shownLabels == SectionLabels.Compact;
            if (double.IsNaN(fullWidth))
            {
                ShowLabels(chosenLabels);
                group.UpdateLayout();
                fullWidth = group.ActualWidth;
            }

            var available = bar.ActualWidth - (statusRow?.ActualWidth ?? 0) - RightGap;
            ShowLabels(TopBarFit.Shown(chosenLabels, fullWidth, available, compactNow));
        }

        private void ShowLabels(SectionLabels labels)
        {
            shownLabels = labels;
            foreach (var section in sections) section.Labels = labels;
        }

        public void ShowDiscordCall(bool connected)
        {
            live.DiscordCallVisibility = connected ? Visibility.Visible : Visibility.Collapsed;
            PublishFriendsVisibility();
        }

        public void ShowFriends(int? online)
        {
            friendsOnline = online;
            live.SteamCountVisibility = online.HasValue ? Visibility.Visible : Visibility.Collapsed;
            PublishFriendsVisibility();
            live.FriendsOnlineText = (online ?? 0).ToString(Words.Culture);
            live.FriendsOnlineDot = online > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void PublishFriendsVisibility() =>
            live.FriendsPillVisibility = (friendsOnline.HasValue || live.DiscordCallVisibility == Visibility.Visible) && IsVisible(NagiScreen.Friends)
                ? Visibility.Visible : Visibility.Collapsed;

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

        private static CultureInfo windowsCulture;
        private static DateTime windowsCultureRead;

        // Lists format many times at once, so the registry is read at most once a minute.
        public static CultureInfo CachedWindowsCulture()
        {
            var now = DateTime.UtcNow;
            if (windowsCulture == null || now - windowsCultureRead > TimeSpan.FromMinutes(1))
            {
                windowsCulture = WindowsCulture();
                windowsCultureRead = now;
            }

            return windowsCulture;
        }

        public static string ClockText(DateTime now, CultureInfo culture) => Dates.Clock(now, culture);

        private void Tick()
        {
            clock.Stop();
            if (!clockOn) return;
            var now = DateTime.Now;
            live.ClockText = Dates.Time(now);
            clock.Interval = TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond) + TimeSpan.FromMilliseconds(50);
            clock.Start();
        }
    }
}
