using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Playnite.SDK;

namespace Nagi.Core
{
    internal sealed class GuideVisit : IDisposable
    {
        private readonly GuideTarget target;
        private readonly string title;
        private readonly string profile;
        private readonly ButtonStyle? style;
        private readonly SettingsStore settings;
        private readonly TrophyStore trophies;
        private readonly DiscordScreen discord;
        private readonly SteamAccount steam;
        private readonly GuideGoals goals;
        private readonly GuideLayout layout;
        private readonly QuickSound sound = new QuickSound();
        private readonly WindowsMediaSession media = new WindowsMediaSession();
        private readonly GuideMetrics metrics = new GuideMetrics();
        private readonly Action<GuidePanel> show;
        private readonly Func<bool> active;
        private readonly Action resume;
        public bool GoingHome { get; private set; }
        private readonly Func<GuideTarget> current;
        private readonly string path;
        private readonly ulong account;
        private ulong Account => steam?.SignedIn == true ? steam.Connection.SteamId : 0;
        private readonly Dictionary<string, ImageSource> icons = new Dictionary<string, ImageSource>();
        private ImageSource art, thumbnail;
        private Capture capture;
        private TrophySet set;
        private MediaTrack track;
        private GuidePanel panel;
        private string focus = "resume";
        private string sessionFocus = "resume";
        private string confirming, room;
        private bool choosing, disposed, reading, controlling;
        private int transport = 1;
        private int voice;
        private int limit;
        private DateTime next;
        private DateTime refreshGoals;
        private bool focusLost;
        private string error;

        public GuideVisit(GuideTarget target, string title, string profile, ButtonStyle? style, SettingsStore settings,
            IPlayniteAPI api, TrophyStore trophies, DiscordScreen discord, SteamAccount steam,
            Action<GuidePanel> show, Func<bool> active, Action resume, Func<GuideTarget> current, int height)
        {
            this.target = target;
            this.title = title;
            this.profile = profile;
            this.style = style;
            this.settings = settings;
            this.trophies = trophies;
            this.discord = discord;
            this.steam = steam;
            account = Account;
            this.show = show;
            this.active = active;
            this.resume = resume;
            this.current = current;
            path = settings.FilePath;
            layout = new GuideDraft(settings).Layout;
            limit = Math.Max(180, height - 230);
            goals = new GuideGoals(path, target.Game);
            var game = api?.Database.Games.Get(target.Game);
            if (game != null)
            {
                if (!string.IsNullOrEmpty(game.BackgroundImage)) LoadArt(api.Database.GetFullFilePath(game.BackgroundImage));
                if (Enabled(GuideSection.Captures)) LoadCapture(CaptureIndex.Reader(api, game, SteamRules.AccountId(account)));
            }
        }

        public bool Valid => !disposed && settings.FilePath == path;
        public GuideLayout Layout => layout;
        private bool Enabled(GuideSection id) => layout.Cards.Any(c => c.Id == id && c.Enabled);
        private bool Safe => Valid && active() && target.Matches(current());

        private async void LoadArt(string file)
        {
            try
            {
                var picture = await Task.Run(() => ArtLoader.Decode(file, 960));
                if (Valid) art = picture;
            }
            catch (Exception e) { NagiLog.Error("Guide art", e); }
        }

        private async void LoadCapture(Func<IReadOnlyList<Capture>> read)
        {
            try
            {
                var latest = await Task.Run(() => read()?.Where(c => File.Exists(c.Path)).OrderByDescending(c => c.Taken).FirstOrDefault());
                if (!Valid || latest == null) return;
                var tile = await new CapturePictures().Tile(latest);
                if (!Valid || tile == null) return;
                thumbnail = tile;
                capture = latest;
            }
            catch (Exception e) { NagiLog.Error("Guide capture", e); }
        }

        private async void Read()
        {
            if (reading) return;
            reading = true;
            try
            {
                if (Enabled(GuideSection.Achievements) && trophies != null)
                {
                    bool refresh = DateTime.UtcNow >= refreshGoals;
                    if (refresh) refreshGoals = DateTime.UtcNow.AddSeconds(10);
                    var data = await Task.Run(() => refresh ? trophies.Read(target.Game) : trophies.For(target.Game));
                    if (!Valid) return;
                    set = data?.GameId == target.Game && data.Total > 0 ? data : null;
                    var tracked = goals.Current(set);
                    if (tracked?.Icon != null && !icons.ContainsKey(tracked.Icon))
                    {
                        var icon = await Task.Run(() => ArtLoader.Decode(tracked.Icon, 96));
                        if (!Valid) return;
                        icons[tracked.Icon] = icon;
                    }
                }
                if (Enabled(GuideSection.Audio))
                {
                    var playing = await media.Read();
                    if (Valid) track = GuidePanel.AvailableTrack(playing);
                }
            }
            catch (Exception) { track = null; }
            finally { reading = false; }
        }

