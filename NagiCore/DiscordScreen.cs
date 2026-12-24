using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using System.Windows.Threading;
using static Nagi.Core.DiscordAccess;

namespace Nagi.Core
{
    public sealed class DiscordItem : Observable
    {
        private bool focused;
        public string Id { get; internal set; }
        public string ActionKey { get; internal set; }
        public string ActionLabel => Words.Say(ActionKey);
        public bool HasAction => ActionKey != null && Select != null;
        public bool IsMessage => Id.StartsWith("msg/", StringComparison.Ordinal);
        public bool IsPaging => Id == "above" || Id == "more" || Id == "older";
        public bool IsGroup { get; internal set; }
        public bool IsHeading { get; internal set; }
        public bool InFolder { get; internal set; }
        public bool IsVoice { get; internal set; }
        public bool IsChannel { get; internal set; }
        public bool HasUnread { get; internal set; }
        public int Unread { get; internal set; }
        public FriendRing Ring { get; internal set; }
        public string Letter => Initial;
        internal Func<string, System.Windows.Media.Imaging.BitmapImage> LoadPicture;
        public System.Windows.Media.Imaging.BitmapImage Picture => Avatar == null ? null : LoadPicture?.Invoke(Avatar);
        public System.Windows.Visibility LetterVisibility => Avatar == null ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        public System.Windows.Visibility PictureVisibility => Avatar != null ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        internal Action Select;
        public string Label { get; internal set; }
        public string Detail { get; internal set; }
        public string Avatar { get; internal set; }
        public string Initial { get; internal set; }
        public bool HasFace => Initial != null;
        public bool HasDetail => !string.IsNullOrEmpty(Detail);
        public DiscordEmbed[] Embeds { get; internal set; } = Array.Empty<DiscordEmbed>();
        public bool HasEmbeds => Embeds.Length > 0;
        public bool Selected { get; internal set; }
        public bool Focused { get => focused; internal set => Set(ref focused, value); }
        public ICommand Pick { get; internal set; }
    }

