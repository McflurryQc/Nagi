using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using static Nagi.Core.DiscordAccess;

namespace Nagi.Core
{
    internal sealed class DiscordCall
    {
        internal string Id = "";
        internal string Name = "";
        internal bool IsVideo;
        internal string AvatarUrl;
        internal FriendRing Ring;

        // The bridge can learn the ID or the name after the ringing starts, so only two known values can differ.
        internal bool IsSame(DiscordCall other) => other != null &&
            (Id == "" || other.Id == "" || Id == other.Id) && (Name == "" || other.Name == "" || Name == other.Name);

        internal bool LooksLike(DiscordCall other) => Id == other.Id && Name == other.Name && IsVideo == other.IsVideo &&
            AvatarUrl == other.AvatarUrl && Ring == other.Ring;
    }

    public sealed partial class DiscordScreen
    {
        internal bool LocalVoice => Enabled && session != "" && session == bridge.Session && bridge.Flag("InVoice");
        internal string VoiceStatus => Words.Say(bridge.Flag("Deafened") ? "NagiCoreTextHubDeafened" :
            bridge.Flag("Muted") ? "NagiCoreTextHubMicMuted" : "NagiCoreTextDiscordConnected");

        internal string VoiceName
        {
            get
            {
                var name = Text(Read(bridge.Root, "Voice"), "ChannelText");
                return name == "" ? Words.Say("NagiCoreTextDiscordVoice") : Words.Say("NagiCoreTextDiscordRoomName", name);
            }
        }
        public DiscordItem VoiceCard { get; private set; }
        public bool HasVoiceCard => VoiceCard != null;

        private void UpdateVoice()
        {
            DiscordItem card = null;
            if (retryVoiceRoom != null && (!LocalVoice || retryVoiceRoom != VoiceRoom ||
                retryMuted != bridge.Flag("Muted") || retryDeafened != bridge.Flag("Deafened")))
            {
                retryVoiceRoom = null;
                VoiceNotice = null;
            }
            if (LocalVoice)
            {
                var voice = Read(bridge.Root, "Voice");
                var connected = Read(bridge.Root, "ConnectedChannel");
                var path = Text(voice, "ChannelPath").Split('/');
                var guild = Text(connected, "GuildId");
                if (guild == "" && path.Length >= 4 && path[1] == "channels") guild = path[2];
                var label = Text(voice, "ChannelText");
                var split = label.LastIndexOf(" / ", StringComparison.Ordinal);
                var name = Text(connected, "Name");
                if (name == "") name = split > 0 ? label.Substring(0, split) : label;
                var serverLabel = split > 0 ? label.Substring(split + 3) : "";
                var match = bridge.Rows("Servers").FirstOrDefault(s => !Flag(s, "IsFolder") &&
                    (guild != "" ? Text(s, "Id") == guild : serverLabel != "" && Text(s, "Name") == serverLabel));
                if (match != null) serverLabel = Text(match, "Name");
                var image = Text(match, "IconUrl");
                if (guild == "@me" && path.Length >= 4)
                {
                    var dm = bridge.Rows("Dms").FirstOrDefault(d => Text(d, "Id") == path[3]);
                    image = Text(dm, "AvatarUrl");
                    if (name == "") name = Text(dm, "Name");
                }
                var people = bridge.Rows("VoiceUsers").Count();
                if (people == 0 && Read(voice, "Participants") is ICollection participants) people = participants.Count;
                var detail = serverLabel == "" ? Words.Say("NagiCoreTextDiscordVoice") : serverLabel;
                if (people > 0) detail = Words.Say("NagiCoreTextDiscordCallDetail", detail, people);
                card = Face(new DiscordItem
                {
                    Id = "voice", Label = name == "" ? Words.Say("NagiCoreTextDiscordConnected") : name,
                    Detail = VoiceNotice ?? detail
                }, image, "");
            }
            if (VoiceCard?.Label != card?.Label || VoiceCard?.Detail != card?.Detail || VoiceCard?.Avatar != card?.Avatar)
            {
                VoiceCard = card;
                Notify(nameof(VoiceCard));
                Notify(nameof(HasVoiceCard));
            }
            VoiceChanged?.Invoke();
        }

        // DiscordBridge keeps HasIncomingCall on for a call that is still open but no longer rings.
        private bool Ringing => bridge.Flag("Ringing");

