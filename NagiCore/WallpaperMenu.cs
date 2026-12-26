using System;
using System.Threading;
using System.Windows;

namespace Nagi.Core
{
    public sealed class WallpaperMenuChoice : Observable
    {
        private bool focused;
        private bool enabled = true;
        public bool IsFocused { get => focused; internal set => Set(ref focused, value); }
        public bool Enabled { get => enabled; internal set => Set(ref enabled, value); }
        public string Label { get; }
        public ActionCommand Pick { get; }

        internal WallpaperMenuChoice(string key, Action choose)
        {
            Label = Words.Say(key);
            Pick = new ActionCommand(() => { if (Enabled) choose(); });
        }
    }

    public sealed class WallpaperMenu : Observable
    {
        private int index;
        internal bool Importing { get; private set; }
        internal bool UseAfterImport { get; private set; }
        private WallpaperBrowser browser;
        public WallpaperBrowser Browser { get => browser; internal set => Set(ref browser, value); }
        private string message;
        internal readonly CancellationTokenSource Lifetime = new CancellationTokenSource();
        public string Title { get; } = Words.Say("NagiCoreTextAddWallpaper");
        public string Message { get => message; internal set => Set(ref message, value); }
        public WallpaperMenuChoice[] Choices { get; }
        internal void Busy(bool busy)
        {
            Importing = busy;
            UseAfterImport = false;
            for (var i = 0; i < 3; i++) Choices[i].Enabled = !busy;
            Choices[index].IsFocused = !busy;
            Choices[3].IsFocused = !busy && index == 3;
        }

        internal WallpaperMenu(Action<int> choose)
        {
            WallpaperMenuChoice Option(string key, int i) => new WallpaperMenuChoice(key, () => choose(i));
            Choices = new[]
            {
                Option("NagiCoreTextAddPicture", 0), Option("NagiCoreTextAddLiveWallpaper", 1),
                Option("NagiCoreTextOpenWallpapersFolder", 2), Option("NagiCoreTextCancel", 3)
            };
            Choices[0].IsFocused = true;
            Message = Words.Say("NagiCoreTextWallpaperImportHelp");
        }

        internal WallpaperMenu(string relative, Action delete, Action cancel)
        {
            Title = Words.Say("NagiCoreTextDeleteWallpaperTitle");
            Message = Words.Say("NagiCoreTextDeleteWallpaperConfirm", relative);
            Choices = new[]
            {
                new WallpaperMenuChoice("NagiCoreTextDeleteWallpaperAction", delete),
                new WallpaperMenuChoice("NagiCoreTextCancel", cancel)
            };
            index = 1;
            Choices[index].IsFocused = true;
        }

        internal void Handle(NagiAction action, bool press)
        {
            if (Browser != null) { Browser.Handle(action, press); return; }
            if (press && action == NagiAction.Back) { Choices[Choices.Length - 1].Pick.Execute(null); return; }
            if (Importing)
            {
                if (press && action == NagiAction.Confirm) UseAfterImport = true;
                return;
            }
            if (!Choices[0].Enabled)
            {
                if (press && action == NagiAction.Confirm) Choices[Choices.Length - 1].Pick.Execute(null);
                return;
            }
            if (press && action == NagiAction.Confirm) { Choices[index].Pick.Execute(null); return; }
            var next = index + (action == NagiAction.MoveDown ? 1 : action == NagiAction.MoveUp ? -1 : 0);
            if (next == index || next < 0 || next >= Choices.Length) return;
            Choices[index].IsFocused = false;
            index = next;
            Choices[index].IsFocused = true;
        }
    }

    public sealed partial class ThemesScreen
    {
        internal Func<WallpaperEntry[]> WallpaperLocations { get; set; }