    public sealed partial class DiscordScreen : Observable
    {
        private readonly DiscordAccess bridge;
        private readonly Func<string, string, string, string> editText;
        private readonly Func<string, string, bool> confirm;
        private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        private readonly List<INotifyCollectionChanged> watched = new List<INotifyCollectionChanged>();
        private readonly HashSet<INotifyPropertyChanged> observed = new HashSet<INotifyPropertyChanged>();
        private string profile, session = "", list, server, serverName, target, room, notice, retry;
        private int generation, pane;
        private readonly int[] positions = new int[3];
        private readonly HashSet<string> localFolders = new HashSet<string>();
        private bool pending, queued, enabled, open, rowsChanged;
        private enum ReadKind { None, List, Conversation, Page }
        private ReadKind pendingRead;
        private static readonly HashSet<string> SessionFields = new HashSet<string>
        {
            "MyStatus", "MyAvatar", "CanSetStatus", "DataSource", "DesktopAccount", "WebAccount", "AccountMismatch", "WebBlocked", "UsingDesktop", "LoggedIn",
            "InVoice", "Voice", "ConnectedChannel", "VoiceUsers", "Muted", "Deafened", "InVoiceElsewhere", "HasIncomingCall", "Ringing", "IncomingCallId", "IncomingCallName",
            "HasIncomingVideoCall", "IncomingCallAvatar"
        };
        private static readonly HashSet<string> ConversationFields = new HashSet<string>
        {
            "OpenGuildId", "OpenConversation", "OpenTitle", "CanSend", "CanType", "ComposeMode", "ComposeText",
            "HasComposeAttachments", "RecordingVoice", "HistoryDone", "CallsHere", "ComposerHint"
        };
        private DiscordItem focused;
        internal event Action Changed;
        internal event Action VoiceChanged;
        internal event Action<int, DiscordItem> Reveal;
        internal Func<DiscordItem, bool, bool> ScrollMessage { get; set; }
        public ObservableCollection<DiscordItem> Destinations { get; } = new ObservableCollection<DiscordItem>();
        public IEnumerable<DiscordItem> NavigationItems => Destinations.Take(session == "" ? 1 : 3);
        public IEnumerable<DiscordItem> CallActions => Destinations.Skip(session == "" ? 1 : 3);
        public bool ShowCallActions => CallActions.Any();
        public ObservableCollection<DiscordItem> Entries { get; } = new ObservableCollection<DiscordItem>();
        public ObservableCollection<DiscordItem> Details { get; } = new ObservableCollection<DiscordItem>();
        public bool Enabled { get => enabled; private set => Set(ref enabled, value); }
        public bool Open
        {
            get => open;
            private set
            {
                SteamTab.IsCurrent = !value;
                DiscordTab.IsCurrent = value;
                Set(ref open, value);
            }
        }
        public DiscordItem PreviewItem
        {
            get
            {
                var item = HasDetails || pending && !RefreshingList ? null : Entries.ElementAtOrDefault(positions[1]);
                return item == null || item.IsPaging || item.Id == "retry" ? null : item;
            }
        }
        public bool HasDetails => room != null || target != null || Recent != null;
        public DiscordItem Identity => Account == "" ? null : Face(new DiscordItem { Label = Account }, bridge.Text("MyAvatar"), bridge.Text("MyStatus"));
        public string Subtitle
        {
            get
            {
                if (Recent != null) return Words.Say("NagiCoreTextDiscordCached");
                if (pending && HasDetails) return Loading;
                if (pending && Entries.Count == 0) return ListTitle ?? Label(list);
                if (retry != null) return Entries.Count > 1 ? Words.Say("NagiCoreTextDiscordReadOnly") : "";
                var count = Entries.Count(i => !i.IsPaging && !i.IsGroup && !i.IsHeading);
                switch (list)
                {
                    case "Friends": return Words.Count(count, "NagiCoreTextDiscordFriendOne", "NagiCoreTextDiscordFriendMany");
                    case "Dms": return Words.Count(count, "NagiCoreTextDiscordChatOne", "NagiCoreTextDiscordChatMany");
                    case "Servers": return Words.Count(count, "NagiCoreTextDiscordServerOne", "NagiCoreTextDiscordServerMany");
                    case "Channels": return Words.Count(count, "NagiCoreTextDiscordChannelOne", "NagiCoreTextDiscordChannelMany");
                    default: return "";
                }
            }
        }
        internal string HintAction => pending ? null : AccountFocused ? "NagiCoreTextStatus"
            : focused?.Select == null ? null : focused.ActionKey ?? "NagiCoreTextSelect";
        public string Account => Open && session != "" ? bridge.Account : "";
        public string Notice => notice;
        public string ListTitle => serverName;
        public string Title => target != null || Recent != null
            ? (serverName == null ? "" : serverName + "  /  ") + (Recent != null ? recentTitle : bridge.Text("OpenTitle"))
            : room == null ? "" : Text(RoomRow, "Name");
        public SectionTab DiscordTab { get; }
        public SectionTab SteamTab { get; }
        internal bool AtTop => !editing && !StatusOpen && (AccountFocused || !CanSetStatus && pane == 0 && positions[0] == 0);
        private bool WaitingForContent => pending && !RefreshingList && Recent == null;
        internal HintPlace Hints => editing ? HintPlace.Keyboard : StatusOpen ? HintPlace.FriendStatus
            : WaitingForContent ? (pendingRead == ReadKind.None ? HintPlace.DiscordNavigation : HintPlace.Discord)
            : pane == 0 && !AccountFocused ? HintPlace.DiscordNavigation
            : !AccountFocused && Writable ? HintPlace.DiscordWrite : HintPlace.Discord;
        private object RoomRow => room == null ? null : bridge.Rows("Channels").FirstOrDefault(r => Text(r, "OpenCommand") == room);

        internal DiscordScreen(DiscordAccess bridge, Func<string, string, string, string> editText, Func<string, string, bool> confirm)
        {
            this.bridge = bridge;
            this.editText = editText;
            this.confirm = confirm;
            PickAccount = new ActionCommand(OpenStatus);
            DiscordTab = new SectionTab("NagiCoreTextDiscordSettingLabel", Enter);
            SteamTab = new SectionTab("NagiCoreTextSteam", Close) { IsCurrent = true };
        }

        internal void Configure(string path, bool allowed)
        {
            allowed &= bridge.Ready;
            if (profile == path && Enabled == allowed) return;
            if (Enabled)
            {
                bridge.Root.PropertyChanged -= OnBridge;
                if (Read(bridge.Root, "VoiceUsers") is INotifyCollectionChanged previous) previous.CollectionChanged -= OnParticipants;
            }
            Close();
            ForgetSession();
            profile = path;
            VoiceNotice = null;
            Enabled = allowed;
            StartSession(allowed ? bridge.Session : "");
            if (allowed)
            {
                bridge.Root.PropertyChanged += OnBridge;
                if (Read(bridge.Root, "VoiceUsers") is INotifyCollectionChanged participants) participants.CollectionChanged += OnParticipants;
            }
            UpdateVoice();
        }