        private void Sound()
        {
            sound.Show(WindowsAudio.Current(), WindowsAudio.Outputs() ?? new List<AudioOutput>());
        }

        public void Tick()
        {
            if (!Valid || DateTime.UtcNow < next) return;
            next = DateTime.UtcNow.AddSeconds(1);
            if (Enabled(GuideSection.Performance))
            {
                var sample = current();
                metrics.Sample(sample?.FrameMilliseconds?.Invoke(), sample?.GpuPercent?.Invoke());
            }
            if (Enabled(GuideSection.Audio)) Sound();
            Read();
            Render();
        }

        private string Room => settings.Current.ShowDiscord ? discord?.GuideRoom : null;

        internal static bool CanReadMessages(bool show, bool online, ulong owner, ulong currentAccount) =>
            show && online && owner != 0 && owner == currentAccount;

        private void Cards()
        {
            foreach (var card in layout.Cards.Where(c => c.Enabled))
            {
                bool large = card.Size == GuideSize.Large;
                switch (card.Id)
                {
                    case GuideSection.Session:
                        panel.Session(title, QuickMenuText.RunningStatus(PauseState.Paused, current()?.Elapsed), art);
                        break;
                    case GuideSection.Audio:
                        panel.Audio(sound, track, transport, card.Size == GuideSize.Small);
                        break;
                    case GuideSection.Achievements:
                        if (set == null) break;
                        var goal = goals.Current(set);
                        var row = panel.Section(card, goal?.Name, set.Unlocked + " / " + set.Total);
                        row.Level = set.Share;
                        if (goal?.Icon != null && icons.TryGetValue(goal.Icon, out var icon)) row.Badge = icon;
                        if (large && !string.IsNullOrEmpty(goal?.Description)) row.Detail += " · " + goal.Description;
                        break;
                    case GuideSection.Discord:
                        if (Room == null) break;
                        var call = discord.VoiceCard;
                        var voiceRow = panel.Section(card, call?.Detail ?? discord.VoiceNotice,
                            Words.Say(voice == 0 ? discord.MuteKey : voice == 1 ? discord.DeafenKey : "NagiCoreTextDiscordLeave"));
                        voiceRow.Label = call?.Label ?? discord.VoiceName;
                        voiceRow.Badge = call?.Picture;
                        break;
                    case GuideSection.Performance:
                        if (metrics.Fps == null && string.IsNullOrEmpty(metrics.SystemReadings)) break;
                        var stats = panel.Section(card, metrics.SystemReadings,
                            metrics.Fps.HasValue ? Words.Say("NagiCoreTextGuideFrames", metrics.Fps) : null);
                        if (large && metrics.Graph != null)
                        {
                            stats.Graph = metrics.Graph;
                            stats.Detail = Words.Say("NagiCoreTextGuideTiming", stats.Detail,
                                metrics.Graph.Last().Y.ToString("0.0", Words.Culture)).Trim();
                        }
                        break;
                    case GuideSection.Captures:
                        if (Account != account || capture == null || !File.Exists(capture.Path)) break;
                        var shot = panel.Section(card, capture.Taken.ToString("g", Words.Culture));
                        if (large) shot.Picture = thumbnail;
                        else if (card.Size == GuideSize.Medium) shot.Badge = thumbnail;
                        break;
                    case GuideSection.Messages:
                        if (!CanReadMessages(settings.Current.ShowFriendsSection, steam?.Connection.ActiveAccountOnline == true,
                            account, Account)) break;
                        var sender = steam.Friends.List().FirstOrDefault(f => steam.Chat.Unread(f.SteamId) > 0);
                        if (sender != null) panel.Section(card, Words.Say("NagiCoreTextGuideUnread", sender.Name, steam.Chat.Unread(sender.SteamId)));
                        break;
                }
            }
        }

