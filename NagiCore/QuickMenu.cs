using System;
using System.Collections.Generic;
using System.DirectoryServices.AccountManagement;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Playnite.SDK;

namespace Nagi.Core
{
    public enum QuickAction
    {
        SwitchProfile, ReturnToGame, CloseGame, Volume, Output, NagiSettings, PlayniteSettings, ExitStream, Sleep, Restart, ShutDown, DesktopMode, ExitPlaynite, Cancel, Confirm, Ok
    }

    public sealed class QuickItem : Observable
    {
        private bool isFocused;

        public QuickItem(QuickAction action, string label, string detail, Action<QuickItem> pick)
        {
            Action = action;
            Label = Words.Say(label);
            Detail = Words.Say(detail);
            Pick = new ActionCommand(() => pick(this));
        }

        public QuickAction Action { get; }

        public string Label { get; }

        public string Detail { get; }

        public ICommand Pick { get; }

        public bool IsFocused
        {
            get => isFocused;
            set => Set(ref isFocused, value);
        }
    }

    public sealed class QuickConfirm
    {
        public QuickConfirm(QuickItem asking, string title, string message, IReadOnlyList<QuickItem> buttons)
        {
            Asking = asking;
            Title = title;
            Message = message;
            Buttons = buttons;
        }

        public QuickItem Asking { get; }

        public string Title { get; }

        public string Message { get; }

        public IReadOnlyList<QuickItem> Buttons { get; }
    }

    public sealed class QuickMenuModel : Observable
    {
        private string time;
        private string date;
        private string runningName;
        private QuickConfirm confirm;
        private IReadOnlyList<QuickItem> power;
        private string userName = QuickMenuText.PlayerName(null, Environment.UserName);

        public string UserName
        {
            get => userName;
            set => Set(ref userName, value);
        }

        public string Time
        {
            get => time;
            set => Set(ref time, value);
        }

        public string Date
        {
            get => date;
            set => Set(ref date, value);
        }

        public string RunningName
        {
            get => runningName;
            set
            {
                Set(ref runningName, value);
                Notify(nameof(HasRunning));
            }
        }

        public bool HasRunning => runningName != null;

        public QuickItem ProfileItem { get; set; }

        public QuickItem ReturnItem { get; set; }

        public QuickItem CloseItem { get; set; }

        public QuickSound Sound { get; } = new QuickSound();

        public QuickItem VolumeItem { get; set; }

        public QuickItem OutputItem { get; set; }

        public IReadOnlyList<QuickItem> Tiles { get; set; }

        public IReadOnlyList<QuickItem> Power
        {
            get => power;
            set => Set(ref power, value);
        }

        public QuickConfirm Confirm
        {
            get => confirm;
            set
            {
                Set(ref confirm, value);
                Notify(nameof(Confirming));
            }
        }

        public bool Confirming => confirm != null;
    }

    public static class QuickMenuText
    {
        // In Nagi's language; Windows only sets the clock's format.
        public static string DateText(DateTime now) =>
            now.ToString("ddd", Words.Culture) + " " + now.ToString(Words.Culture.DateTimeFormat.MonthDayPattern, Words.Culture);

        public static string PlayerName(string displayName, string userName)
        {
            if (!string.IsNullOrWhiteSpace(displayName)) return displayName.Trim();
            if (string.IsNullOrWhiteSpace(userName)) return "";
            var name = userName.Trim();
            return char.ToUpperInvariant(name[0]) + name.Substring(1);
        }

        // Asking for the account's display name can take seconds or fail on a local account, so it never runs on the UI thread.
        public static string WindowsDisplayName()
        {
            try
            {
                using (var user = UserPrincipal.Current) return user?.DisplayName;
            }
            catch (Exception e)
            {
                NagiLog.Info("Quick menu: no Windows display name (" + e.GetType().Name + "); using the user name");
                return null;
            }
        }

        public static bool NeedsConfirm(QuickAction action, bool gameRunning = false) =>
            action == QuickAction.Sleep || action == QuickAction.Restart || action == QuickAction.ShutDown || action == QuickAction.CloseGame ||
            action == QuickAction.ExitStream && gameRunning;

        public static IReadOnlyList<QuickItem> PowerRow(QuickItem exitStream, IReadOnlyList<QuickItem> always, bool streaming) =>
            streaming ? new[] { exitStream }.Concat(always).ToList() : always;

