using System;
using System.Collections.Generic;
using System.DirectoryServices.AccountManagement;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Playnite.SDK;

namespace Nagi.Core
{
    public enum QuickAction
    {
        SwitchProfile, ReturnToGame, CloseGame, Volume, Output, NagiSettings, PlayniteSettings, ExitStream, Sleep, Restart, ShutDown, DesktopMode, ExitPlaynite, Cancel, Confirm, Ok, EditProfile, Themes, UpdateLibrary, Music, DiscordMute, DiscordDeafen, DiscordLeave, Hibernate
    }

    public sealed class QuickItem : Observable
    {
        private bool isFocused;
        private string detail;

        public QuickItem(QuickAction action, string label, string detail, Action<QuickItem> pick, string shortLabel = null)
        {
            Action = action;
            Label = Words.Say(label);
            ShortLabel = shortLabel == null ? Label : Words.Say(shortLabel);
            Detail = Words.Say(detail);
            Pick = new ActionCommand(() => pick(this));
        }

        public QuickAction Action { get; }

        public string Label { get; }
        public string ShortLabel { get; }
        public string Detail { get => detail; internal set => Set(ref detail, value); }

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
        private bool hasProfile;
        private string runningArt, runningStatus;
        private ImageSource runningLogo;

        public bool HasProfile { get => hasProfile; internal set => Set(ref hasProfile, value); }
        public string RunningArt { get => runningArt; internal set => Set(ref runningArt, value); }
        public ImageSource RunningLogo { get => runningLogo; internal set => Set(ref runningLogo, value); }
        public string RunningStatus { get => runningStatus; internal set => Set(ref runningStatus, value); }
        public QuickItem EditProfileItem { get; internal set; }
        public QuickItem MusicItem { get; internal set; }
        public QuickMusic Music { get; internal set; }
        public IReadOnlyList<QuickItem> TopTiles { get; internal set; }

        private IReadOnlyList<QuickItem> voiceItems = new QuickItem[0];
        private DiscordScreen voice;
        public IReadOnlyList<QuickItem> VoiceItems
        {
            get => voiceItems;
            internal set { Set(ref voiceItems, value); Notify(nameof(HasVoice)); }
        }
        public bool HasVoice => voiceItems.Count > 0;
        public DiscordScreen Voice { get => voice; internal set => Set(ref voice, value); }

        internal List<List<QuickItem>> Rows(bool expanded)
        {
            var result = new List<List<QuickItem>>();
            if (HasProfile) result.Add(expanded ? new List<QuickItem> { ProfileItem, EditProfileItem } : new List<QuickItem> { ProfileItem });
            if (expanded && HasStream) result.Add(new List<QuickItem> { StreamItem });
            if (HasRunning) result.Add(new List<QuickItem> { ReturnItem, CloseItem });
            if (expanded && HasVoice) result.Add(VoiceItems.ToList());
            if (Sound.Available)
            {
                result.Add(new List<QuickItem> { VolumeItem });
                result.Add(new List<QuickItem> { OutputItem });
                if (expanded) result.Add(new List<QuickItem> { MusicItem });
            }
            if (expanded) result.Add(TopTiles.ToList());
            result.Add(Tiles.ToList());
            result.Add(Power.ToList());
            return result;
        }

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

        private string streamLine;

        // "Streaming to <device>" on the stream strip; null when nothing streams or the template has no strip.
        public string StreamLine
        {
            get => streamLine;
            internal set
            {
                Set(ref streamLine, value);
                Notify(nameof(HasStream));
            }
        }

        public bool HasStream => streamLine != null;

        public QuickItem StreamItem { get; internal set; }
        private int streamSession;