        private void OnBridge(object sender, PropertyChangedEventArgs args)
        {
            if (!Enabled) return;
            var key = args?.PropertyName;
            if (sender == bridge.Root && (key == "NotificationSeq" || key == "UnreadDms" || key == "TotalMentions"))
            {
                if (key == "NotificationSeq") OnNotification();
                else QueueUnread();
                return;
            }
            if (sender == bridge.Root && string.IsNullOrEmpty(key)) QueueUnread();
            var itemChange = sender != bridge.Root || string.IsNullOrEmpty(key);
            if (!itemChange && !SessionFields.Contains(key) && (!Open ||
                !ConversationFields.Contains(key) && !key.EndsWith("Done", StringComparison.Ordinal))) return;
            rowsChanged |= itemChange || key.EndsWith("Done", StringComparison.Ordinal);
            if (queued) return;
            queued = true;
            dispatcher.BeginInvoke(new Action(() =>
            {
                queued = false;
                var reloadRows = rowsChanged;
                rowsChanged = false;
                if (!Enabled) return;
                if (session != bridge.Session)
                {
                    VoiceNotice = null;
                    Reset();
                    ForgetSession();
                    StartSession(bridge.Session);
                    if (Open) Setup();
                }
                else if (Open && session == "") Setup();
                else if (Open && !pending)
                {
                    if (target != null && bridge.Text("OpenConversation") != target ||
                        server != null && retry == null && bridge.Text("OpenGuildId") != server)
                    {
                        Reset();
                        notice = Words.Say("NagiCoreTextDiscordChanged");
                        Refresh();
                    }
                    else if (reloadRows || target != null || room != null) Refresh(reloadRows);
                    else
                    {
                        RefreshStatus();
                        Sync(0, Navigation());
                        Focus();
                    }
                }
                UpdateVoice();
            }), DispatcherPriority.Background);
        }

        private void OnParticipants(object sender, NotifyCollectionChangedEventArgs args) =>
            OnBridge(bridge.Root, new PropertyChangedEventArgs("VoiceUsers"));

        private void OnList(object sender, NotifyCollectionChangedEventArgs args) => OnBridge(sender, null);

        private void Unwatch()
        {
            foreach (var source in watched) source.CollectionChanged -= OnList;
            foreach (var source in observed) source.PropertyChanged -= OnBridge;
            watched.Clear();
            observed.Clear();
        }

        private void ObserveRow(object row)
        {
            if (row is INotifyPropertyChanged source && observed.Add(source)) source.PropertyChanged += OnBridge;
        }

        private void Observe(string name)
        {
            if (Read(bridge.Root, name) is INotifyCollectionChanged collection)
            {
                collection.CollectionChanged += OnList;
                watched.Add(collection);
            }
        }

        private void CancelRead()
        {
            generation++;
            pendingRead = ReadKind.None;
            pending = false;
            Loading = null;
        }

        private void Reset()
        {
            CancelRead();
            AccountFocused = StatusOpen = false;
            Unwatch();
            ClearConversation();
            list = server = serverName = notice = retry = null;
            pane = 0;
            Array.Clear(positions, 0, positions.Length);
            Destinations.Clear();
            Notify(nameof(ShowCallActions));
            Entries.Clear();
            Details.Clear();
            if (focused != null) focused.Focused = false;
            focused = null;
            Notify(nameof(PreviewItem));
            Notify(nameof(Account));
            Notify(nameof(Subtitle));
        }

        internal void Enter()
        {
            if (!Enabled || Open) return;
            Open = true;
            if (session != bridge.Session)
            {
                ForgetSession();
                StartSession(bridge.Session);
            }
            Notify(nameof(Account));
            RefreshStatus();
            if (session == "") Setup();
            else Browse("Friends");
        }

        internal void Close()
        {
            if (!Open) return;
            RememberMessages();
            Open = false;
            Reset();
            Changed?.Invoke();
        }

        private void Setup()
        {
            notice = Words.Say(bridge.Flag("AccountMismatch") ? "NagiCoreTextDiscordMismatch"
                : bridge.Flag("WebBlocked") ? "NagiCoreTextDiscordBlocked" : "NagiCoreTextDiscordLogin");
            if (session != "") notice = null;
            Refresh();
        }

        private static string Label(string key) => key == "Friends" ? Words.Say("NagiCoreTextFriends")
            : key == "Dms" ? Words.Say("NagiCoreTextDiscordMessages") : key == "Servers" ? Words.Say("NagiCoreTextDiscordServers") : "";