        public static string CloseReason(CloseResult result)
        {
            switch (result)
            {
                case CloseResult.TokenRejected: return Words.Say("Vibepollo rejected the token. Enter a new one in Nagi settings > Streaming.");
                case CloseResult.NotAllowed: return Words.Say("The Vibepollo token is not allowed to close apps. Give a token POST access to /api/apps/close in Vibepollo, then enter it in Nagi settings > Streaming.");
                case CloseResult.CertificateRejected: return Words.Say("Vibepollo's certificate changed. Check it in Nagi settings > Streaming.");
                case CloseResult.TimedOut: return Words.Say("Vibepollo did not answer in time.");
                case CloseResult.InvalidResponse: return Words.Say("Vibepollo did not close the app.");
                default: return Words.Say("Vibepollo could not be reached.");
            }
        }
    }

    public static class QuickGrid
    {
        // Up and Down move between rows and keep the column where the next row is long enough; Left and Right stop at the ends.
        public static void Step(IList<int> rowLengths, ref int row, ref int column, int dRow, int dColumn)
        {
            if (rowLengths.Count == 0) return;
            if (dRow != 0)
            {
                var next = Math.Max(0, Math.Min(rowLengths.Count - 1, row + dRow));
                if (next == row) return;
                row = next;
                column = Math.Min(column, rowLengths[row] - 1);
                return;
            }

            column = Math.Max(0, Math.Min(rowLengths[row] - 1, column + dColumn));
        }
    }

    // The Quick menu (NagiQuickMenuHost, shown through NagiQuickMenuVisibility): a panel from the right with the clock,
    // the running game, settings and power. Guide or holding Start opens it; B or Guide closes it. Focus is drawn from
    // IsFocused, so the screen under it keeps its own focus and gets it back as it was.
    public sealed class QuickMenu
    {
        public const string HostName = "NagiQuickMenuHost";
        public const string PanelName = "NagiQuickMenuPanel";

        private const double SlideDistance = 120;
        private static readonly TimeSpan ClockTick = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan SoundTick = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan DisplayNameLimit = TimeSpan.FromSeconds(1);

        private readonly IPlayniteAPI api;
        private readonly ResourceDictionary resources;
        private readonly MotionPublisher motion;
        private readonly RunningGames running;
        private readonly SettingsScreen settings;
        private readonly Func<bool> available;
        private readonly Func<string> profileName;
        private readonly Action switchProfile;
        private readonly StreamDevices streams;
        private readonly QuickItem exitStream;
        private readonly IReadOnlyList<QuickItem> powerAlways;
        private readonly QuickMenuModel model = new QuickMenuModel();
        private readonly List<List<QuickItem>> rows = new List<List<QuickItem>>();
        private readonly DispatcherTimer clock;
        private readonly DispatcherTimer sound;
        private ContentControl host;
        private PlayniteMain playnite;
        private Guid runningId;
        private int row;
        private int column;
        private int confirmIndex;
        private bool ending;

        public QuickMenu(IPlayniteAPI api, ResourceDictionary resources, MotionPublisher motion, RunningGames running, SettingsScreen settings,
            Func<bool> available, Func<string> profileName = null, Action switchProfile = null, StreamDevices streams = null)
        {
            this.streams = streams;
            this.profileName = profileName;
            this.switchProfile = switchProfile;
            this.api = api;
            this.resources = resources;
            this.motion = motion;
            this.running = running;
            this.settings = settings;
            this.available = available;
            model.ProfileItem = new QuickItem(QuickAction.SwitchProfile, "Switch profile", null, Activate);
            model.ReturnItem = new QuickItem(QuickAction.ReturnToGame, "Return to game", null, Activate);
            model.CloseItem = new QuickItem(QuickAction.CloseGame, "Close game", null, Activate);
            model.VolumeItem = new QuickItem(QuickAction.Volume, "Volume", null, Activate);
            model.OutputItem = new QuickItem(QuickAction.Output, "Output", null, Activate);
            model.Tiles = new[]
            {
                new QuickItem(QuickAction.NagiSettings, "Nagi settings", "Look, screens, controls", Activate),
                new QuickItem(QuickAction.PlayniteSettings, "Playnite settings", "Libraries, add-ons", Activate)
            };
            exitStream = new QuickItem(QuickAction.ExitStream, "Exit stream", null, Activate);
            powerAlways = new[]
            {
                new QuickItem(QuickAction.Sleep, "Sleep", null, Activate),
                new QuickItem(QuickAction.Restart, "Restart", null, Activate),
                new QuickItem(QuickAction.ShutDown, "Shut down", null, Activate),
                new QuickItem(QuickAction.DesktopMode, "Desktop mode", null, Activate),
                new QuickItem(QuickAction.ExitPlaynite, "Exit Playnite", null, Activate)
            };
            model.Power = powerAlways;
            clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = ClockTick };
            clock.Tick += (s, e) => ShowTime();
            sound = new DispatcherTimer(DispatcherPriority.Background) { Interval = SoundTick };
            sound.Tick += (s, e) => model.Sound.Show(WindowsAudio.Current(), null);
            resources["NagiQuickMenuVisibility"] = Visibility.Collapsed;
            ReadPlayerName(Dispatcher.CurrentDispatcher);
        }

