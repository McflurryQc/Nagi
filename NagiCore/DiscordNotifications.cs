using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using static Nagi.Core.DiscordAccess;

namespace Nagi.Core
{
    public sealed partial class DiscordScreen
    {
        private bool hasUnread, unreadQueued;
        private int unreadDms, notificationSeq;
        public bool HasUnread { get => hasUnread; private set => Set(ref hasUnread, value); }
        private int sessionVersion;
        internal Func<bool> CanShowFriends { get; set; }
        internal Action ShowFriends { get; set; }
        internal event Action<PopUp> MessageAlert;
        internal event Action SessionReset;
        // The conversation a new call rings in, or null, and whether Discord also sent that call as a message.
        internal event Action<string, bool> CallStarted;
        // How long a message waits for a call: Discord sends "started a call" a moment before the bridge sees it ring.
        internal TimeSpan CallGrace { get; set; }
        private static readonly TimeSpan CallMessageAge = TimeSpan.FromSeconds(8);
        // Whether a call matters now and the bridge only checks for one every few seconds, as it does during a game.
        internal Func<bool> ChecksSlowly { get; set; }
        private static readonly TimeSpan LookFor = TimeSpan.FromSeconds(4);
        private DispatcherTimer look;
        private DateTime lookUntil;
        private readonly List<PopUp> held = new List<PopUp>();
        private string lastMessageKey;
        private DateTime lastMessageAt;

        private static int Count(object source, string key) =>
            Read(source, key) is int value && value > 0 ? value : 0;

        private void StartSession(string current)
        {
            session = current;
            sessionVersion++;
            SessionReset?.Invoke();
            // The bridge keeps its last event even when Nagi hasn't been listening.
            notificationSeq = current == "" ? 0 : Count(bridge.Root, "NotificationSeq");
            UpdateUnread();
        }

        private void QueueUnread()
        {
            if (unreadQueued) return;
            unreadQueued = true;
            dispatcher.BeginInvoke(new Action(() =>
            {
                unreadQueued = false;
                UpdateUnread();
                InboxChanged?.Invoke();
            }), DispatcherPriority.Background);
        }

        internal event Action InboxChanged;

        internal IEnumerable<HubCard> UnreadConversations()
        {
            if (!Enabled || session == "" || session != bridge.Session) yield break;
            var any = false;
            foreach (var row in bridge.Rows("Dms"))
            {
                var id = Text(row, "Id");
                if (!Numeric(id) || !Flag(row, "Unread") && Count(row, "Mentions") == 0) continue;
                any = true;
                var name = Text(row, "Name");
                yield return new HubCard(Widget.Messages, name == "" ? Words.Say("NagiCoreTextDiscordNewMessage") : name,
                    Words.Say("NagiCoreTextDiscordSettingLabel")) { DiscordId = id, DiscordSession = sessionVersion };
            }
            if (!any && unreadDms > 0)
                yield return new HubCard(Widget.Messages, Words.Say("NagiCoreTextDiscordSettingLabel"),
                    Words.Say("NagiCoreTextHubUnreadDms", unreadDms)) { DiscordId = "", DiscordSession = sessionVersion };
        }

        internal void OpenUnread(HubCard item)
        {
            if (!UnreadConversations().Any(c => c.SameConversation(item)) || !CanFollowAlert()) return;
            if (item.DiscordId != "") OpenAlert(item.DiscordSession, item.DiscordId, item.Title);
            else
            {
                ShowFriends();
                Reset();
                Open = true;
                positions[0] = 1;
                Browse("Dms");
            }
        }

        private void UpdateUnread()
        {
            var active = Enabled && session != "" && session == bridge.Session;
            var dms = active ? Count(bridge.Root, "UnreadDms") : 0;
            // DiscordBridge's Home badge covers DMs. Its global HasUnread also includes servers.
            var messages = dms > 0 || active && Count(bridge.Root, "TotalMentions") > 0;
            if (dms == unreadDms && messages == HasUnread) return;
            unreadDms = dms;
            HasUnread = messages;
            if (Open && active)
            {
                Sync(0, Navigation());
                if (pane == 0) Focus();
            }
        }

        private static void SetBadge(DiscordItem entry, object row)
        {
            entry.Unread = Count(row, "Mentions");
            entry.HasUnread = entry.Unread > 0 || Flag(row, "Unread");
        }

        // Join only by a confirmed conversation or a Discord user ID. Display names can collide.
        private Dictionary<string, object> UnreadFriends()
        {
            var result = new Dictionary<string, object>();
            foreach (var dm in bridge.Rows("Dms"))
            {
                if (!false.Equals(Read(dm, "IsGroup")) || !Flag(dm, "Unread") && Count(dm, "Mentions") == 0) continue;
                var id = Text(dm, "Id");
                if (Numeric(id)) result["@me/" + id] = dm;
                if (!Uri.TryCreate(Text(dm, "AvatarUrl"), UriKind.Absolute, out var avatar) ||
                    avatar.Scheme != "https" || avatar.Host != "cdn.discordapp.com") continue;
                var parts = avatar.AbsolutePath.Split('/');
                if (parts.Length == 4 && parts[1] == "avatars" && Numeric(parts[2])) result[parts[2]] = dm;
            }
            return result;
        }