        private void Browse(string name, string guild = null, string title = null)
        {
            if (pending || session == "" || session != bridge.Session) return;
            ClearConversation();
            Unwatch();
            server = guild;
            serverName = title;
            list = name;
            pane = 1;
            positions[1] = 0;
            Entries.Clear();
            Notify(nameof(Title));
            Notify(nameof(ListTitle));
            Notify(nameof(HasDetails));
            Command(ListCommand());
        }

        private async void Command(string command, Action success = null, string name = null, string preview = null, object folder = null)
        {
            if (pending || !Open || session == "" || session != bridge.Session || string.IsNullOrEmpty(command)) return;
            var version = ++generation;
            notice = retry = null;
            if (Destinations.Count == 0 || Entries.Count == 0) Sync(0, Navigation());
            var loadingDestination = command == ListCommand();
            pendingRead = loadingDestination ? ReadKind.List : name != null ? ReadKind.Conversation
                : command == "msgs.older" || command.EndsWith(".above") || command.EndsWith(".more")
                    ? ReadKind.Page : ReadKind.None;
            pending = true;
            var cached = loadingDestination ? CachedList() : null;
            if (cached != null && cached.Length > 0)
            {
                RefreshingList = true;
                Sync(1, cached);
                Focus();
            }
            if (preview != null) ShowRecentMessages(preview, name);
            LoadingList = !RefreshingList && !HasDetails && name == null;
            Loading = LoadingText(command, name);
            Notify(nameof(PreviewItem));
            Notify(nameof(Subtitle));
            Notify(nameof(Notice));
            Changed?.Invoke();
            var result = pendingRead == ReadKind.None ? await bridge.Execute(command, session)
                : await Navigate(command, version, loadingDestination && server == null);
            if (version != generation) return;
            pendingRead = ReadKind.None;
            pending = false;
            Loading = null;
            if (session != bridge.Session) { OnBridge(this, null); return; }
            if (loadingDestination && server != null && result == DiscordResult.Ok && !ConfirmServer())
                result = DiscordResult.Failed;
            if (folder != null && bridge.Rows("Servers").Contains(folder) && !Flag(folder, "Expanded") && FolderIds(folder).Any())
                localFolders.Add(command);
            else if (result == DiscordResult.Ok) success?.Invoke();
            else
            {
                notice = Words.Say(command == "friends.list:all" && bridge.Flag("UsingDesktop")
                    ? "NagiCoreTextDiscordDesktopFriends" : "NagiCoreTextDiscordFailed");
                if (loadingDestination || Entries.Count == 0) retry = list == "Dms" ? ListCommand() : command;
                if (loadingDestination) Entries.Clear();
            }
            if (Recent != null)
            {
                if (target == null)
                {
                    conversations.Remove(preview);
                    pane = 1;
                }
                Recent = null;
                recentTitle = null;
            }
            Refresh();
            if (name != null && target != null) RememberMessages();
            var updatedList = result == DiscordResult.Ok && (loadingDestination || command.StartsWith("category.toggle:"));
            if (updatedList || list == "Servers" && command.StartsWith("folder.toggle:")) RememberList();
        }

        // Desktop can fail to press a folder while its window is in the background.
        // The public folder metadata still gives us the ordered IDs and up to four named previews.
        private static IEnumerable<string> FolderIds(object folder) =>
            (Read(folder, "GuildIds") as IEnumerable<string> ?? Enumerable.Empty<string>()).Where(Numeric).Distinct();

        private IEnumerable<DiscordItem> FolderMembers(object folder)
        {
            var previews = Read(folder, "Preview") as IEnumerable<object> ?? Enumerable.Empty<object>();
            var number = 0;
            foreach (var id in FolderIds(folder))
            {
                number++;
                var preview = previews.FirstOrDefault(p => Text(p, "Id") == id);
                var name = Text(preview, "Name");
                var unnamed = name == "";
                if (unnamed) name = Words.Say("NagiCoreTextDiscordServerNumber", number);
                var command = "guild.open:" + id;
                var item = Item(command, name, () =>
                {
                    if (list == "Servers" && bridge.Rows(list).Contains(folder) && FolderIds(folder).Contains(id))
                        Browse("Channels", id, name);
                });
                if (unnamed) item.Detail = Words.Say("NagiCoreTextDiscordFolderUnknown");
                item.InFolder = true;
                item.ActionKey = "NagiCoreTextDiscordChannels";
                yield return Face(item, Text(preview, "IconUrl"), "");
            }
        }