        internal DiscordCall RingingCall
        {
            get
            {
                if (!Enabled || session == "" || session != bridge.Session || !Ringing) return null;
                var id = bridge.Text("IncomingCallId");
                var dm = id == "" ? null : bridge.Rows("Dms").FirstOrDefault(d => Text(d, "Id") == id);
                return new DiscordCall
                {
                    Id = id, Name = bridge.Text("IncomingCallName"), IsVideo = bridge.Flag("HasIncomingVideoCall"),
                    AvatarUrl = PortraitUrl(bridge.Text("IncomingCallAvatar")) ?? PortraitUrl(Text(dm, "AvatarUrl")),
                    Ring = RingFor(Text(dm, "Status"))
                };
            }
        }

        // Null when the player chose to stay in the call they are already in.
        internal async Task<DiscordResult?> RespondToCall(DiscordCall call, bool answer)
        {
            if (voicePending || !call.IsSame(RingingCall)) return DiscordResult.Failed;
            var id = profile;
            var account = session;
            var active = LocalVoice;
            var room = VoiceRoom;
            if (answer && !AllowJoin(active)) return null;
            if (voicePending) return DiscordResult.Failed;
            voicePending = true;
            try
            {
                // The bridge refuses a command while it still reads a list, such as when Discord was just opened.
                var waited = Stopwatch.StartNew();
                while (bridge.Busy && call.IsSame(RingingCall) && waited.Elapsed < BridgeWait) await Task.Delay(50);
                if (profile != id || session != account || !call.IsSame(RingingCall) || active != LocalVoice ||
                    active && VoiceRoom != room) return DiscordResult.Failed;
                return await bridge.Execute(answer ? "voice.answer" : "voice.dismiss", account);
            }
            finally
            {
                voicePending = false;
                if (Enabled && Open && !pending) Refresh();
                UpdateVoice();
            }
        }

        private static readonly TimeSpan BridgeWait = TimeSpan.FromSeconds(10);

        private bool AllowJoin(bool active) => bridge.Flag("InVoiceElsewhere")
            ? confirm("NagiCoreTextDiscordTransfer", "NagiCoreTextDiscordHere")
            : !active || confirm("NagiCoreTextDiscordSwitch", "NagiCoreTextDiscordJoin");

        internal string MuteKey => bridge.Flag("Muted") ? "NagiCoreTextDiscordUnmute" : "NagiCoreTextDiscordMute";
        internal string DeafenKey => bridge.Flag("Deafened") ? "NagiCoreTextDiscordUndeafen" : "NagiCoreTextDiscordDeafen";
        internal string VoiceNotice { get; private set; }

        private IEnumerable<DiscordItem> VoiceActions()
        {
            if (bridge.Flag("HasIncomingCall"))
            {
                var who = bridge.Text("IncomingCallName");
                var call = bridge.Text("IncomingCallId");
                if (who == "") who = Words.Say(Ringing ? "NagiCoreTextDiscordIncoming" : "NagiCoreTextDiscordVoice");
                yield return Item("answer", Words.Say(Ringing ? "NagiCoreTextDiscordAnswer" : "NagiCoreTextDiscordJoinCall"),
                    () => VoiceAction("voice.answer", call), who);
                if (Ringing) yield return Item("decline", Words.Say("NagiCoreTextDiscordDecline"), () => VoiceAction("voice.dismiss", call));
            }
            if (LocalVoice)
            {
                yield return Item("mute", Words.Say(MuteKey), () => VoiceAction("voice.mute"));
                yield return Item("deafen", Words.Say(DeafenKey), () => VoiceAction("voice.deafen"));
                yield return Item("leave", Words.Say("NagiCoreTextDiscordLeave"), () => VoiceAction("voice.leave"));
            }
            else if (bridge.Flag("InVoiceElsewhere"))
                yield return Item("here", Words.Say("NagiCoreTextDiscordHere"), () => VoiceAction("voice.joinhere"), bridge.Text("VoiceElsewhereText"));
        }

        private IEnumerable<DiscordItem> Preview()
        {
            var channel = RoomRow;
            if (channel == null || bridge.Rows("Channels").Count(r => Text(r, "OpenCommand") == room) != 1)
            {
                yield return Item("missing", Words.Say("NagiCoreTextDiscordUnsupported"), null);
                yield break;
            }
            var current = LocalVoice && Text(Read(bridge.Root, "ConnectedChannel"), "OpenCommand") == room;
            if (!current) yield return Item("join", Words.Say("NagiCoreTextDiscordJoin"), () => VoiceAction(room));
            else yield return Item("current", VoiceName, null);
            var users = current ? bridge.Rows("VoiceUsers") : (Read(channel, "Users") as IEnumerable)?.Cast<object>();
            foreach (var user in users ?? Enumerable.Empty<object>())
            {
                if (user is INotifyPropertyChanged source)
                {
                    observed.Add(source);
                    source.PropertyChanged += OnBridge;
                }
                var name = Text(user, "Name");
                yield return Item("user/" + name, name, null, Flag(user, "Speaking") ? Words.Say("NagiCoreTextDiscordSpeaking") : "");
            }
        }

