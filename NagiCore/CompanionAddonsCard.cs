using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Nagi.Core
{
    public sealed class CompanionAddonsModel : Observable
    {
        private bool doneFocused;

        internal CompanionAddonsModel(IReadOnlyList<CompanionAddonCheck> addons, string doneKey, Action done)
        {
            Addons = addons;
            DoneLabel = Words.Say(doneKey);
            Done = new ActionCommand(done);
        }

        public string Title => Words.Say("NagiCoreTextCompanionAddonsTitle");
        public string Intro => Words.Say("NagiCoreTextCompanionAddonsIntro");
        public string Restart => Words.Say("NagiCoreTextCompanionAddonsRestart");
        public string InstallLabel => Words.Say("NagiCoreTextInstallAddon");
        public IReadOnlyList<CompanionAddonCheck> Addons { get; }
        public string DoneLabel { get; }
        public ActionCommand Done { get; }

        public bool DoneFocused
        {
            get => doneFocused;
            internal set => Set(ref doneFocused, value);
        }
    }

    // The companion add-ons card: once after first-launch setup when one is not ready, and from Nagi settings > About.
    // Up and Down move between the Install buttons and Continue or Close, which is focused first.
    public sealed class CompanionAddonsCard
    {
        public const string HostName = "NagiCompanionAddonsHost";

        private readonly LiveState live;
        private readonly IReadOnlyList<CompanionAddonCheck> addons;
        private readonly List<CompanionAddonCheck> installable;
        private CompanionAddonsModel model;
        private ContentControl host;
        private int position;

        internal CompanionAddonsCard(LiveState live, IReadOnlyList<CompanionAddonCheck> addons)
        {
            this.live = live;
            this.addons = addons;
            installable = addons.Where(addon => addon.CanInstall).ToList();
            foreach (var addon in installable)
            {
                var at = addon;
                addon.Install = new ActionCommand(() => Install(at));
            }
        }

        public bool IsOpen { get; private set; }

        internal bool AllReady => CompanionAddons.ReadyCount(addons) == addons.Count;

        internal string HintAction => position < installable.Count ? "NagiCoreTextInstall" : DoneKey;

        internal string DoneKey { get; private set; } = "NagiCoreTextContinue";

        internal event Action FocusMoved;
        internal event Action Closed;

        internal void Attach(Window window) => host = VisualTree.Named<ContentControl>(window, HostName);

        internal bool Open(bool fromSettings)
        {
            if (host == null || IsOpen) return false;
            DoneKey = fromSettings ? "NagiCoreTextClose" : "NagiCoreTextContinue";
            model = new CompanionAddonsModel(addons, DoneKey, Close);
            host.Content = model;
            position = installable.Count;
            IsOpen = true;
            live.CompanionAddonsVisibility = Visibility.Visible;
            NagiLog.Info($"Companion add-ons: opened {(fromSettings ? "from settings" : "after setup")}, {CompanionAddons.ReadyCount(addons)} of {addons.Count} ready");
            Focus();
            ShowFocus();
            return true;
        }

        internal void Focus() => host?.Focus();

        internal bool Owns(PadButton button) => IsOpen;

        internal bool Handle(NagiInput input)
        {
            if (!IsOpen) return false;
            var press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            switch (input.Action)
            {
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    position = Math.Max(0, Math.Min(installable.Count, position + (input.Action == NagiAction.MoveDown ? 1 : -1)));
                    ShowFocus();
                    break;
                case NagiAction.Confirm:
                    if (!press) break;
                    if (position < installable.Count) Install(installable[position]);
                    else Close();
                    break;
                case NagiAction.Back:
                    if (press) Close();
                    break;
            }

            return true;
        }

        private void ShowFocus()
        {
            for (var i = 0; i < installable.Count; i++) installable[i].IsFocused = position == i;
            model.DoneFocused = position == installable.Count;
            FocusMoved?.Invoke();
        }

        private void Install(CompanionAddonCheck addon)
        {
            if (!IsOpen) return;
            position = installable.IndexOf(addon);
            ShowFocus();
            try
            {
                Process.Start(new ProcessStartInfo(addon.InstallUri) { UseShellExecute = true })?.Dispose();
                NagiLog.Info("Companion add-ons: asked Playnite to install " + addon.Name);
            }
            catch (Exception e)
            {
                NagiLog.Error("Companion add-ons: could not open the install page for " + addon.Name, e);
            }
        }

        private void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            foreach (var addon in installable) addon.IsFocused = false;
            live.CompanionAddonsVisibility = Visibility.Collapsed;
            host.Content = null;
            model = null;
            Closed?.Invoke();
        }
    }
}
