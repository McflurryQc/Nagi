using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;

namespace Nagi.Core
{
    public sealed class LiveState : INotifyPropertyChanged
    {
        private Visibility homeVisibility = Visibility.Collapsed;
        private Visibility libraryVisibility = Visibility.Visible;
        private Visibility friendsVisibility = Visibility.Collapsed;
        private string backLabel;
        private Visibility trophiesVisibility = Visibility.Collapsed;
        private Visibility storeVisibility = Visibility.Collapsed;
        private Visibility activityVisibility = Visibility.Collapsed;
        private Visibility quickMenuVisibility = Visibility.Collapsed;
        private bool quickMenuActive;
        private Visibility settingsVisibility = Visibility.Collapsed;
        private Visibility profilesVisibility = Visibility.Collapsed;
        private AvatarView profileAvatar;
        private Visibility trailerVisibility = Visibility.Collapsed;
        private Visibility gamePageVisibility = Visibility.Collapsed;
        private Visibility gamePagePlayniteVisibility = Visibility.Visible;
        private Visibility chatVisibility = Visibility.Collapsed;
        private Visibility themesVisibility = Visibility.Collapsed;
        private Visibility wizardPreferencesVisibility = Visibility.Collapsed;
        private Visibility companionAddonsVisibility = Visibility.Collapsed;
        private Visibility incomingCallVisibility = Visibility.Collapsed;
        private Visibility signInVisibility = Visibility.Collapsed;
        private Visibility storePageVisibility = Visibility.Collapsed;
        private Visibility storeSearchVisibility = Visibility.Collapsed;
        private Visibility storePricesVisibility = Visibility.Collapsed;
        private Visibility runningVisibility = Visibility.Collapsed;
        private Visibility runningPlayniteVisibility = Visibility.Visible;
        private Visibility introVisibility = Visibility.Collapsed;
        private Visibility playniteHintsVisibility = Visibility.Visible;
        private Visibility statusVisibility = Visibility.Collapsed;
        private Visibility clockVisibility = Visibility.Collapsed;
        private string clockText = "";
        private Visibility friendsPillVisibility = Visibility.Collapsed;
        private Visibility friendsOnlineDot = Visibility.Collapsed;
        private string friendsOnlineText = "0";
        private Visibility friendsUnreadVisibility = Visibility.Collapsed;
        private string friendsUnreadText = "";

        public event PropertyChangedEventHandler PropertyChanged;

        public Visibility HomeVisibility
        {
            get => homeVisibility;
            set => Set(ref homeVisibility, value);
        }

        public Visibility LibraryVisibility
        {
            get => libraryVisibility;
            set => Set(ref libraryVisibility, value);
        }

        public Visibility FriendsVisibility
        {
            get => friendsVisibility;
            set => Set(ref friendsVisibility, value);
        }

        public Visibility SectionsVisibility => backLabel == null ? Visibility.Visible : Visibility.Collapsed;

