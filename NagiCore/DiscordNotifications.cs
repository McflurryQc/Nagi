using System;
using System.Collections.Generic;
using System.Linq;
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
        private bool callAnnounced;
        internal const string CallAlertKey = "discord:call";
        internal Func<bool> CanShowFriends { get; set; }
        internal Action ShowFriends { get; set; }
        internal event Action<PopUp> MessageAlert;
        internal event Action SessionReset;
        internal event Action CallEnded;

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
            }), DispatcherPriority.Background);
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
            if (kind == "call" || kind == "videocall")
            {
                AnnounceCall(note, kind == "videocall");
                return;
            }
            if (kind != "mention" && kind != "message" && kind != "unread") return;
            var key = Text(note, "Key");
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
                ? new PopUp("discord:" + key, face, title, line, PadButton.L3, "NagiCoreTextReply",
                    () => OpenAlert(version, id, title))
                : new PopUp("discord:" + key, face, title, line);
            alert.IsDiscord = true;
            MessageAlert?.Invoke(alert);
        }

        private void AnnounceCall(object note, bool video)
        {
            if (!Ringing) return;
            // The bridge leaves out the key when two DMs share the caller's name.
            var key = Text(note, "Key");
            var dm = key == "" ? null : bridge.Rows("Dms").FirstOrDefault(d => "@me/" + Text(d, "Id") == key);
            var who = Text(note, "Who");
            if (who == "") who = bridge.Text("IncomingCallName");
            var title = who == "" ? Words.Say("NagiCoreTextDiscordSettingLabel") : SteamRules.Preview(who, 42);
            var face = new FriendFace(title, PortraitUrl(Text(note, "ImageUrl")) ?? PortraitUrl(Text(dm, "AvatarUrl")), RingFor(Text(dm, "Status")));
            var line = Words.Say(video ? "NagiCoreTextDiscordIncomingVideo" : "NagiCoreTextDiscordIncoming");
            var version = sessionVersion;
            var alert = CanFollowAlert()
                ? new PopUp(CallAlertKey, face, title, line, PadButton.L3, "NagiCoreTextDiscordViewCall", () => OpenCall(version))
                : new PopUp(CallAlertKey, face, title, line);
            alert.IsDiscord = true;
            callAnnounced = true;
            MessageAlert?.Invoke(alert);
        }

        private void OpenCall(int version)
        {
            if (!Enabled || version != sessionVersion || session == "" || session != bridge.Session ||
                !Ringing || !CanFollowAlert()) return;

            ShowFriends();
            // No list is loaded here: the bridge refuses to answer while it is busy.
            if (!Open)
            {
                Reset();
                Open = true;
            }
            AccountFocused = false;
            Refresh();
            pane = 0;
            positions[0] = Math.Max(0, Destinations.ToList().FindIndex(i => i.Id == "answer"));
            Focus();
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
