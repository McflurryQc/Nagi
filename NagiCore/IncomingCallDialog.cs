using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Nagi.Core
{
    public sealed class IncomingCallModel : Observable
    {
        private FriendFace face;
        private string title, line;
        private bool answerFocused = true, busy;

        internal IncomingCallModel(Action answer, Action decline)
        {
            Answer = new ActionCommand(answer);
            Decline = new ActionCommand(decline);
        }

        public FriendFace Face { get => face; internal set => Set(ref face, value); }
        public string Title { get => title; internal set => Set(ref title, value); }
        public string Line { get => line; internal set => Set(ref line, value); }
        public string AnswerLabel => Words.Say("NagiCoreTextDiscordAnswer");
        public string DeclineLabel => Words.Say("NagiCoreTextDiscordDecline");
        public ActionCommand Answer { get; }
        public ActionCommand Decline { get; }

        public bool AnswerFocused
        {
            get => answerFocused;
            internal set
            {
                Set(ref answerFocused, value);
                Notify(nameof(DeclineFocused));
            }
        }

        public bool DeclineFocused => !answerFocused;

        public bool Busy
        {
            get => busy;
            internal set
            {
                Set(ref busy, value);
                Notify(nameof(Ready));
            }
        }

        public bool Ready => !busy;
    }

    // A ringing Discord call, over any screen. It follows the call itself, so it waits while something else needs the
    // player and leaves when the caller gives up.
    internal sealed class IncomingCallDialog
    {
        internal const string HostName = "NagiIncomingCallHost";
        internal const string CardName = "NagiIncomingCallCard";
        // A press meant for the screen underneath must not open the microphone.
        internal static readonly TimeSpan Guard = TimeSpan.FromSeconds(0.6);
        private const double RiseDistance = 24;

        private readonly LiveState live;
        private readonly MotionPublisher motion;
        private readonly DiscordScreen discord;
        private readonly Func<bool> wanted;
        private readonly Func<bool> canShow;
        private readonly Func<TimeSpan> now;
        private readonly Action<TimeSpan> follow;
        private readonly DispatcherTimer watch;
        private ContentControl host;
        private IncomingCallModel model;
        private DiscordCall call;
        private DiscordCall setAside;
        private UIElement previousFocus;
        private TimeSpan openedAt;

        internal IncomingCallDialog(LiveState live, MotionPublisher motion, DiscordScreen discord, Func<bool> wanted, Func<bool> canShow,
            Func<TimeSpan> now, Action<TimeSpan> follow = null)
        {
            this.live = live;
            this.motion = motion;
            this.discord = discord;
            this.wanted = wanted;
            this.canShow = canShow;
            this.now = now;
            this.follow = follow;
            watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            watch.Tick += (s, e) => Check();
            discord.VoiceChanged += Check;
        }

        internal bool IsOpen => model != null;
        internal event Action Opening;
        internal event Action<UIElement> Closed;

        internal void Attach(Window window)
        {
            host = VisualTree.Named<ContentControl>(window, HostName);
            Check();
        }

        internal void Focus() => host?.Focus();

        internal bool Owns(PadButton button) => IsOpen;

        internal bool Handle(NagiInput input)
        {
            if (!IsOpen) return false;
            if (input.Kind != InputKind.Press || Guarded || model.Busy) return true;
            switch (input.Action)
            {
                case NagiAction.MoveLeft: model.AnswerFocused = true; break;
                case NagiAction.MoveRight: model.AnswerFocused = false; break;
                case NagiAction.Confirm: Respond(model.AnswerFocused); break;
                case NagiAction.Back:
                    setAside = call;
                    Close();
                    break;
            }
            return true;
        }

        internal void Check()
        {
            var ringing = discord.RingingCall;
            if (ringing == null)
            {
                watch.Stop();
                setAside = null;
                Close();
                return;
            }

            if (!watch.IsEnabled) watch.Start();
            if (setAside?.IsSame(ringing) == true) return;
            setAside = null;
            if (!wanted()) Close();
            else if (!IsOpen)
            {
                if (host != null && canShow()) Open(ringing);
            }
            else if (!call.IsSame(ringing))
            {
                Close();
                if (canShow()) Open(ringing);
            }
            else if (!call.LooksLike(ringing)) Show(ringing);
        }

        private bool Guarded => now() - openedAt < Guard;

        private void Open(DiscordCall ringing)
        {
            Opening?.Invoke();
            previousFocus = Keyboard.FocusedElement as UIElement;
            openedAt = now();
            model = new IncomingCallModel(() => Respond(true), () => Respond(false));
            Show(ringing);
            host.Content = model;
            live.IncomingCallVisibility = Visibility.Visible;
            Focus();
            // The card exists only once the template is laid out.
            host.UpdateLayout();
            motion.Reveal(VisualTree.Named<FrameworkElement>(host, CardName), y: RiseDistance, opacity: 0, duration: motion.Profile.Move);
            if (motion.Profile.Slide) follow?.Invoke(motion.Profile.Move.TimeSpan);
            NagiLog.Info("Discord call: dialog shown");
        }

        private void Show(DiscordCall ringing)
        {
            call = ringing;
            model.Title = ringing.Name == "" ? Words.Say("NagiCoreTextDiscordSettingLabel") : ringing.Name;
            if (!model.Busy) model.Line = Describe(ringing);
            model.Face = new FriendFace(model.Title, ringing.AvatarUrl, ringing.Ring);
            discord.LoadAlertPortrait(model.Face);
        }

        private static string Describe(DiscordCall ringing) =>
            Words.Say(ringing.IsVideo ? "NagiCoreTextDiscordCallingVideo" : "NagiCoreTextDiscordCalling");

        private async void Respond(bool answer)
        {
            if (!IsOpen || Guarded || model.Busy) return;
            var current = model;
            var target = call;
            current.AnswerFocused = answer;
            current.Busy = true;
            current.Line = Words.Say(answer ? "NagiCoreTextDiscordConnecting" : "NagiCoreTextDiscordDeclining");
            var result = await discord.RespondToCall(target, answer);
            if (model != current) return;
            current.Busy = false;
            if (result == DiscordResult.Ok)
            {
                setAside = target;
                Close();
            }
            else current.Line = result == null ? Describe(call) : Words.Say("NagiCoreTextDiscordFailed");
        }

        private void Close()
        {
            if (!IsOpen) return;
            var previous = previousFocus;
            model = null;
            call = null;
            previousFocus = null;
            live.IncomingCallVisibility = Visibility.Collapsed;
            host.Content = null;
            Closed?.Invoke(previous);
        }
    }
}