        private void ReadPlayerName(Dispatcher dispatcher)
        {
            var read = Task.Run(() => QuickMenuText.WindowsDisplayName());
            Task.WhenAny(read, Task.Delay(DisplayNameLimit)).ContinueWith(first =>
            {
                if (first.Result != read || read.IsFaulted || string.IsNullOrWhiteSpace(read.Result)) return;
                dispatcher.BeginInvoke(new Action(() => model.UserName = QuickMenuText.PlayerName(read.Result, Environment.UserName)));
            });
        }

        public event Action Closed;

        public event Action FocusMoved;

        public bool IsOpen { get; private set; }

        public HintPlace HintPlace =>
            ending ? HintPlace.None :
            model.Confirming ? HintPlace.QuickConfirm :
            model.ProfileItem.IsFocused ? HintPlace.QuickMenuProfile :
            model.VolumeItem.IsFocused ? HintPlace.QuickVolume :
            model.OutputItem.IsFocused ? HintPlace.QuickOutput : HintPlace.QuickMenu;

        public string HintAction => model.VolumeItem.IsFocused ? (model.Sound.Muted ? "Unmute" : "Mute") : null;

        public bool Attach(Window window, PlayniteMain playniteMain)
        {
            playnite = playniteMain;
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null)
            {
                NagiLog.Info($"Quick menu: the theme has no {HostName}; Guide opens Nagi settings instead");
                return false;
            }

