using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Nagi.Core
{
    public sealed class PopUp : Observable
    {
        private string line;

        public PopUp(string key, FriendFace face, string title, string line, PadButton button = PadButton.None, string action = null, Action act = null)
        {
            Key = key;
            Face = face;
            Title = title;
            this.line = line;
            Button = button;
            ActionLabel = action == null ? null : Words.Say(action);
            Act = act;
        }

        public string Key { get; }
        public FriendFace Face { get; }
        public bool IsDiscord { get; internal set; }
        public string Title { get; }

        // Shown in the face's place when the pop-up has no face, such as the game's icon after a session.
        public ImageSource Picture { get; set; }

        public string Line
        {
            get => line;
            set => Set(ref line, value);
        }

        // The one button this pop-up takes while it shows, with its hint; None for a pop-up that takes nothing.
        public PadButton Button { get; }
        public string ActionLabel { get; }
        public Action Act { get; }
        private string buttonCap;
        public string ButtonCap { get => buttonCap; set => Set(ref buttonCap, value); }
        public bool HasAction => Button != PadButton.None;
    }

    // One pop-up on screen at a time; a waiting one with the same key gives way to the newer, and so does the one on
    // screen (PopUps changes it in place).
    public sealed class PopUpQueue
    {
        private readonly List<PopUp> waiting = new List<PopUp>();

        public int Count => waiting.Count;

        public void Add(PopUp popUp)
        {
            var at = waiting.FindIndex(p => p.Key == popUp.Key);
            if (at >= 0) waiting[at] = popUp;
            else waiting.Add(popUp);
        }

        public PopUp Next()
        {
            if (waiting.Count == 0) return null;
            var next = waiting[0];
            waiting.RemoveAt(0);
            return next;
        }

        internal void RemoveDiscord() => Remove(p => p.IsDiscord);
        internal void Remove(Predicate<PopUp> match) => waiting.RemoveAll(match);
        public void Clear() => waiting.Clear();
    }

    // Pop-ups never take focus and only claim the shortcut of the current card.
    public sealed class PopUps
    {
        public const string HostName = "NagiPopUpHost";
        public const string CardName = "NagiPopUpCard";
        private static readonly TimeSpan OnScreen = TimeSpan.FromSeconds(5);
        private const double SlideDistance = 32;

        private readonly MotionPublisher motion;
        private readonly Func<bool> canShow;
        private readonly Action<TimeSpan> follow;
        private readonly PopUpQueue queue = new PopUpQueue();
        private readonly DispatcherTimer stay;
        private ContentControl host;
        private bool showing;
        internal bool Busy => showing || leaving;
        private PopUp shown;
        private bool leaving;
        private int transitionVersion;

        public PopUps(Dispatcher dispatcher, MotionPublisher motion, Func<bool> canShow, Action<TimeSpan> follow = null)
        {
            this.motion = motion;
            this.canShow = canShow;
            this.follow = follow;
            stay = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = OnScreen };
            stay.Tick += (s, e) =>
            {
                stay.Stop();
                Leave();
            };
        }

        public void Attach(Window window)
        {
            if (host is Button previous) previous.Click -= ClickCard;
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host is Button button) button.Click += ClickCard;
            window.Deactivated += (s, e) => Clear();
            if (host == null) NagiLog.Info($"Pop-ups: the theme has no {HostName}");
            else host.Visibility = Visibility.Collapsed;
        }

        public bool Show(PopUp popUp)
        {
            if (host == null || !canShow()) return false;
            if (ChangesInPlace(Showing, popUp))
            {
                Present(popUp);
                stay.Stop();
                stay.Start();
                return true;
            }

            queue.Add(popUp);
            if (!showing) ShowNext();
            return true;
        }

        internal void DismissDiscord() => Dismiss(p => p.IsDiscord);

        internal void Dismiss(string key) => Dismiss(p => p.Key == key);

        private void Dismiss(Predicate<PopUp> match)
        {
            queue.Remove(match);
            if (shown == null || !match(shown)) return;
            stay.Stop();
            transitionVersion++;
            host.Content = null;
            ShowNext();
        }

        public void Clear()
        {
            transitionVersion++;
            queue.Clear();
            stay.Stop();
            showing = false;
            leaving = false;
            shown = null;
            if (host != null)
            {
                host.Visibility = Visibility.Collapsed;
                host.Content = null;
            }
        }

        // The card on screen takes its own button, and only that one.
        public bool Owns(PadButton button) => TakesButton(Showing, button);

        private PopUp Showing => showing && !leaving ? shown : null;

        internal void RefreshHint()
        {
            if (shown?.HasAction == true) shown.ButtonCap = host.TryFindResource("NagiKey" + shown.Button) as string;
        }

        public static bool ChangesInPlace(PopUp onScreen, PopUp next) => onScreen != null && onScreen.Key == next.Key;

        public static bool TakesButton(PopUp onScreen, PadButton button) => button != PadButton.None && onScreen != null && onScreen.Button == button;

        public bool Handle(NagiInput input)
        {
            if (!Owns(input.Button)) return false;
            if (input.Kind == InputKind.Press) Activate();
            return true;
        }

        private void ClickCard(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender == host && host.IsHitTestVisible) Activate();
        }

        private void Activate()
        {
            var act = Showing?.Act;
            if (act == null) return;
            stay.Stop();
            Leave();
            act();
        }

        private void Present(PopUp card)
        {
            shown = card;
            RefreshHint();
            host.Content = card;
            host.IsHitTestVisible = card.IsDiscord && card.HasAction;
        }

        private void ShowNext()
        {
            var next = queue.Next();
            if (next == null || !canShow())
            {
                Clear();
                return;
            }

            showing = true;
            leaving = false;
            Present(next);
            host.Visibility = Visibility.Visible;
            var ticket = ++transitionVersion;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ticket == transitionVersion && !leaving) Animate(true);
            }), DispatcherPriority.Loaded);
            stay.Start();
        }

        // WPF can still call the window active while another app's window is in front of it, so Windows is asked too.
        internal static bool ForegroundIsOurs()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out var processId);
            using (var self = Process.GetCurrentProcess()) return processId == self.Id;
        }

        private void Leave()
        {
            var ticket = ++transitionVersion;
            leaving = true;
            host.IsHitTestVisible = false;
            Animate(false, () =>
            {
                if (ticket != transitionVersion) return;
                showing = false;
                leaving = false;
                shown = null;
                if (queue.Count > 0) ShowNext();
                else Clear();
            });
        }

        private void Animate(bool coming, Action done = null)
        {
            var card = host == null ? null : VisualTree.Named<FrameworkElement>(host, CardName);
            if (card == null)
            {
                done?.Invoke();
                return;
            }

            var profile = motion.Profile;
            if (coming)
            {
                motion.Reveal(card, x: SlideDistance, opacity: 0, duration: profile.Move);
                if (profile.Slide) follow?.Invoke(profile.Move.TimeSpan);
                return;
            }
            var fade = motion.Tween(card.Opacity, 0, profile.Focus, leaving: true);
            fade.FillBehavior = FillBehavior.HoldEnd;
            if (done != null) fade.Completed += (s, e) => done();
            MotionPublisher.Start(card, UIElement.OpacityProperty, fade);
            if (profile.Slide && MotionPublisher.TranslationOf(card) is TranslateTransform shift)
            {
                var slide = motion.Tween(shift.X, SlideDistance, profile.Focus, leaving: true);
                slide.FillBehavior = FillBehavior.HoldEnd;
                MotionPublisher.Start(shift, TranslateTransform.XProperty, slide);
                follow?.Invoke(profile.Focus.TimeSpan);
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);
    }

    // A friend coming online or starting a game becomes a pop-up, each behind its own switch.
    public sealed class FriendActivity
    {
        private static readonly TimeSpan NameWait = TimeSpan.FromSeconds(3);

        private readonly SteamAccount steam;
        private readonly FriendsOnGames names;
        private readonly PopUps popUps;
        private readonly Func<NagiSettings> settings;

        public FriendActivity(SteamAccount steam, FriendsOnGames names, PopUps popUps, Func<NagiSettings> settings, Dispatcher ui)
        {
            this.steam = steam;
            this.names = names;
            this.popUps = popUps;
            this.settings = settings;
            steam.Friends.Activity += (friend, kind) => ui.BeginInvoke(new Action(() => Show(friend, kind)));
            steam.Chat.Arrived += ShowMessage;
        }

        public Action<ulong> OpenChat { get; set; }

        public static bool Wanted(FriendActivityKind kind, NagiSettings settings) =>
            kind == FriendActivityKind.Game ? settings.FriendGamePopUps : settings.FriendOnlinePopUps;

        private async void Show(SteamFriend friend, FriendActivityKind kind)
        {
            if (!Wanted(kind, settings())) return;
            var game = kind == FriendActivityKind.Game ? await NameSoon(friend) : null;
            var face = new FriendFace(friend, steam.Avatars);
            var line = kind == FriendActivityKind.Game
                ? Words.Say("NagiCoreTextPlaying0", game ?? Words.Say("NagiCoreTextAGame"))
                : Words.Say("NagiCoreTextIsOnline");
            var shown = popUps.Show(new PopUp(friend.SteamId + ":" + kind, face, face.Name, line));
            NagiLog.Info("Pop-ups: a friend " + (kind == FriendActivityKind.Game ? "started a game" : "came online") + (shown ? "" : ", not shown: Nagi is not in front"));
        }

        private void ShowMessage(ChatMessage message)
        {
            if (!settings().FriendMessagePopUps || steam.Chat.OnScreen == message.Friend) return;
            var friend = steam.Friends.List().FirstOrDefault(f => f.SteamId == message.Friend)
                ?? new SteamFriend { SteamId = message.Friend, Name = Words.Say("NagiCoreTextSteamUser") };
            var face = new FriendFace(friend, steam.Avatars);
            var id = message.Friend;
            var shown = popUps.Show(new PopUp(id + ":message", face, face.Name, SteamRules.Preview(message.Text, 60), PadButton.L3, "NagiCoreTextReply",
                () => OpenChat?.Invoke(id)));
            NagiLog.Info("Pop-ups: a message" + (shown ? "" : ", not shown: Nagi is not in front"));
        }

        // A game no source has named yet is asked from the store; the pop-up waits a moment for it.
        private async Task<string> NameSoon(SteamFriend friend)
        {
            var name = names.GameNameOf(friend);
            if (name != null || friend.AppId == 0) return name;
            var asked = steam.AppDetails.DetailAsync(friend.AppId);
            return await Task.WhenAny(asked, Task.Delay(NameWait)) == asked ? asked.Result?.Name : null;
        }
    }
}
