using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Cache;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    public sealed partial class DiscordScreen
    {
        private readonly PictureCache<BitmapImage> portraits = new PictureCache<BitmapImage>(64);
        private readonly PictureCache<DiscordItem[]> conversations = new PictureCache<DiscordItem[]>(8);
        private readonly PictureCache<string> friendTargets = new PictureCache<string>(32);
        private readonly PictureCache<DiscordItem[]> cachedChannels = new PictureCache<DiscordItem[]>(8);
        private readonly Dictionary<string, DiscordItem[]> cachedLists = new Dictionary<string, DiscordItem[]>();
        private readonly Dictionary<string, Task<DiscordResult>> listRequests = new Dictionary<string, Task<DiscordResult>>();
        private bool refreshingList;
        public bool RefreshingList { get => refreshingList; private set => Set(ref refreshingList, value); }

        private string ListCommand()
        {
            switch (list)
            {
                case "Friends": return "friends.list:all";
                case "Dms": return "dms.list:home";
                case "Servers": return "refresh";
                case "Channels": return "guild.open:" + server;
                default: return null;
            }
        }

        private async Task<DiscordResult> Navigate(string command, int version, bool shareList)
        {
            // Back invalidates our view immediately. The bridge may still be finishing its previous read.
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            while (version == generation && session == bridge.Session && Open)
            {
                // A quick trip to Steam and back can overlap the original request.
                if (shareList && listRequests.TryGetValue(command, out var existing) && !existing.IsCompleted)
                    return await existing;
                if (!bridge.Busy)
                {
                    // Paging commands have no destination ID, so a different open view would page the wrong list.
                    if (pendingRead == ReadKind.Page && (target != null && target != bridge.Text("OpenConversation") ||
                        server != null && server != bridge.Text("OpenGuildId"))) return DiscordResult.Failed;
                    var request = bridge.Execute(command, session);
                    if (shareList) listRequests[command] = request;
                    return await request;
                }
                if (timeout.Elapsed >= TimeSpan.FromSeconds(20)) break;
                await Task.Delay(50);
            }
            return DiscordResult.Failed;
        }

        private DiscordItem[] CachedList()
        {
            if (list == "Channels") return cachedChannels.Get(server);
            return cachedLists.TryGetValue(list, out var rows) ? rows : null;
        }

        private void RememberList()
        {
            // Desktop can identify a server by its display name. Names aren't unique.
            if (list == "Channels" && !Numeric(server)) return;
            // Keep display data only. Live rows own commands and bridge object references.
            var rows = Entries.Take(100).Select(i => new DiscordItem
            {
                Id = i.Id, Label = i.Label, Detail = i.Detail, Ring = i.Ring,
                Initial = i.Initial, Avatar = i.Avatar, LoadPicture = Portrait,
                IsGroup = i.IsGroup, IsHeading = i.IsHeading, InFolder = i.InFolder, Selected = i.Selected, ActionKey = i.ActionKey,
                IsChannel = i.IsChannel, IsVoice = i.IsVoice, HasUnread = i.HasUnread, Unread = i.Unread
            }).ToArray();
            if (list == "Channels") cachedChannels.Add(server, rows);
            else cachedLists[list] = rows;
        }

        private string loading;
        private bool loadingList;
        private DiscordItem[] recent;
        private string recentTitle;
        public bool LoadingList { get => loadingList; private set => Set(ref loadingList, value); }
        public string Loading
        {
            get => loading;
            private set
            {
                if (value == null) LoadingList = RefreshingList = false;
                Set(ref loading, value);
            }
        }
        public DiscordItem[] Recent { get => recent; private set => Set(ref recent, value); }

        private void ShowRecentMessages(string key, string title)
        {
            Recent = conversations.Get(key);
            if (Recent == null) return;
            recentTitle = title;
            pane = 2;
            positions[2] = int.MaxValue;
            Sync(2, Recent);
            Notify(nameof(Title));
            Notify(nameof(HasDetails));
            Focus();
        }

        private void ForgetSession()
        {
            cachedChannels.Clear();
            cachedLists.Clear();
            listRequests.Clear();
            localFolders.Clear();
            portraits.Clear();
            conversations.Clear();
            friendTargets.Clear();
            Recent = null;
        }

        internal void LoadAlertPortrait(FriendFace face)
        {
            if (face?.AvatarUrl == null) return;
            var image = Portrait(face.AvatarUrl);
            if (image == null) return;
            if (!image.IsDownloading) face.Picture = image;
            else
            {
                // Keep the initial visible until the shared image has decoded successfully.
                EventHandler ready = null;
                ready = (s, e) =>
                {
                    image.DownloadCompleted -= ready;
                    face.Picture = image;
                };
                image.DownloadCompleted += ready;
            }
        }

        private BitmapImage Portrait(string url)
        {
            var existing = portraits.Get(url);
            if (existing != null) return existing;
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.UriCachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                image.DecodePixelWidth = 256;
                image.UriSource = new Uri(url);
                image.EndInit();
                if (image.IsDownloading)
                {
                    image.DownloadFailed += (s, e) =>
                    {
                        if (portraits.Get(url) == image) portraits.Remove(url);
                    };
                }
                portraits.Add(url, image);
                return image;
            }
            catch (Exception) { return null; }
        }

        // Desktop can return a label as an ID. Only stable numeric destinations can identify private history.
        private static bool Numeric(string value) => !string.IsNullOrEmpty(value) && value.All(c => c >= '0' && c <= '9');

        private void RememberMessages()
        {
            if (target == null || target != bridge.Text("OpenConversation") || session != bridge.Session) return;
            var parts = target.Split('/');
            if (parts.Length != 2 || parts[0] != "@me" && !Numeric(parts[0]) || !Numeric(parts[1])) return;
            var last = Details.Reverse().Where(i => i.IsMessage).Take(50).Reverse()
                .Select(i => new DiscordItem { Id = i.Id, Label = i.Label, Detail = i.Detail, Embeds = i.Embeds }).ToArray();
            if (last.Length == 0) conversations.Remove(target);
            else conversations.Add(target, last);
        }

        private string LoadingText(string command, string name)
        {
            if (command.StartsWith("status.set:")) return Words.Say("NagiCoreTextDiscordChangingStatus");
            if (command == "msgs.older") return Words.Say("NagiCoreTextDiscordLoadingHistory");
            if (command.EndsWith(".above") || command.EndsWith(".more")) return Words.Say("NagiCoreTextDiscordLoadingPage");
            if (list == "Channels" && command == ListCommand()) return Words.Say("NagiCoreTextDiscordLoadingChannels", serverName);
            if (name != null) return Words.Say("NagiCoreTextDiscordLoadingChat", name);
            if (list == "Friends") return Words.Say("NagiCoreTextDiscordLoadingFriends");
            if (list == "Dms") return Words.Say("NagiCoreTextDiscordLoadingDms");
            if (list == "Servers") return Words.Say("NagiCoreTextDiscordLoadingServers");
            return Words.Say("NagiCoreTextLoading");
        }
    }
}