            host.Content = model;
            return true;
        }

        public bool Owns(PadButton button) => IsOpen || (button == PadButton.Guide || button == PadButton.Start) && available();

        public bool Handle(NagiInput input)
        {
            if (!IsOpen)
            {
                if (input.Action != NagiAction.QuickMenu || !available()) return false;
                if (input.Kind == InputKind.Press || input.Kind == InputKind.Hold)
                {
                    if (host != null) Open();
                    else settings.Open();
                }

                return true;
            }

            var press = input.Kind == InputKind.Press || input.Kind == InputKind.Hold;
            if (!press && input.Kind != InputKind.Repeat) return true;
            if (ending) return true;
            if (input.Action == NagiAction.QuickMenu)
            {
                if (press) Close();
                return true;
            }

            if (model.Confirming) HandleConfirm(input.Action, press);
            else HandlePanel(input.Action, press);
            return true;
        }

        private void HandlePanel(NagiAction action, bool press)
        {
            if (HandleSound(action, press)) return;
            switch (action)
            {
                case NagiAction.Back:
                    if (press) Close();
                    return;
                case NagiAction.Confirm:
                    if (press) Activate(rows[row][column]);
                    return;
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    var dRow = action == NagiAction.MoveDown ? 1 : action == NagiAction.MoveUp ? -1 : 0;
                    var dColumn = action == NagiAction.MoveRight ? 1 : action == NagiAction.MoveLeft ? -1 : 0;
                    QuickGrid.Step(rows.Select(r => r.Count).ToList(), ref row, ref column, dRow, dColumn);
                    ShowFocus();
                    return;
            }
        }

        // Left and Right change the volume or the output instead of moving; A on Volume mutes.
        private bool HandleSound(NagiAction action, bool press)
        {
            if (action != NagiAction.MoveLeft && action != NagiAction.MoveRight) return false;
            var direction = action == NagiAction.MoveRight ? 1 : -1;
            if (model.VolumeItem.IsFocused)
            {
                var volume = QuickVolume.Step(model.Sound.Volume, direction);
                if (volume != model.Sound.Volume || model.Sound.Muted)
                {
                    WindowsAudio.SetVolume(volume);
                    if (model.Sound.Muted) WindowsAudio.SetMuted(false);
                    ReadSound(false);
                }

                return true;
            }

            if (!model.OutputItem.IsFocused) return false;
            if (!press) return true;
            var next = QuickVolume.Neighbour(model.Sound.Outputs.Select(o => o.Id).ToList(), model.Sound.CurrentId, direction);
            if (next == null) return true;
            var name = model.Sound.Outputs.First(o => o.Id == next).Name;
            NagiLog.Info("Sound: output " + (WindowsAudio.SetDefault(next) ? "set to " : "could not be set to ") + name);
            ReadSound(true);
            return true;
        }

        private void SetMuted(bool muted)
        {
            WindowsAudio.SetMuted(muted);
            ReadSound(false);
            FocusMoved?.Invoke();
        }

        private void ReadSound(bool outputs) => model.Sound.Show(WindowsAudio.Current(), outputs ? WindowsAudio.Outputs() : null);

        private void HandleConfirm(NagiAction action, bool press)
        {
            var buttons = model.Confirm.Buttons;
            switch (action)
            {
                case NagiAction.Back:
                    if (press) CancelConfirm();
                    return;
                case NagiAction.Confirm:
                    if (press) Activate(buttons[confirmIndex]);
                    return;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    confirmIndex = Math.Max(0, Math.Min(buttons.Count - 1, confirmIndex + (action == NagiAction.MoveRight ? 1 : -1)));
                    ShowFocus();
                    return;
            }
        }

        private void Open()
        {
            var game = api.Database.Games.FirstOrDefault(g => g.IsRunning || g.IsLaunching);
            runningId = game?.Id ?? Guid.Empty;
            model.RunningName = game?.Name;
            model.Confirm = null;
            ending = false;
            model.Power = QuickMenuText.PowerRow(exitStream, powerAlways, streams?.Streaming == true);
            rows.Clear();
            var profile = profileName?.Invoke();
            if (profile != null)
            {
                model.UserName = profile;
                rows.Add(new List<QuickItem> { model.ProfileItem });
            }

            if (game != null) rows.Add(new List<QuickItem> { model.ReturnItem, model.CloseItem });
            var start = game != null ? rows.Count - 1 : rows.Count;
            model.Sound.Show(WindowsAudio.Current(), WindowsAudio.Outputs());
            if (model.Sound.Available)
            {
                rows.Add(new List<QuickItem> { model.VolumeItem });
                rows.Add(new List<QuickItem> { model.OutputItem });
                if (game == null) start = rows.Count;
            }

            rows.Add(model.Tiles.ToList());
            rows.Add(model.Power.ToList());
            row = start;
            column = 0;
            ShowTime();
            clock.Start();
            sound.Start();
            IsOpen = true;
            ShowFocus();
            resources["NagiQuickMenuVisibility"] = Visibility.Visible;
            Animate(true);
            NagiLog.Info("Quick menu: opened" + (game != null ? " with " + game.Name + " running" : ""));
        }

        private void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            model.Confirm = null;
            clock.Stop();
            sound.Stop();
            Animate(false);
            Closed?.Invoke();
        }

        private void Animate(bool opening)
        {
            var panel = VisualTree.Named<FrameworkElement>(host, PanelName);
            var profile = motion.Profile;
            var fade = motion.Paced(new DoubleAnimation(opening ? 0 : 1, opening ? 1 : 0, profile.Move) { EasingFunction = motion.MoveEase });
            if (!opening)
            {
                fade.Completed += (s, e) =>
                {
                    if (!IsOpen) resources["NagiQuickMenuVisibility"] = Visibility.Collapsed;
                };
            }

            host.BeginAnimation(UIElement.OpacityProperty, fade);
            if (panel == null || !profile.Slide) return;
            var shift = new TranslateTransform();
            panel.RenderTransform = shift;
            var slide = motion.Paced(new DoubleAnimation(opening ? SlideDistance : 0, opening ? 0 : SlideDistance, profile.Move) { EasingFunction = motion.MoveEase });
            shift.BeginAnimation(TranslateTransform.XProperty, slide);
        }

        private void ShowTime()
        {
            var now = DateTime.Now;
            model.Time = TopBar.ClockText(now, TopBar.WindowsCulture());
            model.Date = QuickMenuText.DateText(now);
        }

        private void ShowFocus()
        {
            var focused = model.Confirming ? model.Confirm.Buttons.ElementAtOrDefault(confirmIndex) : rows.Count > 0 ? rows[row][column] : null;
            foreach (var item in AllItems()) item.IsFocused = item == focused;
            if (IsOpen) FocusMoved?.Invoke();
        }

        private IEnumerable<QuickItem> AllItems()
        {
            var items = new[] { model.ProfileItem, model.ReturnItem, model.CloseItem, model.VolumeItem, model.OutputItem, exitStream }
                .Concat(model.Tiles).Concat(powerAlways);
            return model.Confirming ? items.Concat(model.Confirm.Buttons) : items;
        }

        private void Activate(QuickItem item)
        {
            if (!IsOpen) return;
            if (QuickMenuText.NeedsConfirm(item.Action, model.HasRunning) && !model.Confirming)
            {
                Ask(item);
                return;
            }

            switch (item.Action)
            {
                case QuickAction.ExitStream:
                    EndStream(item);
                    return;
                case QuickAction.Ok:
                    model.Confirm = null;
                    ShowFocus();
                    return;
                case QuickAction.Volume:
                    SetMuted(!model.Sound.Muted);
                    return;
                case QuickAction.Output:
                    return;
                case QuickAction.Cancel:
                    CancelConfirm();
                    return;
                case QuickAction.Confirm:
                    if (model.Confirm.Asking.Action == QuickAction.ExitStream) EndStream(model.Confirm.Asking);
                    else RunAfterClosing(model.Confirm.Asking.Action);
                    return;
                default:
                    RunAfterClosing(item.Action);
                    return;
            }
        }

        // Playnite's settings open as a modal window, so actions run once the button that chose them has been handled.
        private void RunAfterClosing(QuickAction action)
        {
            Close();
            host.Dispatcher.BeginInvoke(new Action(() => Run(action)));
        }

        // Cancel comes first and takes focus, so a stray A never shuts the PC down.
        private void Ask(QuickItem item)
        {
            string title;
            string message;
            switch (item.Action)
            {
                case QuickAction.CloseGame:
                    title = Words.Say("Close {0}?", model.RunningName);
                    message = Words.Say("Progress since the game last saved will be lost.");
                    break;
                case QuickAction.Sleep:
                    title = Words.Say("Put the PC to sleep?");
                    message = Words.Say("Running games stay open.");
                    break;
                case QuickAction.Restart:
                    title = Words.Say("Restart the PC?");
                    message = Words.Say("Running games and apps close without saving.");
                    break;
                case QuickAction.ExitStream:
                    title = Words.Say("End the stream?");
                    message = Words.Say("{0} may close with the stream, without saving.", model.RunningName);
                    break;
                default:
                    title = Words.Say("Shut down the PC?");
                    message = Words.Say("Running games and apps close without saving.");
                    break;
            }

            model.Confirm = new QuickConfirm(item, title, message, new[]
            {
                new QuickItem(QuickAction.Cancel, "Cancel", null, Activate),
                new QuickItem(QuickAction.Confirm, item.Label, null, Activate)
            });
            confirmIndex = 0;
            ShowFocus();
            NagiLog.Info("Quick menu: asking to confirm " + item.Label);
        }

        // The panel stays open: pop-ups do not show over a running game, so a failure is told here.
        private async void EndStream(QuickItem item)
        {
            ending = true;
            model.Confirm = new QuickConfirm(item, Words.Say("Ending the stream…"), null, new QuickItem[0]);
            ShowFocus();
            NagiLog.Info("Quick menu: Exit stream");
            CloseResult result;
            try { result = await streams.CloseApp(); }
            catch (Exception error)
            {
                NagiLog.Error("Quick menu: Exit stream failed", error);
                result = CloseResult.Unavailable;
            }

            NagiLog.Info("Quick menu: Exit stream -> " + result);
            if (result == CloseResult.Closed)
            {
                PlayniteMain.Quit();
                return;
            }

            ending = false;
            if (!IsOpen) return;
            model.Confirm = new QuickConfirm(item, Words.Say("Couldn't end the stream"), QuickMenuText.CloseReason(result),
                new[] { new QuickItem(QuickAction.Ok, "OK", null, Activate) });
            confirmIndex = 0;
            ShowFocus();
        }

        private void CancelConfirm()
        {
            NagiLog.Info("Quick menu: " + model.Confirm.Asking.Label + " cancelled");
            model.Confirm = null;
            ShowFocus();
        }

        private void Run(QuickAction action)
        {
            NagiLog.Info("Quick menu: " + action);
            switch (action)
            {
                case QuickAction.ReturnToGame:
                    running.Resume(runningId);
                    break;
                case QuickAction.CloseGame:
                    running.Close(runningId);
                    break;
                case QuickAction.SwitchProfile:
                    switchProfile?.Invoke();
                    break;
                case QuickAction.NagiSettings:
                    settings.Open();
                    break;
                case QuickAction.PlayniteSettings:
                    if (playnite == null || !playnite.OpenSettings()) NagiLog.Info("Quick menu: Playnite's settings could not be opened");
                    break;
                case QuickAction.DesktopMode:
                    if (playnite == null || !playnite.SwitchToDesktop()) NagiLog.Info("Quick menu: desktop mode could not be opened");
                    break;
                case QuickAction.ExitPlaynite:
                    PlayniteMain.Quit();
                    break;
                case QuickAction.Sleep:
                case QuickAction.Restart:
                case QuickAction.ShutDown:
                    Power.Run(action);
                    break;
            }
        }
    }
}
