using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed class AvatarView : Observable
    {
        private FriendRing ring;

        public FriendRing Ring
        {
            get => ring;
            internal set => Set(ref ring, value);
        }

        public AvatarView(string letter, Brush background, ImageSource picture)
        {
            Letter = letter;
            Background = background;
            Picture = picture;
        }

        public string Letter { get; }
        public Brush Background { get; }
        public ImageSource Picture { get; }
        public Visibility PictureVisibility => Picture == null ? Visibility.Collapsed : Visibility.Visible;
        public Visibility LetterVisibility => Picture == null ? Visibility.Visible : Visibility.Collapsed;
    }

    // Nagi profiles at run time: the first profile, signing in (settings file and Playnite's favorite flags), the
    // favorites the player changes, the last game played, and the avatar the top bar and the Quick menu show
    // (NagiProfileAvatar, NagiProfileName).
    public sealed class ProfileKeeper
    {
        private static readonly TimeSpan DisplayNameLimit = TimeSpan.FromSeconds(2);

        private readonly IPlayniteAPI api;
        private readonly string sharedSettings;
        private ResourceDictionary resources;
        private Dispatcher dispatcher;
        private SettingsStore settings;
        private bool madeFirst;
        private SteamAccount steam;
        private AvatarView localAvatar;
        private AvatarView displayedAvatar;
        private string avatarUrl;
        private ImageSource steamPicture;

        public string DisplayName { get; private set; }

        public ProfileKeeper(IPlayniteAPI api, string dataFolder, string sharedSettings)
        {
            this.api = api;
            this.sharedSettings = sharedSettings;
            Store = new ProfileStore(dataFolder);
        }

        public ProfileStore Store { get; }

        public bool Enabled { get; private set; }

        public ProfileRecord SignedIn => Enabled ? Store.SignedIn : null;

        internal bool NeedsFirstSetup => SignedIn?.NeedsSetup == true;

        public bool AskAtStart => Enabled && Store.Profiles.Count >= 2;

        public event Action SignedInChanged;

        // Before the first settings are read: which file holds the signed-in profile's settings.
        public string Begin()
        {
            var load = Store.Load(DateTime.Now);
            if (load == ProfilesLoad.Unreadable) return sharedSettings;
            if (load == ProfilesLoad.Damaged) NagiLog.Info("Profiles: the damaged profiles file was moved to " + Store.SetAside + "; starting as on the first time");
            Enabled = true;
            if (Store.Profiles.Count == 0) MakeFirst(load == ProfilesLoad.Missing && !File.Exists(sharedSettings));
            if (Store.SignedIn == null)
            {
                Store.SignedInId = Store.Profiles[0].Id;
                Store.Save();
            }

            NagiLog.Info($"Profiles: {Store.Profiles.Count} ({string.Join(", ", Store.Profiles.Select(p => p.Name))}), {Store.SignedIn.Name} signed in last");
            return Store.SettingsPath(Store.SignedInId);
        }

        public string SharedSettings => Enabled ? sharedSettings : null;

        private void MakeFirst(bool needsSetup)
        {
            var read = Task.Run(() => QuickMenuText.WindowsDisplayName());
            var display = read.Wait(DisplayNameLimit) && !read.IsFaulted ? read.Result : null;
            var name = ProfileRules.FirstName(QuickMenuText.PlayerName(display, Environment.UserName));
            var first = Store.Add(name, AvatarChoice.Color(0), DateTime.Now);
            first.NeedsSetup = needsSetup;
            madeFirst = true;
            Store.SignedInId = first.Id;
            var target = Store.SettingsPath(first.Id);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                if (File.Exists(sharedSettings)) File.Copy(sharedSettings, target, true);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Error("Profiles: the current settings could not be copied to the first profile", e);
            }

            Store.Save();
            NagiLog.Info($"Profiles: made the first profile, {name}, with the current settings");
        }

        // Once Playnite's library is loaded: its favorite flags are the last signed-in profile's (a favorite changed in
        // desktop mode stays with that profile), then the player's changes follow the signed-in profile.
        public void Attach(SettingsStore store, ResourceDictionary appResources, Dispatcher uiDispatcher, SteamAccount steamAccount)
        {
            settings = store;
            resources = appResources;
            dispatcher = uiDispatcher;
            if (!Enabled) return;
            steam = steamAccount;
            steam.Connection.Changed += RefreshAppearance;
            steam.Connection.LoginChanged += RefreshAppearance;
            store.Changed += (s, e) => RefreshAppearance();
            var profile = Store.SignedIn;
            profile.Favorites = api.Database.Games.Where(g => g.Favorite).Select(g => g.Id).ToList();
            var last = madeFirst ? api.Database.Games.Where(g => g.LastActivity != null).OrderByDescending(g => g.LastActivity).FirstOrDefault() : null;
            if (last != null)
            {
                profile.LastGameId = last.Id;
                profile.LastPlayedAt = last.LastActivity.Value.ToLocalTime();
            }

            Store.Save();
            NagiLog.Info($"Profiles: {profile.Name} has {profile.Favorites.Count} favorites");
            api.Database.Games.ItemUpdated += (s, e) =>
            {
                var changes = e.UpdatedItems?.Where(u => u.OldData != null && u.NewData != null && u.OldData.Favorite != u.NewData.Favorite)
                    .Select(u => new KeyValuePair<Guid, bool>(u.NewData.Id, u.NewData.Favorite)).ToList();
                if (changes == null || changes.Count == 0) return;
                dispatcher.BeginInvoke(new Action(() => FollowFavorites(changes)));
            };
            Publish();
        }

        private void FollowFavorites(List<KeyValuePair<Guid, bool>> changes)
        {
            var profile = SignedIn;
            if (profile == null) return;
            var changed = false;
            foreach (var change in changes.Where(c => ProfileFavorites.Follow(profile.Favorites, c.Key, c.Value)))
            {
                if (change.Value) profile.Favorites.Add(change.Key);
                else profile.Favorites.Remove(change.Key);
                changed = true;
            }

            if (!changed) return;
            Store.Save();
            NagiLog.Info($"Profiles: {profile.Name} now has {profile.Favorites.Count} favorites");
        }

        public void SignIn(Guid id)
        {
            var profile = Store.Find(id);
            if (!Enabled || profile == null) return;
            var changed = id != Store.SignedInId;
            Store.SignedInId = id;
            Store.Save();
            if (changed || settings.FilePath != Store.SettingsPath(id)) settings.SwitchTo(Store.SettingsPath(id));
            ApplyFavorites(profile);
            Publish();
            NagiLog.Info($"Profiles: {profile.Name} signed in");
            if (changed) SignedInChanged?.Invoke();
        }

        private void ApplyFavorites(ProfileRecord profile)
        {
            var games = api.Database.Games.ToList();
            var flip = ProfileFavorites.ToFlip(games.Select(g => new KeyValuePair<Guid, bool>(g.Id, g.Favorite)), profile.Favorites);
            if (flip.Count == 0) return;
            var byId = games.ToDictionary(g => g.Id);
            using (api.Database.BufferedUpdate())
            {
                foreach (var id in flip)
                {
                    var game = byId[id];
                    game.Favorite = !game.Favorite;
                    api.Database.Games.Update(game);
                }
            }

            NagiLog.Info($"Profiles: {flip.Count} favorite flags changed for {profile.Name}");
        }

        public void GameStarted(Guid gameId)
        {
            var profile = SignedIn;
            if (profile == null) return;
            profile.LastGameId = gameId;
            profile.LastPlayedAt = DateTime.Now;
            Store.Save();
        }

        public string LastPlayed(ProfileRecord profile, DateTime now)
        {
            var game = profile.LastGameId == Guid.Empty ? null : api.Database.Games.Get(profile.LastGameId);
            return ProfileText.LastPlayed(game?.Name, game == null ? null : profile.LastPlayedAt, now);
        }

        public ProfileRecord Add(string name, AvatarChoice avatar)
        {
            var profile = Store.Add(name, avatar, DateTime.Now);
            Store.Save();
            NagiLog.Info($"Profiles: added {profile.Name} ({profile.Avatar})");
            return profile;
        }

        public void Edit(ProfileRecord profile, string name, AvatarChoice avatar)
        {
            profile.Name = ProfileRules.Clean(name);
            profile.Avatar = avatar.ToString();
            Store.Save();
            if (profile.Id == Store.SignedInId) Publish();
            NagiLog.Info($"Profiles: edited {profile.Name} ({profile.Avatar})");
        }

        internal bool CompleteFirstSetup(ProfileRecord profile, string name, AvatarChoice avatar)
        {
            if (!Store.CompleteSetup(profile, name, avatar)) return false;
            Publish();
            NagiLog.Info("Profiles: first profile setup completed");
            return true;
        }

        public void Remove(ProfileRecord profile)
        {
            if (!ProfileRules.CanRemove(profile.Id, Store.SignedInId, Store.Profiles.Count)) return;
            Store.Remove(profile.Id);
            Store.Save();
            NagiLog.Info("Profiles: removed " + profile.Name);
        }

        public List<string> Pictures()
        {
            try
            {
                if (!Directory.Exists(Store.AvatarsFolder)) return new List<string>();
                return Directory.GetFiles(Store.AvatarsFolder)
                    .Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => Path.GetFileName(f), StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Error("Profiles: the avatars folder could not be read", e);
                return new List<string>();
            }
        }

        public AvatarView ViewOf(ProfileRecord profile) => profile == SignedIn && displayedAvatar != null
            ? displayedAvatar : ViewOf(profile.Name, AvatarChoice.Parse(profile.Avatar));

        public AvatarView ViewOf(string name, AvatarChoice avatar)
        {
            var picture = avatar.IsPicture ? LoadPicture(Path.Combine(Store.AvatarsFolder, avatar.Picture)) : null;
            var color = picture == null && avatar.IsPicture ? 0 : avatar.ColorIndex;
            return new AvatarView(ProfileRules.Initial(name), ColorBrush(color), picture);
        }

        public Brush ColorBrush(int index) => resources?["NagiAvatarColor" + index] as Brush ?? resources?["NagiAccentBrush"] as Brush ?? Brushes.SlateGray;

        private static ImageSource LoadPicture(string path)
        {
            if (!File.Exists(path))
            {
                NagiLog.Info("Profiles: avatar picture missing, using the letter: " + path);
                return null;
            }

            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                image.DecodePixelWidth = 256;
                image.UriSource = new Uri(path);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception e) when (e is IOException || e is NotSupportedException || e is UriFormatException || e is ArgumentException || e is InvalidOperationException)
            {
                NagiLog.Error("Profiles: avatar picture could not be read, using the letter: " + path, e);
                return null;
            }
        }

        private void Publish()
        {
            var profile = SignedIn;
            if (resources == null || profile == null) return;
            localAvatar = ViewOf(profile.Name, AvatarChoice.Parse(profile.Avatar));
            RefreshAppearance();
        }

        private void RefreshAppearance()
        {
            var profile = SignedIn;
            if (localAvatar == null || profile == null) return;
            var linked = steam.SignedIn && string.Equals(Path.GetDirectoryName(steam.Connection.Login.FilePath),
                Path.GetDirectoryName(Store.SettingsPath(profile.Id)), StringComparison.OrdinalIgnoreCase);
            var self = linked && settings.Current.UseSteamProfile ? steam.Friends.Self() : null;
            DisplayName = self?.Name ?? profile.Name;
            var url = self?.AvatarUrl;
            if (avatarUrl != url)
            {
                avatarUrl = url;
                steamPicture = steam.Avatars.Get(url, image =>
                {
                    if (url != avatarUrl) return;
                    steamPicture = image;
                    RefreshAppearance();
                });
            }

            if (steamPicture == null) displayedAvatar = localAvatar;
            else if (displayedAvatar?.Picture != steamPicture)
                displayedAvatar = new AvatarView(ProfileRules.Initial(DisplayName), localAvatar.Background, steamPicture);

            displayedAvatar.Ring = linked && settings.Current.ShowSteamStatusRing && steam.Connection.IsOnline
                ? FriendFace.RingOfStatus(steam.Connection.ChosenStatus) : FriendRing.None;
            ResourceWriter.Set(resources, "NagiProfileAvatar", displayedAvatar);
            ResourceWriter.Set(resources, "NagiProfileName", DisplayName);
        }
    }
}