        private void OnNotification()
        {
            if (!dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(new Action(OnNotification));
                return;
            }
            if (!Enabled || session == "" || session != bridge.Session) return;
            var sequence = Count(bridge.Root, "NotificationSeq");
            if (sequence == notificationSeq) return;
            notificationSeq = sequence;
            var note = Read(bridge.Root, "LastNotification");
            var kind = Text(note, "Kind");
            var key = Text(note, "Key");
            if (kind == "call" || kind == "videocall")
            {
                held.RemoveAll(p => p.Key == AlertKey(key));
                CallStarted?.Invoke(key == "" ? null : key, key != "" && key == lastMessageKey && DateTime.UtcNow - lastMessageAt < CallMessageAge);
                return;
            }
            if (kind != "mention" && kind != "message" && kind != "unread") return;
            lastMessageKey = key;
            lastMessageAt = DateTime.UtcNow;
            if (key.StartsWith("@me/", StringComparison.Ordinal)) LookForCall();
            // A web event without a conversation key could be from a server.
            if (!key.StartsWith("@me/", StringComparison.Ordinal) || key.Length == 4 || Open && key == target) return;

            var id = key.Substring(4);
            var author = Text(note, "AuthorId");
            var friend = Numeric(author) ? bridge.Rows("Friends").FirstOrDefault(f => Text(f, "Id") == author) : null;
            var dm = Numeric(id) ? bridge.Rows("Dms").FirstOrDefault(d => Text(d, "Id") == id && !Flag(d, "IsGroup")) : null;
            var who = Text(note, "Who");
            if (who == "") who = Text(friend, "Name");
            if (who == "") who = Text(dm, "Name");
            var where = Text(note, "Where");
            var title = who == "" ? Words.Say("NagiCoreTextDiscordSettingLabel")
                : SteamRules.Preview(where == "" ? who : Words.Say("NagiCoreTextDiscordAlertFrom", who, where), 42);
            var summary = Text(note, "Summary");
            if (summary == "") summary = Text(note, "Text");
            if (summary == "") summary = Words.Say(kind == "mention" ? "NagiCoreTextDiscordMention" : "NagiCoreTextDiscordNewMessage");
            var avatar = PortraitUrl(Text(note, "ImageUrl")) ?? PortraitUrl(Text(friend, "AvatarUrl"))
                ?? PortraitUrl(Text(dm, "AvatarUrl"));
            var status = Text(friend, "Status");
            var face = new FriendFace(title, avatar, RingFor(status == "" ? Text(dm, "Status") : status));
            var version = sessionVersion;
            var line = SteamRules.Preview(summary, 60);
            var alert = Numeric(id) && CanFollowAlert()
                ? new PopUp(AlertKey(key), face, title, line, PadButton.L3, "NagiCoreTextReply",
                    () => OpenAlert(version, id, title))
                : new PopUp(AlertKey(key), face, title, line);
            alert.IsDiscord = true;
            Announce(alert, key);
        }

        internal void LookForCall()
        {
            if (!Enabled || ChecksSlowly?.Invoke() != true) return;
            lookUntil = DateTime.UtcNow + LookFor;
            if (look == null)
            {
                look = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                look.Tick += (s, e) =>
                {
                    // While it rings, keep looking: the dialog has to leave when the caller gives up.
                    if (!Enabled || ChecksSlowly() != true || !Ringing && DateTime.UtcNow > lookUntil) look.Stop();
                    else bridge.Poll();
                };
            }
            if (look.IsEnabled) return;
            look.Start();
            bridge.Poll();
        }

        internal static string AlertKey(string conversation) => "discord:" + conversation;

        private async void Announce(PopUp alert, string key)
        {
            var version = sessionVersion;
            if (CallGrace > TimeSpan.Zero)
            {
                held.Add(alert);
                await Task.Delay(CallGrace);
                if (!held.Remove(alert) || !Enabled || version != sessionVersion || Open && key == target) return;
            }
            var call = RingingCall;
            if (call == null || "@me/" + call.Id != key) MessageAlert?.Invoke(alert);
        }

        private bool CanFollowAlert() => !pending && !editing && !StatusOpen && Draft == "" &&
            ShowFriends != null && CanShowFriends?.Invoke() == true;

        private void OpenAlert(int version, string id, string title)
        {
            if (!Enabled || version != sessionVersion || session == "" || session != bridge.Session ||
                !CanFollowAlert() || target == "@me/" + id) return;

            ShowFriends();
            RememberMessages();
            Reset();
            Open = true;
            list = "Dms";
            positions[0] = 1;
            pane = 1;
            Refresh();
            OpenConversation("dm.open:" + id, id, title, "@me/" + id);
        }
    }
}
