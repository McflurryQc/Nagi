using System;
using System.Threading.Tasks;
using System.Windows.Threading;
using Playnite.SDK;

namespace Nagi.Core
{
    // Nagi settings > Games > SteamGridDB key: Playnite's own text entry (its fullscreen keyboard), then one request to
    // SteamGridDB before the key is kept. A refused key leaves the previous one in place. The key is never logged.
    public sealed class SquareKeyEntry
    {
        private readonly IPlayniteAPI api;
        private readonly SettingsStore store;
        private readonly SteamGridDb web;
        private readonly SettingsScreen screen;

        public SquareKeyEntry(IPlayniteAPI api, SettingsStore store, SteamGridDb web, SettingsScreen screen)
        {
            this.api = api;
            this.store = store;
            this.web = web;
            this.screen = screen;
        }

        public void Ask(SettingRow row)
        {
            var typed = api.Dialogs.SelectString(Words.Say("Your free API key from steamgriddb.com (Preferences > API). It stays on this PC, sealed for your Windows account."),
                Words.Say("SteamGridDB key"), "");
            var key = typed != null && typed.Result ? typed.SelectedString?.Trim() : null;
            if (string.IsNullOrEmpty(key)) return;
            if (!SquareKeys.LooksLikeKey(key))
            {
                row.Say("Not a SteamGridDB key");
                NagiLog.Info("Settings: the SteamGridDB key entered is not 32 hexadecimal characters");
                return;
            }

            row.Say("Checking…");
            var dispatcher = Dispatcher.CurrentDispatcher;
            Task.Run(() => web.Check(key)).ContinueWith(t =>
            {
                var check = t.IsFaulted ? KeyCheck.Unreachable : t.Result;
                dispatcher.BeginInvoke(new Action(() => Checked(row, key, check)));
            });
        }

        private void Checked(SettingRow row, string key, KeyCheck check)
        {
            switch (check)
            {
                case KeyCheck.Accepted:
                    store.Update(s => s.SteamGridDbKey = Secret.Protect(key));
                    screen.Refresh(row);
                    NagiLog.Info("Settings: SteamGridDB key added");
                    break;
                case KeyCheck.Refused:
                    row.Say("Key not accepted");
                    NagiLog.Info("Settings: SteamGridDB did not accept the key; the previous one stays");
                    break;
                default:
                    row.Say("SteamGridDB could not be reached");
                    NagiLog.Info("Settings: SteamGridDB could not be reached to check the key; the previous one stays");
                    break;
            }
        }
    }
}