        internal void UpdateStream(StreamDevices streams, bool expanded, IReadOnlyList<QuickItem> always, bool canHibernate)
        {
            var streaming = streams?.Streaming == true;
            var session = streams?.SessionVersion ?? 0;
            if (session != streamSession && Confirm?.Asking.Action == QuickAction.ExitStream) Confirm = null;
            streamSession = session;
            Power = QuickMenuText.PowerRow(StreamItem, always, streaming && !expanded, canHibernate);
            StreamLine = expanded ? QuickMenuText.StreamLine(streaming, streams?.Active?.Label) : null;
        }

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
        // "Playing · 1 h 12 min", or "Paused" or "Muted" in its place while Nagi holds the game.
        public static string RunningStatus(PauseState pause, TimeSpan? elapsed)
        {
            if (!elapsed.HasValue) return pause == PauseState.Paused ? Words.Say("NagiCoreTextPaused") : pause == PauseState.Muted ? Words.Say("NagiCoreTextMuted") : Words.Say("NagiCoreTextPlaying");
            var time = MetaText.Duration((ulong)elapsed.Value.TotalSeconds);
            return pause == PauseState.Paused ? Words.Say("NagiCoreTextPaused0", time) : pause == PauseState.Muted ? Words.Say("NagiCoreTextMuted0", time) : Words.Say("NagiCoreTextPlayingWithElapsedTime", time);
        }

        // In Nagi's language; Windows only sets the clock's format.
        public static string DateText(DateTime now) => Dates.WeekdayAndDate(now, true);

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
            action == QuickAction.Sleep || action == QuickAction.Hibernate || action == QuickAction.Restart || action == QuickAction.ShutDown ||
            action == QuickAction.CloseGame || action == QuickAction.ExitStream && gameRunning;

        public static string StreamLine(bool streaming, string deviceLabel) =>
            !streaming ? null : string.IsNullOrEmpty(deviceLabel) ? Words.Say("NagiCoreTextStreaming") : Words.Say("NagiCoreTextStreamingTo0", deviceLabel);

        // Exit stream joins the power row only for the original template, which has no stream strip.
        public static IReadOnlyList<QuickItem> PowerRow(QuickItem exitStream, IReadOnlyList<QuickItem> always, bool streaming, bool canHibernate)
        {
            if (!streaming && canHibernate) return always;
            var row = canHibernate ? always : always.Where(item => item.Action != QuickAction.Hibernate);
            return (streaming ? new[] { exitStream }.Concat(row) : row).ToList();
        }

        public static string CloseReason(CloseResult result)
        {
            switch (result)
            {
                case CloseResult.NotStreaming: return Words.Say("NagiCoreTextNotStreaming");
                case CloseResult.TokenRejected: return Words.Say("NagiCoreTextVibepolloRejectedTheTokenEnterANewOneInNagiSettingsStreaming");
                case CloseResult.NotAllowed: return Words.Say("NagiCoreTextTheVibepolloTokenIsNotAllowedToCloseAppsGiveAToken");
                case CloseResult.CertificateRejected: return Words.Say("NagiCoreTextVibepollosCertificateChangedCheckItInNagiSettingsStreaming");
                case CloseResult.TimedOut: return Words.Say("NagiCoreTextVibepolloDidNotAnswerInTime");
                case CloseResult.InvalidResponse: return Words.Say("NagiCoreTextVibepolloDidNotCloseTheApp");
                default: return Words.Say("NagiCoreTextVibepolloCouldNotBeReached");
            }
        }
    }

    public static class QuickGrid
    {
        internal static Tuple<int, int> Start(List<List<QuickItem>> rows, QuickAction? preferred, bool running)
        {
            foreach (var action in new[] { preferred, running ? QuickAction.ReturnToGame : QuickAction.NagiSettings })
            {
                for (var index = 0; index < rows.Count; index++)
                {
                    var at = rows[index].FindIndex(item => item.Action == action);
                    if (at >= 0) return Tuple.Create(index, at);
                }
            }
            return Tuple.Create(0, 0);
        }

        // Up and Down move between rows and keep the column where the next row is long enough; Left and Right stop at the ends.
        public static void Step(IList<int> rowLengths, ref int row, ref int column, int dRow, int dColumn)
        {
            if (rowLengths.Count == 0) return;
            if (dRow != 0)
            {
                var next = row + dRow;
                while (next >= 0 && next < rowLengths.Count && rowLengths[next] == 0) next += dRow;
                if (next < 0 || next >= rowLengths.Count) return;
                row = next;
                column = Math.Min(column, rowLengths[row] - 1);
                return;
            }

            column = Math.Max(0, Math.Min(rowLengths[row] - 1, column + dColumn));
        }
    }

