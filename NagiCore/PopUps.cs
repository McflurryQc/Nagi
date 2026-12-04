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
    public sealed class PopUp
    {
        public PopUp(string key, FriendFace face, string title, string line)
        {
            Key = key;
            Face = face;
            Title = title;
            Line = line;
        }

        public string Key { get; }
        public FriendFace Face { get; }
        public string Title { get; }
        public string Line { get; }
    }

    // One pop-up on screen at a time; a waiting one with the same key gives way to the newer.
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

        public void Clear() => waiting.Clear();
    }

    // Nagi's pop-up card at the top right (NagiPopUpHost). It never takes focus or a button press: the host is not hit
    // tested and no input listener owns it. Shown only while Nagi is in front with no game running.
    public sealed class PopUps
    {
        public const string HostName = "NagiPopUpHost";
        public const string CardName = "NagiPopUpCard";
        private static readonly TimeSpan OnScreen = TimeSpan.FromSeconds(5);
        private const double SlideDistance = 60;

        private readonly MotionPublisher motion;
        private readonly Func<bool> canShow;
        private readonly PopUpQueue queue = new PopUpQueue();
        private readonly DispatcherTimer stay;
        private ContentControl host;
        private bool showing;

        public PopUps(Dispatcher dispatcher, MotionPublisher motion, Func<bool> canShow)
        {
            this.motion = motion;
            this.canShow = canShow;
            stay = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = OnScreen };
            stay.Tick += (s, e) =>
            {
                stay.Stop();
                Leave();
            };
        }

        public void Attach(Window window)
        {
            host = VisualTree.Named<ContentControl>(window, HostName);
            window.Deactivated += (s, e) => Clear();
            if (host == null) NagiLog.Info($"Pop-ups: the theme has no {HostName}");
            else host.Visibility = Visibility.Collapsed;
        }

        public bool Show(PopUp popUp)
        {
            if (host == null || !InFront()) return false;
            queue.Add(popUp);
            if (!showing) ShowNext();
            return true;
        }

        public void Clear()
        {
            queue.Clear();
            stay.Stop();
            showing = false;
            if (host != null) host.Visibility = Visibility.Collapsed;
        }

        private void ShowNext()
        {
            var next = queue.Next();
            if (next == null || !InFront())
            {
                Clear();
                return;
            }

            showing = true;
            host.Content = next;
            host.Visibility = Visibility.Visible;
            host.Dispatcher.BeginInvoke(new Action(() => Animate(true)), DispatcherPriority.Loaded);
            stay.Start();
        }

        // WPF can still call the window active while another app's window is in front of it, so Windows is asked too.
        private bool InFront() => canShow() && ForegroundIsOurs();

        private static bool ForegroundIsOurs()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out var processId);
            using (var self = Process.GetCurrentProcess()) return processId == self.Id;
        }

        private void Leave()
        {
            Animate(false, () =>
            {
                showing = false;
                if (host != null) host.Visibility = Visibility.Collapsed;
                if (queue.Count > 0) ShowNext();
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
            var shift = card.RenderTransform as TranslateTransform ?? new TranslateTransform();
            card.RenderTransform = shift;
            var from = profile.Slide ? SlideDistance : 0;
            var slide = motion.Paced(new DoubleAnimation(coming ? from : 0, coming ? 0 : from, profile.Move) { EasingFunction = motion.MoveEase });
            var fade = motion.Paced(new DoubleAnimation(coming ? 0 : 1, coming ? 1 : 0, profile.Move) { EasingFunction = motion.MoveEase });
            if (done != null) fade.Completed += (s, e) => done();
            shift.BeginAnimation(TranslateTransform.XProperty, slide);
            card.BeginAnimation(UIElement.OpacityProperty, fade);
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
        }

        public static bool Wanted(FriendActivityKind kind, NagiSettings settings) =>
            kind == FriendActivityKind.Game ? settings.FriendGamePopUps : settings.FriendOnlinePopUps;

        private async void Show(SteamFriend friend, FriendActivityKind kind)
        {
            if (!Wanted(kind, settings())) return;
            var game = kind == FriendActivityKind.Game ? await NameSoon(friend) : null;
            var face = new FriendFace(friend, steam.Avatars);
            var line = kind == FriendActivityKind.Game
                ? Words.Say("Playing {0}", game ?? Words.Say("a game"))
                : Words.Say("Is online");
            var shown = popUps.Show(new PopUp(friend.SteamId + ":" + kind, face, face.Name, line));
            NagiLog.Info("Pop-ups: a friend " + (kind == FriendActivityKind.Game ? "started a game" : "came online") + (shown ? "" : ", not shown: Nagi is not in front"));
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
