using System;
using System.Threading.Tasks;
using System.Windows.Threading;
using Playnite.SDK;

namespace Nagi.Core
{
    public sealed class StoreKeyService
    {
        public StoreKeyService(string name, string prompt, SecretPurpose purpose, Func<string, Task<KeyCheck>> check, Action<NagiSettings, string> save)
        {
            Name = name;
            Prompt = prompt;
            Purpose = purpose;
            Check = check;
            Save = save;
        }

        public string Name { get; }
        public string Prompt { get; }
        public SecretPurpose Purpose { get; }
        public Func<string, Task<KeyCheck>> Check { get; }
        public Action<NagiSettings, string> Save { get; }
    }

    // Nagi settings > Store > GG.deals key and IsThereAnyDeal key: Playnite's own text entry, then one request to the
    // service before the key is kept, sealed for the Windows user. A refused key is not kept. The key is never logged.
    public sealed class StoreKeyEntry
    {
        private readonly IPlayniteAPI api;
        private readonly SettingsStore store;
        private readonly SettingsScreen screen;

        public StoreKeyEntry(IPlayniteAPI api, SettingsStore store, SettingsScreen screen)
        {
            this.api = api;
            this.store = store;
            this.screen = screen;
        }

        public event Action<SecretPurpose> KeySaved;

        public void Ask(SettingRow row, StoreKeyService service)
        {
            var typed = api.Dialogs.SelectString(service.Prompt, row.Label, "");
            var key = typed != null && typed.Result ? typed.SelectedString?.Trim() : null;
            if (string.IsNullOrEmpty(key)) return;
            row.Say("NagiCoreTextChecking2");
            var dispatcher = Dispatcher.CurrentDispatcher;
            Task.Run(() => service.Check(key)).ContinueWith(t =>
            {
                var check = t.IsFaulted ? KeyCheck.Unreachable : t.Result;
                dispatcher.BeginInvoke(new Action(() => Checked(row, service, key, check)));
            });
        }

        private void Checked(SettingRow row, StoreKeyService service, string key, KeyCheck check)
        {
            switch (check)
            {
                case KeyCheck.Accepted:
                    store.Update(s => service.Save(s, Secret.Protect(key, service.Purpose)));
                    screen.Refresh(row);
                    NagiLog.Info("Settings: " + service.Name + " key added");
                    KeySaved?.Invoke(service.Purpose);
                    break;
                case KeyCheck.Refused:
                    row.Say(Words.Say("NagiCoreText0DidntAcceptTheKey", service.Name));
                    NagiLog.Info("Settings: " + service.Name + " did not accept the key; it was not saved");
                    break;
                default:
                    row.Say(Words.Say("NagiCoreText0CouldNotBeReached", service.Name));
                    NagiLog.Info("Settings: " + service.Name + " could not be reached to check the key; it was not saved");
                    break;
            }
        }
    }
}