        private bool ConfirmServer()
        {
            if (bridge.Text("OpenGuildId") != server) return false;
            if (Numeric(server) && bridge.Rows("Channels").Select(row => Text(row, "GuildId"))
                .Any(id => Numeric(id) && id != server)) return false;

            var current = Read(bridge.Root, "OpenServer");
            var resolved = Text(current, "Id") == server ? Text(current, "Name") : "";
            if (resolved != "") serverName = resolved;
            return true;
        }

        private void OpenRow(object row)
        {
            var command = Text(row, "OpenCommand");
            var id = Text(row, "Id");
            if (command == "" || !bridge.Rows(list).Contains(row)) return;
            if (Flag(row, "IsFolder"))
            {
                if (localFolders.Remove(command)) { notice = null; Refresh(); RememberList(); }
                else Command(command, folder: Flag(row, "Expanded") ? null : row);
                return;
            }
            if (Flag(row, "IsCategory")) { Command(command); return; }
            if (id == "") return;
            if (list == "Servers")
            {
                if (command == "guild.open:" + id) Browse("Channels", id, Text(row, "Name"));
                return;
            }
            if (Flag(row, "IsVoice"))
            {
                room = command;
                pane = 2;
                positions[2] = 0;
                Refresh();
                return;
            }
            if (Unsupported(row)) return;
            var expected = list == "Dms" ? "@me/" + id : list == "Channels" ? server + "/" + id : null;
            OpenConversation(command, id, Text(row, "Name"), expected);
        }

        private void OpenConversation(string command, string id, string name, string expected)
        {
            var previous = bridge.Text("OpenConversation");
            Command(command, () =>
            {
                var key = bridge.Text("OpenConversation");
                if (key == "" || key.EndsWith("?") || server != null && bridge.Text("OpenGuildId") != server ||
                    (expected != null ? key != expected :
                    !key.StartsWith("@me/") || key == previous && bridge.Text("OpenTitle") != name))
                {
                    notice = Words.Say("NagiCoreTextDiscordChanged");
                    return;
                }
                target = key;
                if (list == "Friends" && Numeric(id)) friendTargets.Add(id, key);
                pane = 2;
                // Keep the reading position if the player scrolled up during the refresh.
                if (Recent == null || positions[2] == Details.Count - 1) positions[2] = int.MaxValue;
            }, name, expected ?? (Numeric(id) ? friendTargets.Get(id) : null));
        }

        private bool Unsupported(object row) => list == "Channels" && !Flag(row, "IsCategory") && !Flag(row, "IsVoice")
            && Text(row, "Kind") != "text" && Text(row, "Kind") != "announcement";

        private IEnumerable<DiscordItem> Navigation()
        {
            if (session == "")
            {
                yield return Item("retry", Words.Say("NagiCoreTextTryAgain"), () => { Close(); Enter(); });
                yield break;
            }
            foreach (var key in new[] { "Friends", "Dms", "Servers" })
            {
                var entry = Item(key, Label(key), () => Browse(key));
                if (key == "Dms")
                {
                    entry.Unread = unreadDms;
                    entry.HasUnread = HasUnread;
                }
                entry.Selected = list == key || key == "Servers" && server != null;
                yield return entry;
            }
            foreach (var action in VoiceActions()) yield return action;
        }

        private DiscordItem Face(DiscordItem item, string url, string status)
        {
            item.LoadPicture = Portrait;
            item.Initial = System.Globalization.StringInfo.GetNextTextElement(item.Label);
            item.Avatar = PortraitUrl(url);
            item.Ring = RingFor(status);
            return item;
        }