    // The Quick menu (NagiQuickMenuHost, shown through NagiLive.QuickMenuVisibility): a panel from the right with the clock,
    // the running game, settings and power. Start opens it; B or Start closes it. Focus is drawn from
    // IsFocused, so the screen under it keeps its own focus and gets it back as it was.
    public sealed class QuickMenu
    {
        public const string HostName = "NagiQuickMenuHost";
        public const string GridName = "NagiQuickMenuGrid";
        public const string PanelName = "NagiQuickMenuPanel";
        internal const string ScrimName = "NagiQuickMenuScrim";

        private const double SlideDistance = 40;
        private static readonly TimeSpan ClockTick = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan SoundTick = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan DisplayNameLimit = TimeSpan.FromSeconds(1);

        private readonly IPlayniteAPI api;
        private readonly LiveState live;
        private readonly MotionPublisher motion;
        private readonly RunningGames running;
        private readonly SettingsScreen settings;
        private readonly Func<bool> available;
        private readonly Action<TimeSpan> follow;
        private readonly Func<string> profileName;
        private readonly Action switchProfile;
        private readonly StreamDevices streams;
        private readonly QuickItem exitStream;
        private readonly IReadOnlyList<QuickItem> powerAlways;
        private readonly QuickMenuModel model = new QuickMenuModel();
        private List<List<QuickItem>> rows;
        private readonly ProfilesScreen profiles;
        private readonly ThemesScreen themes;
        private readonly QuickItem themesItem;
        private readonly QuickItem updateItem;
        private ButtonBase avatar;
        private bool fromAvatar;
        private QuickAction? returnTo;
        private int opening;
        private bool readingMusic;
        private bool readingSound;
        private int soundVersion;
        private bool expanded;
        private string windowsName = QuickMenuText.PlayerName(null, Environment.UserName);
        private readonly DispatcherTimer clock;
        private readonly DispatcherTimer sound;
        private ContentControl host;
        private OverlayMotion transition;
        private FrameworkElement panel;
        private PlayniteMain playnite;
        private Guid runningId;
        private int row;
        private int column;
        private int confirmIndex;
        private bool ending;

        public QuickMenu(IPlayniteAPI api, LiveState live, MotionPublisher motion, RunningGames running, SettingsScreen settings,
            Func<bool> available, Func<string> profileName = null, Action switchProfile = null, StreamDevices streams = null,
            ProfilesScreen profiles = null, ThemesScreen themes = null, Action<TimeSpan> follow = null)
        {
            this.profiles = profiles;
            this.themes = themes;
            this.streams = streams;
            model.Music = new QuickMusic(new WindowsMediaSession(), MediaKeys.Send);
            model.EditProfileItem = new QuickItem(QuickAction.EditProfile, "NagiCoreTextEditProfile", null, Activate);
            model.MusicItem = new QuickItem(QuickAction.Music, "NagiCoreTextMusic", null, Activate);
            themesItem = new QuickItem(QuickAction.Themes, "NagiCoreTextThemes", "NagiCoreTextPaletteAccentCorners", Activate);
            updateItem = new QuickItem(QuickAction.UpdateLibrary, "NagiCoreTextUpdateLibrary", "NagiCoreTextFindNewAndRemovedGames", Activate);
            this.profileName = profileName;
            this.switchProfile = switchProfile;
            this.api = api;
            this.live = live;
            this.motion = motion;
            this.running = running;
            this.settings = settings;
            this.available = available;
            this.follow = follow;
            model.ProfileItem = new QuickItem(QuickAction.SwitchProfile, "NagiCoreTextSwitchProfile", null, Activate);
            model.ReturnItem = new QuickItem(QuickAction.ReturnToGame, "NagiCoreTextReturnToGame", null, Activate);
            model.CloseItem = new QuickItem(QuickAction.CloseGame, "NagiCoreTextCloseGame", null, Activate);
            model.VolumeItem = new QuickItem(QuickAction.Volume, "NagiCoreTextVolume", null, Activate);
            model.OutputItem = new QuickItem(QuickAction.Output, "NagiCoreTextOutput", null, Activate);
            model.Tiles = new[]
            {
                new QuickItem(QuickAction.NagiSettings, "NagiCoreTextNagiSettings", "NagiCoreTextLookScreensControls", Activate),
                new QuickItem(QuickAction.PlayniteSettings, "NagiCoreTextPlayniteSettings", "NagiCoreTextLanguageDisplayAudio", Activate)
            };
            exitStream = new QuickItem(QuickAction.ExitStream, "NagiCoreTextExitStream", null, Activate, "NagiCoreTextQuickEndStream");
            model.StreamItem = exitStream;
            powerAlways = new[]
            {
                new QuickItem(QuickAction.Sleep, "NagiCoreTextSleep", null, Activate),
                new QuickItem(QuickAction.Hibernate, "NagiCoreTextHibernate", null, Activate, "NagiCoreTextQuickHibernate"),
                new QuickItem(QuickAction.Restart, "NagiCoreTextRestart", null, Activate),
                new QuickItem(QuickAction.ShutDown, "NagiCoreTextShutDown", null, Activate),
                new QuickItem(QuickAction.DesktopMode, "NagiCoreTextDesktop", null, Activate),
                new QuickItem(QuickAction.ExitPlaynite, "NagiCoreTextExitPlaynite", null, Activate, "NagiCoreTextQuickExit")
            };
            model.Power = powerAlways;
            clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = ClockTick };
            clock.Tick += (s, e) => ShowTime();
            sound = new DispatcherTimer(DispatcherPriority.Background) { Interval = SoundTick };
            sound.Tick += (s, e) => RefreshPanel();
            live.QuickMenuVisibility = Visibility.Collapsed;
            ReadPlayerName(Dispatcher.CurrentDispatcher);
        }