        private void Render()
        {
            panel = new GuidePanel(layout, profile, settings.Current.ShowButtonHints, style) { Limit = limit };
            if (room != Room) { confirming = null; voice = 0; room = Room; }
            var list = panel.Rows;
            if (confirming != null)
            {
                list.Add(new GuideRow { Id = "cancel", Label = Words.Say("NagiCoreTextCancel"), Detail = Words.Say("NagiCoreTextDiscordLeavePrompt") });
                list.Add(new GuideRow { Id = "leave", Label = Words.Say("NagiCoreTextDiscordLeave") });
            }
            else if (choosing && set != null && set.Trophies.Any(GuideGoals.Visible))
            {
                var tracked = goals.Current(set);
                foreach (var goal in set.Trophies.Where(GuideGoals.Visible))
                    list.Add(new GuideRow { Id = "goal:" + GuideGoals.Id(goal), Label = goal.Name,
                        Detail = error ?? goal.Description, Checked = goal == tracked });
            }
            else
            {
                choosing = false;
                Cards();
            }
            if (!list.Any(r => r.Id == focus))
            {
                // A disappearing source cannot retarget a pending confirmation to Resume.
                focusLost = !choosing && confirming == null;
                focus = list.First(r => r.Id != "game").Id;
            }
            if (choosing) panel.GoBack = new ActionCommand(() => Input(PadButton.B, false));
            if ((choosing || confirming != null) && panel.Hints.Count != 0)
            {
                var action = choosing ? list.First(r => r.Id == focus).Checked ? "NagiCoreTextGuideUntrack" :
                    "NagiCoreTextGuideTrack" : "NagiCoreTextSelect";
                panel.Hints[0] = new Hint(ButtonLabels.For(PadButton.A, style), action);
                panel.Hints[1] = new Hint(ButtonLabels.For(PadButton.B, style), "NagiCoreTextBack");
            }
            foreach (var row in list.Where(r => r.Id != "game"))
            {
                row.Selected = focus == row.Id;
                row.Click = new ActionCommand(() => Click(row, PadButton.A));
                if (row.Id == "volume" || row.Id == "output" || row.Id == "media" && track != null || row.Id == "Discord")
                {
                    row.Previous = new ActionCommand(() => Click(row, PadButton.Left));
                    row.Next = new ActionCommand(() => Click(row, PadButton.Right));
                }
            }
            show(panel);
        }

        private void Click(GuideRow row, PadButton key)
        {
            if (!Safe || !panel.Rows.Contains(row)) return;
            focusLost = false;
            focus = row.Id;
            Input(key, false);
        }

        public void Input(PadButton key, bool repeat)
        {
            if (!Safe || panel == null) return;
            int direction = key == PadButton.Left ? -1 : key == PadButton.Right ? 1 : 0;
            if (repeat && key != PadButton.Up && key != PadButton.Down && (direction == 0 || focus != "volume")) return;
            error = null;
            if (focusLost && key == PadButton.A)
            {
                focusLost = false;
                return;
            }
            focusLost = false;
            if (key == PadButton.Guide) { resume(); return; }
            if (key == PadButton.B)
            {
                if (choosing) { choosing = false; focus = "Achievements"; }
                else if (confirming != null) { confirming = null; focus = "Discord"; }
                else { resume(); return; }
            }
            else if (key == PadButton.Up || key == PadButton.Down)
            {
                var rows = panel.Sections.ToList();
                int at = rows.FindIndex(r => r.Id == focus);
                if (at < 0) sessionFocus = focus;
                if (key == PadButton.Down && at + 1 < rows.Count) focus = rows[at + 1].Id;
                else if (key == PadButton.Up && at > 0) focus = rows[at - 1].Id;
                else if (key == PadButton.Up && at == 0 && panel.Game != null) focus = sessionFocus;
            }
            else if (direction != 0)
            {
                if (focus == "resume" || focus == "home") focus = direction < 0 ? "resume" : "home";
                else if (focus == "volume" || focus == "output")
                {
                    string id = sound.CurrentId;
                    Sound();
                    if (sound.Available && id == sound.CurrentId)
                    {
                        if (focus == "volume") QuickVolume.Adjust(sound, direction, WindowsAudio.SetVolume, WindowsAudio.SetMuted);
                        else
                        {
                            var output = QuickVolume.Output(sound, direction);
                            if (output != null) WindowsAudio.SetDefault(output);
                        }
                        Sound();
                    }
                }
                if (focus == "media" && track != null) transport = (transport + direction + 3) % 3;
                if (focus == "Discord") voice = (voice + direction + 3) % 3;
            }
            else if (key == PadButton.A)
            {
                if (focus == "resume" || focus == "home")
                {
                    GoingHome = focus == "home";
                    resume();
                    return;
                }
                if (focus == "media" && track != null) Control();
                if (focus == "Achievements") choosing = true;
                else if (choosing)
                {
                    var item = set?.Trophies.FirstOrDefault(t => "goal:" + GuideGoals.Id(t) == focus);
                    if (!goals.Toggle(set, item)) error = Words.Say("NagiCoreTextGuideTrackingFailed");
                }
                else if (focus == "Discord" && room != null && Room == room)
                {
                    if (voice == 2) { confirming = room; focus = "cancel"; }
                    else discord.VoiceAction(voice == 0 ? "voice.mute" : "voice.deafen");
                }
                else if (confirming != null)
                {
                    if (focus == "leave" && confirming == Room) discord.LeaveGuideRoom(confirming);
                    confirming = null;
                    focus = "Discord";
                }
            }
            Render();
        }

        internal static Transport Command(int index) => index == 0 ? Transport.Previous :
            index == 2 ? Transport.Next : Transport.Toggle;

        private async void Control()
        {
            if (controlling || track == null) return;
            controlling = true;
            try
            {
                await media.TryControl(Command(transport), track, () => Safe);
            }
            catch (Exception) { track = null; }
            finally { controlling = false; }
        }

        public void Dispose() => disposed = true;
    }
}