        private void ConfirmDelete(WallpaperItem item)
        {
            if (sources == null) return;
            var version = item.Clip?.Version ?? WallpaperClips.Version(item.Path);
            WallpaperMenu menu = null;
            menu = new WallpaperMenu(item.Key.Substring(5), () =>
            {
                if (model.WallpaperDialog != menu || model.Picker.Focused != item) return;
                if (item.Clip != null)
                {
                    pickerBackdrop.CancelPending();
                    Playback?.Select(null, true);
                }
                if (!sources.Delete(item.Key, version))
                {
                    menu.Message = Words.Say("NagiCoreTextDeleteWallpaperFailed");
                    menu.Choices[0].Enabled = false;
                    menu.Choices[0].IsFocused = false;
                    menu.Choices[1].IsFocused = true;
                    if (item.Clip?.Available == true) Playback?.Select(item.Clip, true);
                    return;
                }
                own.RemoveAll(s => s.Key == item.Key);
                if (string.Equals(store.Current.Wallpaper, item.Key, StringComparison.OrdinalIgnoreCase))
                    store.Update(s => s.Wallpaper = "");
                if (string.Equals(trial.Wallpaper, item.Key, StringComparison.OrdinalIgnoreCase))
                    trial.Wallpaper = "";
                CloseWallpaperMenu();
                model.Picker.Removed(item);
                Refresh();
            }, CloseWallpaperMenu);
            ShowWallpaperMenu(menu);
        }

        private void OpenImport() => ShowWallpaperMenu(new WallpaperMenu(ImportChoice));

        private void ShowWallpaperMenu(WallpaperMenu menu)
        {
            if (model.WallpaperDialog != null || sources == null) return;
            model.Picker.GridFocus(false);
            model.WallpaperDialog = menu;
            motion.Reveal(VisualTree.Named<FrameworkElement>(host, "NagiWallpaperDialogCard"),
                opacity: 0.62, duration: motion.Profile.SettingsCategory);
            FocusMoved?.Invoke();
        }

        private void CloseWallpaperMenu()
        {
            var menu = model.WallpaperDialog;
            if (menu == null) return;
            model.WallpaperDialog = null;
            menu.Lifetime.Cancel();
            menu.Lifetime.Dispose();
            model.Picker.GridFocus(true);
            FocusMoved?.Invoke();
        }

        private void ImportChoice(int choice)
        {
            var menu = model.WallpaperDialog;
            if (menu == null) return;
            if (choice == 3) { CloseWallpaperMenu(); return; }
            if (choice == 1 && sources.Clips.CanDecode?.Invoke() == false)
            {
                menu.Message = Words.Say("NagiCoreTextWallpaperDecodePaused");
                return;
            }
            menu.Message = Words.Say("NagiCoreTextWallpaperImportHelp");
            menu.Browser = new WallpaperBrowser(choice == 2 ? (bool?)null : choice == 1,
                WallpaperLocations, menu.Lifetime.Token, (path, video) => ImportFile(menu, path, video),
                () => { menu.Browser = null; FocusMoved?.Invoke(); });
            menu.Browser.FolderChanged += () => FocusMoved?.Invoke();
            _ = menu.Browser.Open(choice == 2 ? sources.Folder : null);
        }

        private async void ImportFile(WallpaperMenu menu, string path, bool video)
        {
            if (model.WallpaperDialog != menu || menu.Browser == null) return;
            menu.Browser = null;
            FocusMoved?.Invoke();
            if (video && sources.Clips.CanDecode?.Invoke() == false)
            {
                menu.Message = Words.Say("NagiCoreTextWallpaperDecodePaused");
                return;
            }
            try
            {
                menu.Busy(true);
                FocusMoved?.Invoke();
                menu.Message = Words.Say("NagiCoreTextImportingWallpaper");
                var result = await sources.Import(path, video, menu.Lifetime.Token);
                if (model.WallpaperDialog != menu) return;
                if (result == null)
                {
                    menu.Message = Words.Say("NagiCoreTextWallpaperImportFailed");
                    return;
                }
                CloseWallpaperMenu();
                if (!video && !own.Exists(s => string.Equals(s.Key, result.Source.Key, StringComparison.OrdinalIgnoreCase)))
                    own.Add(result.Source);
                model.Picker.Imported(result);
                Refresh();
                if (menu.UseAfterImport) await model.Picker.Use();
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                NagiLog.Error("Wallpaper import failed", e);
                menu.Message = Words.Say("NagiCoreTextWallpaperImportFailed");
            }
            finally
            {
                menu.Busy(false);
                if (model.WallpaperDialog == menu) FocusMoved?.Invoke();
            }
        }
    }
}