        private bool voicePending, retryMuted, retryDeafened;
        private string retryVoiceRoom;
        internal string GuideRoom => LocalVoice ? session + "|" + VoiceRoom : null;
        private string VoiceRoom => Text(Read(bridge.Root, "Voice"), "ChannelPath") + "|" + VoiceName;

        internal void LeaveGuideRoom(string confirmedRoom)
        {
            if (confirmedRoom != null && confirmedRoom == GuideRoom)
                VoiceAction("voice.leave", confirmedRoom: confirmedRoom);
        }

        internal async void VoiceAction(string command, string incoming = null, string confirmedRoom = null)
        {
            if (voicePending || !Enabled || session == "" || session != bridge.Session || command == null) return;
            var id = profile;
            var account = session;
            var active = LocalVoice;
            var elsewhere = bridge.Flag("InVoiceElsewhere");
            var oldRoom = VoiceRoom;
            var local = command == "voice.mute" || command == "voice.deafen" || command == "voice.leave";
            if (local && !active || !local && pending) return;
            if (local && bridge.Busy)
            {
                // Never queue a late audio toggle or hang-up behind a slow read.
                retryVoiceRoom = oldRoom;
                retryMuted = bridge.Flag("Muted");
                retryDeafened = bridge.Flag("Deafened");
                VoiceNotice = Words.Say(command == "voice.mute" && !retryMuted && !retryDeafened
                    ? "NagiCoreTextDiscordMicLive" : "NagiCoreTextDiscordVoiceBusy");
                UpdateVoice();
                return;
            }
            if (command == "voice.leave")
            {
                if (confirmedRoom == null)
                {
                    if (!confirm("NagiCoreTextDiscordLeavePrompt", "NagiCoreTextDiscordLeave")) return;
                }
                else if (confirmedRoom != GuideRoom) return;
            }
            else if (!local && command != "voice.dismiss" && !AllowJoin(active)) return;
            if (!Enabled || profile != id || account != bridge.Session || active != LocalVoice ||
                active && VoiceRoom != oldRoom || elsewhere != bridge.Flag("InVoiceElsewhere")) return;
            if (incoming != null && (!bridge.Flag("HasIncomingCall") || incoming != bridge.Text("IncomingCallId"))) return;
            if (command == "voice.dismiss" && !Ringing) return;
            if (command == "voice.call" && (!bridge.Flag("CallsHere") || target == null || target != bridge.Text("OpenConversation"))) return;
            if (command.StartsWith("voice.join:") && (command != room || server != bridge.Text("OpenGuildId") ||
                bridge.Rows("Channels").Count(r => Flag(r, "IsVoice") && Text(r, "OpenCommand") == room) != 1)) return;
            if (command == "voice.mute") command += bridge.Flag("Muted") ? ":off" : ":on";
            if (command == "voice.deafen") command += bridge.Flag("Deafened") ? ":off" : ":on";
            retryVoiceRoom = null;
            voicePending = true;
            VoiceNotice = Words.Say(command == "voice.leave" ? "NagiCoreTextDiscordLeaving"
                : command.StartsWith("voice.mute:") || command.StartsWith("voice.deafen:") ? "NagiCoreTextDiscordAudio"
                : command.StartsWith("voice.join") || command == "voice.answer" || command == "voice.call"
                    ? "NagiCoreTextDiscordConnecting" : "NagiCoreTextLoading");
            if (Open && !pending && retry == null) { notice = VoiceNotice; Notify(nameof(Notice)); }
            UpdateVoice();
            var result = await bridge.Execute(command, account);
            voicePending = false;
            VoiceNotice = null;
            if (!Enabled || profile != id || account != bridge.Session) return;
            if (result != DiscordResult.Ok) VoiceNotice = Words.Say("NagiCoreTextDiscordFailed");
            if (Open && !pending)
            {
                if (retry == null) notice = VoiceNotice;
                Refresh();
            }
            UpdateVoice();
        }
    }
}