        public string BackLabel
        {
            get => backLabel;
            set
            {
                if (backLabel == value) return;
                Set(ref backLabel, value);
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SectionsVisibility)));
            }
        }

        public Visibility TrophiesVisibility
        {
            get => trophiesVisibility;
            set => Set(ref trophiesVisibility, value);
        }

        public Visibility StoreVisibility
        {
            get => storeVisibility;
            set => Set(ref storeVisibility, value);
        }

        public Visibility ActivityVisibility
        {
            get => activityVisibility;
            set => Set(ref activityVisibility, value);
        }

        public Visibility QuickMenuVisibility
        {
            get => quickMenuVisibility;
            set => Set(ref quickMenuVisibility, value);
        }

        public bool QuickMenuActive
        {
            get => quickMenuActive;
            set => Set(ref quickMenuActive, value);
        }

        public Visibility SettingsVisibility
        {
            get => settingsVisibility;
            set => Set(ref settingsVisibility, value);
        }

        public Visibility ProfilesVisibility
        {
            get => profilesVisibility;
            set => Set(ref profilesVisibility, value);
        }

        public AvatarView ProfileAvatar
        {
            get => profileAvatar;
            set => Set(ref profileAvatar, value);
        }

        public Visibility TrailerVisibility
        {
            get => trailerVisibility;
            set => Set(ref trailerVisibility, value);
        }

        public Visibility GamePageVisibility
        {
            get => gamePageVisibility;
            set => Set(ref gamePageVisibility, value);
        }

        public Visibility GamePagePlayniteVisibility
        {
            get => gamePagePlayniteVisibility;
            set => Set(ref gamePagePlayniteVisibility, value);
        }

        public Visibility ChatVisibility
        {
            get => chatVisibility;
            set => Set(ref chatVisibility, value);
        }

        public Visibility ThemesVisibility
        {
            get => themesVisibility;
            set => Set(ref themesVisibility, value);
        }

        public Visibility WizardPreferencesVisibility
        {
            get => wizardPreferencesVisibility;
            set => Set(ref wizardPreferencesVisibility, value);
        }

        public Visibility CompanionAddonsVisibility
        {
            get => companionAddonsVisibility;
            set => Set(ref companionAddonsVisibility, value);
        }

        public Visibility IncomingCallVisibility
        {
            get => incomingCallVisibility;
            set => Set(ref incomingCallVisibility, value);
        }

        public Visibility SignInVisibility
        {
            get => signInVisibility;
            set => Set(ref signInVisibility, value);
        }

        public Visibility StorePageVisibility
        {
            get => storePageVisibility;
            set => Set(ref storePageVisibility, value);
        }

        public Visibility StoreSearchVisibility
        {
            get => storeSearchVisibility;
            set => Set(ref storeSearchVisibility, value);
        }

        public Visibility StorePricesVisibility
        {
            get => storePricesVisibility;
            set => Set(ref storePricesVisibility, value);
        }

        public Visibility RunningVisibility
        {
            get => runningVisibility;
            set => Set(ref runningVisibility, value);
        }

        public Visibility RunningPlayniteVisibility
        {
            get => runningPlayniteVisibility;
            set => Set(ref runningPlayniteVisibility, value);
        }

        public Visibility IntroVisibility
        {
            get => introVisibility;
            set => Set(ref introVisibility, value);
        }

        public Visibility PlayniteHintsVisibility
        {
            get => playniteHintsVisibility;
            set => Set(ref playniteHintsVisibility, value);
        }

        public Visibility StatusVisibility
        {
            get => statusVisibility;
            set => Set(ref statusVisibility, value);
        }

        public Visibility ClockVisibility
        {
            get => clockVisibility;
            set => Set(ref clockVisibility, value);
        }

        public string ClockText
        {
            get => clockText;
            set => Set(ref clockText, value);
        }

        private Visibility discordCallVisibility = Visibility.Collapsed;
        private Visibility steamCountVisibility = Visibility.Collapsed;
        public Visibility DiscordCallVisibility { get => discordCallVisibility; internal set => Set(ref discordCallVisibility, value); }
        public Visibility SteamCountVisibility { get => steamCountVisibility; internal set => Set(ref steamCountVisibility, value); }

        public Visibility FriendsPillVisibility
        {
            get => friendsPillVisibility;
            set => Set(ref friendsPillVisibility, value);
        }

        public Visibility FriendsOnlineDot
        {
            get => friendsOnlineDot;
            set => Set(ref friendsOnlineDot, value);
        }

        public string FriendsOnlineText
        {
            get => friendsOnlineText;
            set => Set(ref friendsOnlineText, value);
        }

        public Visibility FriendsUnreadVisibility
        {
            get => friendsUnreadVisibility;
            set => Set(ref friendsUnreadVisibility, value);
        }

        public string FriendsUnreadText
        {
            get => friendsUnreadText;
            set => Set(ref friendsUnreadText, value);
        }

        private void Set<T>(ref T field, T value, [CallerMemberName] string property = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        }
    }
}