        private void ReadPlayerName(Dispatcher dispatcher)
        {
            var read = Task.Run(() => QuickMenuText.WindowsDisplayName());
            Task.WhenAny(read, Task.Delay(DisplayNameLimit)).ContinueWith(first =>
            {
                if (first.Result != read || read.IsFaulted || string.IsNullOrWhiteSpace(read.Result)) return;
                dispatcher.BeginInvoke(new Action(() =>
                {
                    windowsName = QuickMenuText.PlayerName(read.Result, Environment.UserName);
                    if (!model.HasProfile) model.UserName = windowsName;
                }));
            });
        }

        public event Action Closed;

        public event Action FocusMoved;

        public bool IsOpen { get; private set; }
        internal bool IsConfirming => IsOpen && model.Confirming;

        public HintPlace HintPlace =>
            ending ? HintPlace.None :
            model.Confirming ? HintPlace.QuickConfirm :
            model.ProfileItem.IsFocused ? HintPlace.QuickMenuProfile :
            model.MusicItem.IsFocused ? HintPlace.QuickMusic :
            model.VolumeItem.IsFocused ? HintPlace.QuickVolume :
            model.OutputItem.IsFocused ? HintPlace.QuickOutput : HintPlace.QuickMenu;

        public string HintAction => model.MusicItem.IsFocused ? (model.Music.Playing ? "NagiCoreTextPause" : "NagiCoreTextMediaPlay") : model.VolumeItem.IsFocused ? (model.Sound.Muted ? "NagiCoreTextUnmute" : "NagiCoreTextMute") : null;

        public bool Attach(Window window, PlayniteMain playniteMain)
        {
            playnite = playniteMain;
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null)
            {
                NagiLog.Info($"Quick menu: the theme has no {HostName}; Guide opens Nagi settings instead");
                return false;
            }

            transition = new OverlayMotion(motion, host, () =>
            {
                live.QuickMenuVisibility = Visibility.Hidden;
                model.Confirm = null;
            });

