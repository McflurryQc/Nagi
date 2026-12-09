using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    // Everything Steam for the signed-in profile: its login and status files, the connection, friends, profiles and
    // friends' recent games.
    public sealed class SteamAccount
    {
        public const string StatusFileName = "steam-status.txt";

        public SteamAccount(Dispatcher ui, string dataFolder)
        {
            Connection = new SteamConnection(ui, dataFolder);
            Friends = new SteamFriends(Connection);
            Profiles = new SteamProfiles(Connection);
            Games = new FriendGames(Connection, Friends, Path.Combine(dataFolder, "friend-games.json"));
            Avatars = new SteamPictures(Path.Combine(dataFolder, "steam-avatars"), ui, 184, SteamPictures.AvatarFileName, "an avatar");
            Headers = new SteamPictures(Path.Combine(dataFolder, "steam-headers"), ui, 300, SteamPictures.HeaderFileName, "a game picture");
            AppDetails = new SteamAppDetails(Path.Combine(dataFolder, SteamAppDetails.FileName));
            AppDetails.Changed += Connection.RaiseChanged;
            Chat = new ChatStore(Connection, action => { if (ui == null) action(); else ui.BeginInvoke(action); });
        }

        public SteamConnection Connection { get; }
        public SteamFriends Friends { get; }
        public SteamProfiles Profiles { get; }
        public FriendGames Games { get; }
        public SteamPictures Avatars { get; }
        public SteamPictures Headers { get; }
        public SteamAppDetails AppDetails { get; }
        public ChatStore Chat { get; }

        public bool SignedIn => Connection.SignedIn;

        public void UseProfileFolder(string folder)
        {
            if (Connection.Login != null && string.Equals(Path.GetDirectoryName(Connection.Login.FilePath), folder, StringComparison.OrdinalIgnoreCase)) return;
            var login = new SteamLogin(Path.Combine(folder, SteamLogin.FileName));
            NagiLog.Info("Steam: this profile is " + (login.SignedIn ? "signed in" : "not signed in"));
            Connection.UseLogin(login, Path.Combine(folder, StatusFileName));
        }

        public List<FriendOfGame> FriendsOf(int? appId) =>
            appId == null || !SignedIn ? new List<FriendOfGame>() : GameFriends.For(appId.Value, Friends.List(), Games.Snapshot());
    }

    // Pictures from Steam's CDN (friends' avatars, games' store headers), downloaded once into a folder and decoded
    // small; a picture arrives through its callback on the UI thread. Only addresses its file name rule accepts are fetched.
    public sealed class SteamPictures
    {
        private readonly string folder;
        private readonly Dispatcher ui;
        private readonly int decodeWidth;
        private readonly Func<string, string> fileNameOf;
        private readonly string what;
        private readonly Dictionary<string, ImageSource> loaded = new Dictionary<string, ImageSource>();
        private readonly Dictionary<string, List<Action<ImageSource>>> waiting = new Dictionary<string, List<Action<ImageSource>>>();

        public SteamPictures(string folder, Dispatcher ui, int decodeWidth, Func<string, string> fileNameOf, string what)
        {
            this.folder = folder;
            this.ui = ui;
            this.decodeWidth = decodeWidth;
            this.fileNameOf = fileNameOf;
            this.what = what;
        }

        public Task<ImageSource> GetAsync(string url)
        {
            var name = fileNameOf(url);
            if (name == null) return Task.FromResult<ImageSource>(null);
            var completion = new TaskCompletionSource<ImageSource>();
            var cached = Get(url, name, image => completion.SetResult(image));
            return cached == null ? completion.Task : Task.FromResult(cached);
        }

        public ImageSource Get(string url, Action<ImageSource> ready) =>
            Get(url, fileNameOf(url), ready == null ? (Action<ImageSource>)null : image => { if (image != null) ready(image); });

        private ImageSource Get(string url, string name, Action<ImageSource> ready)
        {
            if (name == null) return null;
            lock (loaded)
            {
                if (loaded.TryGetValue(name, out var picture)) return picture;
                if (waiting.TryGetValue(name, out var callbacks))
                {
                    if (ready != null) callbacks.Add(ready);
                    return null;
                }

                waiting[name] = new List<Action<ImageSource>>();
                if (ready != null) waiting[name].Add(ready);
            }

            Task.Run(() => Fetch(url, name));
            return null;
        }

        public static string AvatarFileName(string url)
        {
            if (url == null) return null;
            var match = Regex.Match(url, @"^https://avatars\.steamstatic\.com/([0-9a-f]{40})_full\.jpg$");
            return match.Success ? match.Groups[1].Value + ".jpg" : null;
        }

        // Kept by app id: an old header stays until its file is deleted.
        public static string HeaderFileName(string url)
        {
            if (url == null) return null;
            var match = Regex.Match(url, @"^https://shared\.(?:akamai|cloudflare|fastly)\.steamstatic\.com/store_item_assets/steam/apps/(\d+)/(?:[0-9a-f]{40}/)?header\.jpg(?:\?t=\d+)?$");
            return match.Success ? match.Groups[1].Value + ".jpg" : null;
        }

        private void Fetch(string url, string name)
        {
            var path = Path.Combine(folder, name);
            ImageSource picture = null;
            try
            {
                if (!File.Exists(path))
                {
                    Directory.CreateDirectory(folder);
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (var web = new WebClient())
                    {
                        web.Headers[HttpRequestHeader.UserAgent] = "Nagi";
                        web.DownloadFile(url, path + ".part");
                    }

                    File.Move(path + ".part", path);
                }

                picture = ArtLoader.Decode(path, decodeWidth);
            }
            catch (Exception e) when (e is WebException || e is IOException || e is UnauthorizedAccessException || e is NotSupportedException)
            {
                NagiLog.Info("Steam: " + what + " could not be had (" + e.GetType().Name + ")");
            }

            List<Action<ImageSource>> callbacks;
            lock (loaded)
            {
                if (picture != null) loaded[name] = picture;
                waiting.TryGetValue(name, out callbacks);
                waiting.Remove(name);
            }

            if (callbacks == null || callbacks.Count == 0) return;
            ui.BeginInvoke(new Action(() =>
            {
                foreach (var callback in callbacks) callback(picture);
            }));
        }
    }
}