        internal static string PortraitUrl(string url)
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
                (uri.Host == "cdn.discordapp.com" || uri.Host == "media.discordapp.net"))
            {
                // Discord often supplies a tiny rail icon. Use a WPF-readable size for the shared portrait.
                var path = uri.AbsolutePath;
                var portrait = uri.Host == "cdn.discordapp.com" && (path.StartsWith("/icons/") || path.StartsWith("/avatars/"));
                return portrait && (uri.Query == "" || uri.Query.StartsWith("?size=") && !uri.Query.Contains("&"))
                    ? new UriBuilder(uri) { Path = System.IO.Path.ChangeExtension(path, "png"), Query = "size=256" }.Uri.AbsoluteUri
                    : url;
            }
            return null;
        }

        private static FriendRing RingFor(string status)
        {
            switch (status)
            {
                case "online": return FriendRing.Online;
                case "streaming": return FriendRing.Game;
                case "invisible": return FriendRing.Hidden;
                case "idle":
                case "dnd": return FriendRing.Away;
                default: return FriendRing.None;
            }
        }

        private static string Presence(string status)
        {
            switch (status)
            {
                case "online": return Words.Say("NagiCoreTextOnline");
                case "offline":
                case "invisible": return Words.Say("NagiCoreTextOffline");
                case "idle": return Words.Say("NagiCoreTextAway");
                case "dnd": return Words.Say("NagiCoreTextBusy");
                case "streaming": return Words.Say("NagiCoreTextStreaming");
                default: return "";
            }
        }

        private static bool Available(FriendRing ring) => ring == FriendRing.Online || ring == FriendRing.Game || ring == FriendRing.Away;

        private static IEnumerable<DiscordItem> Grouped(string id, string key, List<DiscordItem> friends)
        {
            if (friends.Count == 0) yield break;
            yield return new DiscordItem { Id = "heading/" + id, Label = Words.Say(key, friends.Count), IsHeading = true };
            foreach (var friend in friends) yield return friend;
        }

        // Headings label the Friends groups but never take focus.
        private static int NextFocusable(IList<DiscordItem> rows, int from, int step)
        {
            for (var at = from + step; at >= 0 && at < rows.Count; at += step)
                if (!rows[at].IsHeading) return at;
            return -1;
        }

        private IEnumerable<DiscordItem> Browser()
        {
            if (list == null) yield break;
            if (retry != null)
            {
                yield return Item("retry", Words.Say("NagiCoreTextTryAgain"), () => Command(retry));
                foreach (var entry in CachedList() ?? Array.Empty<DiscordItem>()) yield return entry;
                yield break;
            }
            var unreadFriends = list == "Friends" ? UnreadFriends() : null;
            var online = list == "Friends" ? new List<DiscordItem>() : null;
            var offline = online == null ? null : new List<DiscordItem>();
            var prefix = list.ToLowerInvariant();
            if (false.Equals(Read(bridge.Root, list + "TopDone")))
                yield return Item("above", Words.Say("NagiCoreTextDiscordAbove"), () => Command(prefix + ".above"));
            foreach (var row in bridge.Rows(list))
            {
                ObserveRow(row);
                var title = Text(row, "Name");
                if (title == "") title = Words.Say("NagiCoreTextDiscordUnknown");
                var detail = Unsupported(row) ? Words.Say("NagiCoreTextDiscordUnsupported")
                    : Flag(row, "IsVoice") ? Words.Say("NagiCoreTextDiscordRoom")
                    : string.Join(" · ", new[] { Presence(Text(row, "Status")), Text(row, "Subtext") }.Where(t => t != ""));
                var folder = Flag(row, "IsFolder");
                var item = Item(Text(row, "OpenCommand"), title, () => OpenRow(row), detail);
                if (list == "Dms") SetBadge(item, row);
                else if (unreadFriends != null)
                {
                    var id = Text(row, "Id");
                    if (Numeric(id) && (unreadFriends.TryGetValue(id, out var dm) ||
                        unreadFriends.TryGetValue(friendTargets.Get(id) ?? "", out dm))) SetBadge(item, dm);
                }
                if (folder && Flag(row, "Expanded")) localFolders.Remove(item.Id);
                var local = folder && localFolders.Contains(item.Id);
                var expanded = folder ? local || Flag(row, "Expanded") : !Flag(row, "Collapsed");
                item.IsGroup = folder || Flag(row, "IsCategory");
                item.InFolder = list == "Servers" && Flag(row, "InFolder");
                item.IsVoice = Flag(row, "IsVoice");
                item.IsChannel = list == "Channels" && !item.IsGroup && !item.IsVoice;
                if (Unsupported(row) || item.Id == "") item.Select = null;
                else if (item.IsGroup) item.ActionKey = expanded ? "NagiCoreTextDiscordCollapse" : "NagiCoreTextDiscordExpand";
                else if (item.IsVoice) item.ActionKey = "NagiCoreTextDiscordPreview";
                else if (list == "Servers") item.ActionKey = "NagiCoreTextDiscordChannels";
                else item.ActionKey = list == "Friends" ? "NagiCoreTextMessage" : "NagiCoreTextDiscordRead";
                if (list == "Friends" || list == "Dms") Face(item, Text(row, "AvatarUrl"), Text(row, "Status"));
                else if (list == "Servers" && !item.IsGroup) Face(item, Text(row, "IconUrl"), "");
                item.Selected = Flag(row, "IsOpen") || Flag(row, "Selected") || item.Id == room;
                if (online != null)
                {
                    (Available(item.Ring) ? online : offline).Add(item);
                    continue;
                }
                yield return item;
                if (local)
                    foreach (var member in FolderMembers(row)) yield return member;
            }
            if (online != null)
            {
                foreach (var item in Grouped("online", "NagiCoreTextOnline0", online)) yield return item;
                foreach (var item in Grouped("offline", "NagiCoreTextOffline0", offline)) yield return item;
            }
            if (false.Equals(Read(bridge.Root, list + "Done")))
                yield return Item("more", Words.Say("NagiCoreTextDiscordMore"), () => Command(prefix + ".more"));
        }

        private DiscordItem Item(string id, string label, Action action, string detail = null)
        {
            var item = new DiscordItem { Id = id, Label = label, Detail = detail, Select = action };
            item.Pick = new ActionCommand(() =>
            {
                if (!Open || editing) return;
                if (pending)
                {
                    if (pendingRead == ReadKind.None) return;
                    if (CallActions.Contains(item))
                    {
                        if (id == "mute" || id == "deafen" || id == "leave") item.Select?.Invoke();
                        return;
                    }
                    if (!NavigationItems.Contains(item)) return;
                    CancelRead();
                }
                AccountFocused = StatusOpen = false;
                var column = Destinations.Contains(item) ? 0 : Entries.Contains(item) ? 1 : 2;
                var at = Items(column).IndexOf(item);
                if (at < 0) return;
                if (column != 2) RememberMessages();
                if (column == 1 && (room != null || target != null))
                {
                    ClearConversation();
                    Notify(nameof(Title));
                }
                pane = column;
                positions[pane] = at;
                Focus();
                item.Select?.Invoke();
            });
            return item;
        }

        private ObservableCollection<DiscordItem> Items(int column) => column == 0 ? Destinations : column == 1 ? Entries : Details;

        private void Refresh(bool refreshList = true)
        {
            if (!pending && (refreshList || room != null))
            {
                Unwatch();
                if (list != null) Observe(list);
                if (list == "Friends") Observe("Dms");
                if (target != null) Observe("Messages");
                Sync(1, Browser());
                if (list == "Dms" && target != null)
                {
                    var at = Entries.ToList().FindIndex(i => i.Id == "dm.open:" + target.Substring(4));
                    if (at >= 0) positions[1] = at;
                }
            }
            Sync(0, Navigation());
            if (Recent == null) Sync(2, Conversation());
            Notify(nameof(HasDetails));
            RefreshStatus();
            Notify(nameof(Subtitle));
            Notify(nameof(PreviewItem));
            if (list != null && Entries.Count == 0 && notice == null && target == null) notice = Words.Say("NagiCoreTextDiscordEmpty");
            else if (Entries.Count > 0 && notice == Words.Say("NagiCoreTextDiscordEmpty")) notice = null;
            Notify(nameof(Title));
            Notify(nameof(ListTitle));
            Notify(nameof(Notice));
            Notify(nameof(Account));
            Focus();
        }

        private void Sync(int column, IEnumerable<DiscordItem> updated)
        {
            var rows = Items(column);
            var enteringList = column == 1 && rows.Count == 0;
            var badgeChanged = false;
            var previous = rows.ElementAtOrDefault(positions[column]);
            // Page controls move as results arrive. Step from the adjacent row into the new page.
            var step = previous?.IsPaging == true ? (previous.Id == "more" ? 1 : -1) : 0;
            var anchorAt = positions[column] - step;
            while (step != 0 && rows.ElementAtOrDefault(anchorAt)?.IsHeading == true) anchorAt -= step;
            var anchor = rows.ElementAtOrDefault(anchorAt)?.Id;
            var index = 0;
            foreach (var next in updated)
            {
                if (next.Id == anchor && !string.IsNullOrEmpty(anchor)) positions[column] = Math.Max(0, index + step);
                if (index == rows.Count) rows.Add(next);
                else
                {
                    var value = rows[index];
                    var sameBadge = value.HasUnread == next.HasUnread && value.Unread == next.Unread;
                    badgeChanged |= !sameBadge;
                    if (!sameBadge || value.Id != next.Id || value.Label != next.Label || value.Detail != next.Detail ||
                        (value.Embeds != next.Embeds && !value.Embeds.SequenceEqual(next.Embeds)) ||
                        value.Selected != next.Selected || value.Avatar != next.Avatar || value.Ring != next.Ring ||
                        value.ActionKey != next.ActionKey || value.InFolder != next.InFolder ||
                        (value.Pick == null) != (next.Pick == null)) rows[index] = next;
                    else value.Select = next.Select;
                }
                index++;
            }
            while (rows.Count > index) rows.RemoveAt(rows.Count - 1);
            if (column == 0)
            {
                Notify(nameof(NavigationItems));
                Notify(nameof(CallActions));
                Notify(nameof(ShowCallActions));
            }
            if (column == 1 && badgeChanged && !pending && retry == null && list != null) RememberList();
            if (enteringList)
            {
                var first = rows.FirstOrDefault(r => !r.IsPaging && !r.IsGroup && !r.IsHeading && (r.Select != null || RefreshingList));
                positions[column] = first == null ? 0 : rows.IndexOf(first);
            }
            // The next row can be Join call, which a late press meant for Decline must not reach.
            if (column == 0 && previous?.Id == "decline" && rows.All(r => r.Id != "decline")) positions[0] = 0;
            positions[column] = Math.Min(positions[column], Math.Max(0, index - 1));
            if (rows.ElementAtOrDefault(positions[column])?.IsHeading == true)
            {
                var toward = step < 0 ? -1 : 1;
                var near = NextFocusable(rows, positions[column], toward);
                if (near < 0) near = NextFocusable(rows, positions[column], -toward);
                positions[column] = Math.Max(0, near);
            }
        }

        private void Focus()
        {
            if (Items(pane).Count == 0) pane = 0;
            var next = AccountFocused ? null : Items(pane).ElementAtOrDefault(positions[pane]);
            if (focused != next)
            {
                if (focused != null) focused.Focused = false;
                focused = next;
                if (focused != null) focused.Focused = true;
                Notify(nameof(PreviewItem));
            }
            if (focused != null && !editing) Reveal?.Invoke(pane, focused);
            Changed?.Invoke();
        }

        internal void Handle(NagiAction action, bool press)
        {
            if (editing) return;
            if (press && action == NagiAction.PreviousTab) { Close(); return; }
            if (press && action == NagiAction.Back && pendingRead != ReadKind.None)
            {
                if (pendingRead == ReadKind.Page || pendingRead == ReadKind.Conversation && Recent == null)
                {
                    CancelRead();
                    Refresh();
                    return;
                }
                if (pendingRead == ReadKind.List && server == null && !RefreshingList)
                {
                    CancelRead();
                    list = null;
                    pane = 0;
                    Refresh();
                    return;
                }
                if (Recent != null || server != null)
                {
                    if (pendingRead == ReadKind.List) pane = 1;
                    CancelRead();
                }
            }
            if (WaitingForContent) return;
            if (AccountFocused) { HandleAccount(action, press); return; }
            if (!pending && press && action == NagiAction.MoveUp && pane != 2 && NextFocusable(Items(pane), positions[pane], -1) < 0 && CanSetStatus)
            {
                AccountFocused = true;
                Focus();
                return;
            }
            if (press && action == NagiAction.Back)
            {
                if (pane == 2)
                {
                    RememberMessages();
                    ClearConversation();
                    pane = 1;
                    notice = null;
                    if (list == "Dms" && Entries.Count == 0) Browse("Dms");
                    else Refresh();
                }
                else if (pane == 1 && server != null)
                {
                    var previous = server;
                    server = serverName = null;
                    list = "Servers";
                    retry = notice = null;
                    Refresh();
                    positions[1] = Math.Max(0, Entries.ToList().FindIndex(i => i.Id == "guild.open:" + previous));
                    Focus();
                }
                else if (pane == 1) { pane = 0; Focus(); }
                return;
            }
            if (press && action == NagiAction.GameMenu && Writable) { BeginEdit(); return; }
            if (press && action == NagiAction.Confirm) { if (focused?.Select != null) focused.Pick.Execute(null); return; }
            if (action == NagiAction.MoveLeft && pane == 1) { pane = 0; Focus(); return; }
            if (action == NagiAction.MoveLeft && pane == 2) { Handle(NagiAction.Back, true); return; }
            if (action == NagiAction.MoveRight && pane == 0 && Entries.Count > 0) pane = Details.Count > 0 ? 2 : 1;
            if (pane == 2 && focused?.IsMessage == true && (action == NagiAction.MoveUp || action == NagiAction.MoveDown)
                && ScrollMessage?.Invoke(focused, action == NagiAction.MoveDown) == true) return;
            var rows = Items(pane);
            var next = action == NagiAction.MoveUp ? NextFocusable(rows, positions[pane], -1)
                : action == NagiAction.MoveDown ? NextFocusable(rows, positions[pane], 1)
                : action == NagiAction.JumpToFirst ? Math.Max(0, NextFocusable(rows, -1, 1)) : -1;
            if (next >= 0) positions[pane] = next;
            Focus();
        }
    }
}