            if (playnite == null) NagiLog.Info("Quick menu: no fullscreen view model, hiding Update library");
            model.TopTiles = playnite?.LibraryUpdate == null ? new[] { themesItem } : new[] { themesItem, updateItem };
            host.Content = model;
            RefreshSound(true);
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (live.QuickMenuVisibility == Visibility.Collapsed) live.QuickMenuVisibility = Visibility.Hidden;
                PreparePanel();
            }), DispatcherPriority.ApplicationIdle);
            avatar = VisualTree.Named<ButtonBase>(window, "PART_ButtonMainMenu");
            var property = ButtonBase.CommandProperty;
            var original = avatar?.Command;
            var binding = avatar == null ? null : BindingOperations.GetBindingBase(avatar, property);
            var hasLocalCommand = avatar != null && avatar.ReadLocalValue(property) != DependencyProperty.UnsetValue;
            ICommand command = null;
            if (avatar != null)
            {
                command = new ActionCommand(() =>
                {
                    if (IsOpen || !available()) return;
                    fromAvatar = true;
                    Open();
                });
                avatar.Command = command;
            }
            if (streams != null) streams.Changed += RefreshStream;
            window.Closed += (s, e) =>
            {
                if (streams != null) streams.Changed -= RefreshStream;
                clock.Stop();
                sound.Stop();
                opening++;
                IsOpen = false;
                live.QuickMenuActive = false;
                if (avatar == null || avatar.Command != command) return;
                if (binding != null) BindingOperations.SetBinding(avatar, property, binding);
                else if (hasLocalCommand) avatar.Command = original;
                else avatar.ClearValue(property);
            };
            return true;
        }

        public bool Owns(PadButton button) => IsOpen || button == PadButton.Start && available();

        public bool Handle(NagiInput input)
        {
            if (!IsOpen)
            {
                if (input.Action != NagiAction.QuickMenu || !available()) return false;
                if (input.Kind == InputKind.Press)
                {
                    if (host != null) Open();
                    else settings.Open();
                }

                return true;
            }

            var press = input.Kind == InputKind.Press;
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

        internal Func<bool> CanBrowseCaptures { get; set; }
        internal Action BrowseCaptures { get; set; }

        private void HandlePanel(NagiAction action, bool press)
        {
            if (action == NagiAction.GameMenu && press && CanBrowseCaptures?.Invoke() == true)
            {
                Close();
                BrowseCaptures();
                return;
            }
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
            if (model.MusicItem.IsFocused)
            {
                if (press) (direction > 0 ? model.Music.Next : model.Music.Previous).Execute(null);
                return true;
            }
            if (model.VolumeItem.IsFocused)
            {
                if (QuickVolume.Adjust(model.Sound, direction, WindowsAudio.SetVolume, WindowsAudio.SetMuted))
                    ReadSound(false);

                return true;
            }

            if (!model.OutputItem.IsFocused) return false;
            if (!press) return true;
            var next = QuickVolume.Output(model.Sound, direction);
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

        private void ReadSound(bool outputs)
        {
            soundVersion++;
            ShowSound(WindowsAudio.Current(), outputs ? WindowsAudio.Outputs() : null);
        }

        private async void RefreshSound(bool outputs)
        {
            if (readingSound) return;
            readingSound = true;
            var version = soundVersion;
            try
            {
                var snapshot = await Task.Run(() => new { State = WindowsAudio.Current(), Outputs = outputs ? WindowsAudio.Outputs() : null });
                if (version == soundVersion) ShowSound(snapshot.State, snapshot.Outputs);
            }
            finally { readingSound = false; }
        }

        private void ShowSound(AudioState state, IList<AudioOutput> outputs)
        {
            var wasAvailable = model.Sound.Available;
            var wasMuted = model.Sound.Muted;
            var focused = IsOpen ? rows[row][column].Action : (QuickAction?)null;
            model.Sound.Show(state, outputs);
            if (!IsOpen) return;
            if (wasAvailable != model.Sound.Available)
            {
                RebuildRows(focused);
                ShowFocus();
            }
            else if (wasMuted != model.Sound.Muted && model.VolumeItem.IsFocused) FocusMoved?.Invoke();
        }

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

        internal void OpenHubControls(bool voice)
        {
            if (host != null && !IsOpen && available()) Open(voice ? QuickAction.DiscordMute : QuickAction.Music);
        }

        private void Open(QuickAction? focus = null)
        {
            var game = api.Database.Games.FirstOrDefault(g => g.IsRunning || g.IsLaunching);
            runningId = game?.Id ?? Guid.Empty;
            model.RunningName = game?.Name;
            model.Confirm = null;
            ending = false;
            model.RunningArt = string.IsNullOrEmpty(game?.BackgroundImage) ? null : api.Database.GetFullFilePath(game.BackgroundImage);
            model.RunningLogo = game == null ? null : ArtLoader.DecodeLogo(HomeGame.LogoPathFor(api, game));
            var profile = profileName?.Invoke();
            model.HasProfile = profile != null;
            model.UserName = profile ?? windowsName;
            live.QuickMenuVisibility = Visibility.Visible;
            PreparePanel();
            model.UpdateStream(streams, expanded, powerAlways, Power.CanHibernate());
            RebuildRows(focus);
            opening++;
            ShowTime();
            clock.Start();
            sound.Start();
            IsOpen = true;
            live.QuickMenuActive = true;
            ShowFocus();
            UpdateDetail();
            RefreshSound(true);
            RefreshMusic();
            var profileMotion = motion.Profile;
            var scrim = VisualTree.Named<FrameworkElement>(host, ScrimName);
            transition.Show(panel, x: SlideDistance, shade: scrim, duration: profileMotion.QuickMenu);
            if (panel != null && profileMotion.Slide) follow?.Invoke(profileMotion.QuickMenu.TimeSpan);
            NagiLog.Info("Quick menu: opened" + (game != null ? " with " + game.Name + " running" : ""));
        }

        private void PreparePanel()
        {
            if (panel != null) return;
            host.ApplyTemplate();
            VisualTree.Descendants(host).OfType<ContentPresenter>().FirstOrDefault()?.ApplyTemplate();
            panel = VisualTree.Named<FrameworkElement>(host, PanelName);
            if (panel == null && host.IsVisible)
            {
                host.UpdateLayout();
                panel = VisualTree.Named<FrameworkElement>(host, PanelName);
            }
            // The original template has no pencil, music or upper tiles to receive focus.
            expanded = VisualTree.Named<FrameworkElement>(host, GridName) != null;
        }

        private DiscordScreen discord;

        internal void UseDiscord(DiscordScreen screen)
        {
            discord = model.Voice = screen;
            screen.VoiceChanged += RefreshVoice;
            RefreshVoice();
        }

        private void RefreshStream()
        {
            if (!IsOpen) return;
            var focused = rows[row][column].Action;
            model.UpdateStream(streams, expanded, powerAlways, Power.CanHibernate());
            if (!model.Confirming) ending = false;
            RebuildRows(focused);
            ShowFocus();
        }

        private void RefreshVoice()
        {
            var connected = discord.LocalVoice;
            if (model.HasVoice == connected && (!model.HasVoice ||
                model.VoiceItems[0].Label == Words.Say(discord.MuteKey) && model.VoiceItems[1].Label == Words.Say(discord.DeafenKey))) return;

            var focused = IsOpen && rows != null ? rows[row][column].Action : (QuickAction?)null;
            model.VoiceItems = connected ? new[]
            {
                new QuickItem(QuickAction.DiscordMute, discord.MuteKey, null, Activate),
                new QuickItem(QuickAction.DiscordDeafen, discord.DeafenKey, null, Activate),
                new QuickItem(QuickAction.DiscordLeave, "NagiCoreTextDiscordLeave", null, Activate)
            } : new QuickItem[0];
            if (!focused.HasValue) return;
            var previous = row;
            RebuildRows(focused);
            if (!model.HasVoice && (focused == QuickAction.DiscordMute || focused == QuickAction.DiscordDeafen || focused == QuickAction.DiscordLeave))
            {
                row = Math.Min(previous, rows.Count - 1);
                column = 0;
            }
            ShowFocus();
        }

        private void RebuildRows(QuickAction? preferred)
        {
            rows = model.Rows(expanded);
            var focus = QuickGrid.Start(rows, preferred, model.HasRunning);
            row = focus.Item1;
            column = focus.Item2;
        }

        private void RefreshPanel()
        {
            if (!IsOpen) return;
            RefreshSound(!model.Sound.Available);
            UpdateDetail();
            RefreshMusic();
        }

        private async void RefreshMusic()
        {
            if (readingMusic) return;
            var oldHint = HintAction;
            var generation = opening;
            readingMusic = true;
            try { await model.Music.Refresh(() => IsOpen && opening == generation); }
            finally { if (opening == generation) readingMusic = false; }
            if (IsOpen && generation == opening && oldHint != HintAction) FocusMoved?.Invoke();
        }

        private void UpdateDetail()
        {
            var update = playnite?.LibraryUpdate;
            if (update != null) updateItem.Detail = update.Detail;
        }

        private async void UpdateLibrary()
        {
            var update = playnite?.LibraryUpdate;
            if (update == null) return;
            var task = update.Start();
            UpdateDetail();
            await task;
            UpdateDetail();
        }

        // A page opened from the menu closed: B returns to the screen under the menu, so the menu stays closed.
        internal bool ForgetReturn(QuickAction action)
        {
            if (returnTo != action) return false;
            returnTo = null;
            return true;
        }

        internal bool ResumeFrom(QuickAction action)
        {
            if (returnTo != action) return false;
            returnTo = null;
            Open(action);
            return true;
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            live.QuickMenuActive = false;
            opening++;
            readingMusic = false;
            if (fromAvatar && returnTo == null)
            {
                avatar.Focus();
                fromAvatar = false;
            }
            clock.Stop();
            sound.Stop();
            var profileMotion = motion.Profile;
            transition.Hide(profileMotion.QuickMenuExit);
            if (profileMotion.Slide) follow?.Invoke(profileMotion.QuickMenuExit.TimeSpan);
            Closed?.Invoke();
        }

        public GamePauser Pauser { get; set; }

        public void RefreshStatus()
        {
            if (IsOpen) ShowTime();
        }

        private void ShowTime()
        {
            var now = DateTime.Now;
            var elapsed = running.Elapsed(runningId);
            model.RunningStatus = QuickMenuText.RunningStatus(Pauser?.State ?? PauseState.None, elapsed);
            model.Time = Dates.Time(now);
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
            var items = new[] { model.ProfileItem, model.ReturnItem, model.CloseItem, model.VolumeItem, model.OutputItem, model.MusicItem, model.EditProfileItem, themesItem, updateItem, exitStream }
                .Concat(model.Tiles).Concat(powerAlways).Concat(model.VoiceItems);
            return model.Confirming ? items.Concat(model.Confirm.Buttons) : items;
        }

        private void Activate(QuickItem item)
        {
            if (!IsOpen || ending || model.Confirming && !model.Confirm.Buttons.Contains(item)) return;
            if (item.Action == QuickAction.ExitStream && streams?.Streaming != true) return;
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
                case QuickAction.DiscordMute: discord.VoiceAction("voice.mute"); return;
                case QuickAction.DiscordDeafen: discord.VoiceAction("voice.deafen"); return;
                case QuickAction.DiscordLeave: discord.VoiceAction("voice.leave"); return;
                case QuickAction.Music:
                    model.Music.Toggle.Execute(null);
                    return;
                case QuickAction.UpdateLibrary:
                    UpdateLibrary();
                    return;
                case QuickAction.PlayniteSettings:
                    returnTo = item.Action;
                    RunAfterClosing(item.Action);
                    return;
                case QuickAction.EditProfile:
                case QuickAction.Themes:
                case QuickAction.SwitchProfile:
                    if (item.Action != QuickAction.Themes && !model.HasProfile) return;
                    if (item.Action != QuickAction.SwitchProfile || profiles != null) returnTo = item.Action;
                    RunAfterClosing(item.Action);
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
                    else if (model.Confirm.Asking.Action == QuickAction.PlayniteSettings)
                    {
                        Close();
                        host.Dispatcher.BeginInvoke(new Action(PlayniteMain.Restart));
                    }
                    else RunAfterClosing(model.Confirm.Asking.Action);
                    return;
                default:
                    RunAfterClosing(item.Action);
                    return;
            }
        }

        internal bool ReturnFromSettings(bool restart)
        {
            // Without a restart to confirm, B returns to the screen under the menu, as from Nagi settings.
            if (!restart)
            {
                ForgetReturn(QuickAction.PlayniteSettings);
                return false;
            }
            if (!ResumeFrom(QuickAction.PlayniteSettings)) return false;
            var tile = model.Tiles.First(t => t.Action == QuickAction.PlayniteSettings);
            model.Confirm = new QuickConfirm(tile, Words.Say("NagiCoreTextRestartPlayniteNow"), null, new[]
            {
                new QuickItem(QuickAction.Cancel, "NagiCoreTextCancel", null, Activate),
                new QuickItem(QuickAction.Confirm, "NagiCoreTextRestartNow", null, Activate)
            });
            confirmIndex = 0;
            ShowFocus();
            return true;
        }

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
                    title = Words.Say("NagiCoreTextClose0", model.RunningName);
                    message = Words.Say("NagiCoreTextProgressSinceTheGameLastSavedWillBeLost");
                    break;
                case QuickAction.Sleep:
                    title = Words.Say("NagiCoreTextPutThePCToSleep");
                    message = Words.Say("NagiCoreTextRunningGamesStayOpen");
                    break;
                case QuickAction.Hibernate:
                    title = Words.Say("NagiCoreTextHibernateThePC");
                    message = Words.Say("NagiCoreTextRunningGamesStayOpen");
                    break;
                case QuickAction.Restart:
                    title = Words.Say("NagiCoreTextRestartThePC");
                    message = Words.Say("NagiCoreTextRunningGamesAndAppsCloseWithoutSaving");
                    break;
                case QuickAction.ExitStream:
                    title = Words.Say("NagiCoreTextEndTheStream");
                    message = Words.Say("NagiCoreText0MayCloseWithTheStreamWithoutSaving", model.RunningName);
                    break;
                default:
                    title = Words.Say("NagiCoreTextShutDownThePC");
                    message = Words.Say("NagiCoreTextRunningGamesAndAppsCloseWithoutSaving");
                    break;
            }

            model.Confirm = new QuickConfirm(item, title, message, new[]
            {
                new QuickItem(QuickAction.Cancel, "NagiCoreTextCancel", null, Activate),
                new QuickItem(QuickAction.Confirm, item.Label, null, Activate)
            });
            confirmIndex = 0;
            ShowFocus();
            NagiLog.Info("Quick menu: asking to confirm " + item.Label);
        }

        // The panel stays open: pop-ups do not show over a running game, so a failure is told here.
        private async void EndStream(QuickItem item)
        {
            var generation = opening;
            var session = streams.SessionVersion;
            ending = true;
            model.Confirm = new QuickConfirm(item, Words.Say("NagiCoreTextEndingTheStream"), null, new QuickItem[0]);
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
            if (!IsOpen || generation != opening || session != streams.SessionVersion) return;
            if (result == CloseResult.Closed)
            {
                PlayniteMain.Quit();
                return;
            }

            ending = false;
            model.Confirm = new QuickConfirm(item, Words.Say("NagiCoreTextCouldntEndTheStream"), QuickMenuText.CloseReason(result),
                new[] { new QuickItem(QuickAction.Ok, "NagiCoreTextOK", null, Activate) });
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
                    if (profiles == null) switchProfile?.Invoke();
                    else
                    {
                        profiles.OpenForSwitch();
                        if (profiles.IsOpen) returnTo = null;
                        else ResumeFrom(action);
                    }
                    break;
                case QuickAction.EditProfile:
                    profiles?.OpenEditor();
                    if (profiles?.IsOpen != true) ResumeFrom(action);
                    break;
                case QuickAction.Themes:
                    themes?.Open();
                    if (themes?.IsOpen != true) ResumeFrom(action);
                    break;
                case QuickAction.NagiSettings:
                    settings.Open();
                    break;
                case QuickAction.PlayniteSettings:
                    settings.OpenPlaynite();
                    if (!settings.IsOpen) ResumeFrom(action);
                    break;
                case QuickAction.DesktopMode:
                    if (playnite == null || !playnite.SwitchToDesktop()) NagiLog.Info("Quick menu: desktop mode could not be opened");
                    break;
                case QuickAction.ExitPlaynite:
                    PlayniteMain.Quit();
                    break;
                case QuickAction.Sleep:
                case QuickAction.Hibernate:
                case QuickAction.Restart:
                case QuickAction.ShutDown:
                    Power.Run(action);
                    break;
            }
        }
    }
}
