using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Playnite.SDK;

namespace Nagi.Core
{
    public sealed class ProfileTile : Observable
    {
        private bool isFocused;

        public ProfileTile(ProfileRecord profile, AvatarView avatar, string line, string displayName = null)
        {
            Profile = profile;
            Name = displayName ?? profile?.Name ?? Words.Say("NagiCoreTextAddProfile");
            Avatar = avatar;
            Line = line;
        }

        public ProfileRecord Profile { get; }
        public bool IsAdd => Profile == null;
        public string Name { get; }
        public AvatarView Avatar { get; }
        public string Line { get; }
        public Visibility AvatarVisibility => IsAdd ? Visibility.Collapsed : Visibility.Visible;
        public Visibility AddVisibility => IsAdd ? Visibility.Visible : Visibility.Collapsed;

        public bool IsFocused
        {
            get => isFocused;
            set => Set(ref isFocused, value);
        }
    }

    public sealed class ProfileChoice : Observable
    {
        private bool isFocused;
        private string label;
        private ActionCommand activate;

        public ProfileChoice(string label, AvatarView avatar = null, AvatarChoice avatarChoice = default(AvatarChoice))
        {
            this.label = label;
            Avatar = avatar;
            Choice = avatarChoice;
        }

        public AvatarView Avatar { get; }
        public AvatarChoice Choice { get; }
        public Visibility LabelVisibility { get; internal set; } = Visibility.Visible;

        public ActionCommand Activate
        {
            get => activate;
            internal set => Set(ref activate, value);
        }

        public string Label
        {
            get => label;
            set => Set(ref label, value);
        }

        public bool IsFocused
        {
            get => isFocused;
            set => Set(ref isFocused, value);
        }
    }

    public enum ProfileStep { Picker, Name, Avatar }

    public sealed class ProfilesModel : Observable
    {
        private ProfileStep step;
        private IReadOnlyList<ProfileTile> tiles = new ProfileTile[0];
        private IReadOnlyList<ProfileChoice> avatars = new ProfileChoice[0];
        private string stepTitle;
        private string problem;
        private bool canRemove;
        private bool firstSetup;
        private bool confirming;
        private string confirmTitle;

        public ProfileStep Step
        {
            get => step;
            set
            {
                Set(ref step, value);
                Notify(nameof(PickerVisibility));
                Notify(nameof(NameVisibility));
                Notify(nameof(AvatarStepVisibility));
                Notify(nameof(WizardSteps));
            }
        }

        private bool inWizard;

        // Adding a profile and the first setup run through the wizard; editing one does not.
        internal bool InWizard { get => inWizard; set { inWizard = value; Notify(nameof(WizardSteps)); } }

        public IReadOnlyList<bool> WizardSteps => Core.WizardSteps.At(!inWizard ? 0
            : step == ProfileStep.Name ? Core.WizardSteps.Name : step == ProfileStep.Avatar ? Core.WizardSteps.Avatar : 0);

        public Visibility PickerVisibility => step == ProfileStep.Picker ? Visibility.Visible : Visibility.Collapsed;
        public Visibility NameVisibility => step == ProfileStep.Name && !confirming ? Visibility.Visible : Visibility.Collapsed;
        public Visibility AvatarStepVisibility => step == ProfileStep.Avatar ? Visibility.Visible : Visibility.Collapsed;

        public bool FirstSetup
        {
            get => firstSetup;
            internal set
            {
                Set(ref firstSetup, value);
                Notify(nameof(FirstSetupVisibility));
            }
        }

        public Visibility FirstSetupVisibility => FirstSetup ? Visibility.Visible : Visibility.Collapsed;

        public IReadOnlyList<ProfileTile> Tiles
        {
            get => tiles;
            set => Set(ref tiles, value);
        }

        public string StepTitle
        {
            get => stepTitle;
            set => Set(ref stepTitle, value);
        }

        public ProfileChoice NameField { get; } = new ProfileChoice("");
        public ProfileChoice Next { get; } = new ProfileChoice(Words.Say("NagiCoreTextNext"));
        public ProfileChoice Cancel { get; } = new ProfileChoice(Words.Say("NagiCoreTextCancel"));
        public ProfileChoice ConfirmRemove { get; } = new ProfileChoice(Words.Say("NagiCoreTextRemove"));

        public string Problem
        {
            get => problem;
            set
            {
                Set(ref problem, value);
                Notify(nameof(ProblemVisibility));
            }
        }

        public Visibility ProblemVisibility => string.IsNullOrEmpty(problem) ? Visibility.Collapsed : Visibility.Visible;

        public bool CanRemove
        {
            get => canRemove;
            internal set => Set(ref canRemove, value);
        }

        public IReadOnlyList<ProfileChoice> Avatars
        {
            get => avatars;
            set => Set(ref avatars, value);
        }

        public ProfileChoice ImportPicture { get; } = new ProfileChoice(Words.Say("NagiCoreTextUseYourOwnPicture"));
        public ProfileChoice PreviousAvatars { get; } = new ProfileChoice(Words.Say("NagiCoreTextPreviousPage"));
        public ProfileChoice NextAvatars { get; } = new ProfileChoice(Words.Say("NagiCoreTextNextPage"));

        private string avatarPageLabel;
        public string AvatarPageLabel
        {
            get => avatarPageLabel;
            internal set
            {
                Set(ref avatarPageLabel, value);
                Notify(nameof(AvatarPageVisibility));
            }
        }

        public Visibility AvatarPageVisibility => AvatarPageLabel == null ? Visibility.Collapsed : Visibility.Visible;

        private string avatarHelp;
        public string AvatarHelp
        {
            get => avatarHelp;
            internal set => Set(ref avatarHelp, value);
        }

        public bool Confirming
        {
            get => confirming;
            set
            {
                Set(ref confirming, value);
                Notify(nameof(ConfirmVisibility));
                Notify(nameof(NameVisibility));
            }
        }

        public Visibility ConfirmVisibility => confirming ? Visibility.Visible : Visibility.Collapsed;

        public string ConfirmTitle
        {
            get => confirmTitle;
            set => Set(ref confirmTitle, value);
        }
    }

    // "Who's playing?" (NagiProfilesHost, shown through NagiLive.ProfilesVisibility) with the steps that add or edit a
    // profile. While it is up it takes every button; focus is drawn from IsFocused.
    public sealed class ProfilesScreen
    {
        public const string HostName = "NagiProfilesHost";
        public const int AvatarColumns = 6;
        private const int AvatarsPerPage = AvatarColumns * 3;

        private readonly IPlayniteAPI api;
        private readonly LiveState live;
        private readonly MotionPublisher motion;
        private readonly ProfileKeeper keeper;
        private readonly ProfilesModel model = new ProfilesModel();
        private ContentControl host;
        private OverlayMotion transition;
        private ProfileBackdropPreview backdropPreview;
        private Point mousePosition;
        private bool atStart;
        private bool directEdit;
        private bool touched;
        private int tileIndex;
        private int nameIndex;
        private int avatarIndex;
        private int avatarPage;
        private IReadOnlyList<string> gamerpics = Array.Empty<string>();
        private List<AvatarChoice> ownAvatars = new List<AvatarChoice>();
        private int AvatarPageCount => (gamerpics.Count + ownAvatars.Count + AvatarsPerPage - 1) / AvatarsPerPage;
        private ProfileChoice avatarAction;
        private bool choosingFile;
        private bool enteringName;
        private int confirmIndex;
        private ProfileRecord editing;
        private bool adding;
        private ProfileDraft draft;
        private string name;

        public ProfilesScreen(IPlayniteAPI api, LiveState live, MotionPublisher motion, ProfileKeeper keeper)
        {
            this.api = api;
            this.live = live;
            this.motion = motion;
            this.keeper = keeper;
            live.ProfilesVisibility = Visibility.Collapsed;
            model.NameField.Activate = new ActionCommand(AskName);
            model.Next.Activate = new ActionCommand(NameDone);
            model.Cancel.Activate = new ActionCommand(CancelAsk);
            model.ConfirmRemove.Activate = new ActionCommand(RemoveEditing);
        }

        public event Action Closed;
        internal event Action SignedIn;

        internal event Action<Guid> StartingProfile;
        internal Action<NagiSettings> PreviewAdditional { get; set; }
        internal Func<ProfileDraft, bool> BeginAdditionalSetup { get; set; }

        internal Func<Guid, Task<ProfileBackdropScene>> LoadBackdrop { get; set; }

        public event Action FocusMoved;

        public bool IsOpen { get; private set; }

        internal bool IsFirstSetupOpen => IsOpen && model.FirstSetup;
        internal bool IsSignInOpen => IsOpen && !directEdit;
        internal bool IsSwitchingProfile => IsSignInOpen && !atStart;

        public HintPlace HintPlace
        {
            get
            {
                if (model.Confirming) return HintPlace.QuickConfirm;
                switch (model.Step)
                {
                    case ProfileStep.Name:
                        if (model.FirstSetup) return HintPlace.FirstProfileName;
                        return model.CanRemove ? HintPlace.ProfileNameWithDelete : HintPlace.ProfileName;
                    case ProfileStep.Avatar: return AvatarPageCount > 1 ? HintPlace.ProfileAvatarPages : HintPlace.ProfileAvatar;
                    default: return FocusedTile?.IsAdd == true ? HintPlace.WhoIsPlayingAdd : HintPlace.WhoIsPlaying;
                }
            }
        }

        private ProfileTile FocusedTile => tileIndex < model.Tiles.Count ? model.Tiles[tileIndex] : null;

        public bool Attach(Window window)
        {
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null)
            {
                NagiLog.Info($"Profiles: the theme has no {HostName}; the last profile signs in by itself");
                return false;
            }

            host.Content = model;
            transition = new OverlayMotion(motion, host, () =>
            {
                live.ProfilesVisibility = Visibility.Collapsed;
                backdropPreview?.Reset();
            });
            if (LoadBackdrop != null) backdropPreview = new ProfileBackdropPreview(host, motion, LoadBackdrop);
            host.PreviewMouseMove += HoverTile;
            return true;
        }

        private void HoverTile(object sender, MouseEventArgs args)
        {
            if (!IsOpen || model.Step != ProfileStep.Picker || host.TryFindResource(MouseFeedback.Key) is false) return;
            var position = args.GetPosition(host);
            if (mousePosition == position) return;
            mousePosition = position;
            if (!(args.OriginalSource is FrameworkElement element) || !(element.DataContext is ProfileTile tile) || tile.IsFocused) return;
            for (var i = 0; i < model.Tiles.Count; i++)
            {
                if (model.Tiles[i] != tile) continue;
                touched = true;
                tileIndex = i;
                ShowFocus();
                break;
            }
        }

        public bool Owns(PadButton button) => IsOpen;

        internal bool OpenFirstSetup()
        {
            if (host == null || !keeper.NeedsFirstSetup) return false;
            atStart = false;
            directEdit = true;
            model.Confirming = false;
            model.FirstSetup = true;
            StartSteps(keeper.SignedIn);
            ShowScreen(true);
            return true;
        }

        public void OpenEditor()
        {
            var profile = keeper.SignedIn;
            if (profile == null || host == null || IsFirstSetupOpen) return;
            atStart = false;
            directEdit = true;
            model.Confirming = false;
            StartSteps(profile);
            ShowScreen(false);
        }

        internal void OpenAtStartup() => OpenPicker(atStartup: true);

        internal void OpenForSwitch() => OpenPicker(atStartup: false);

        private void OpenPicker(bool atStartup)
        {
            if (host == null || !keeper.Enabled || IsFirstSetupOpen) return;
            directEdit = false;
            atStart = atStartup;
            touched = false;
            model.Confirming = false;
            model.Step = ProfileStep.Picker;
            backdropPreview?.Reset();
            mousePosition = Mouse.GetPosition(host);
            BuildTiles(keeper.Store.SignedInId);
            ShowScreen(atStartup);
            NagiLog.Info("Profiles: Who's playing? " + (atStartup ? "at start" : "from the Quick menu"));
        }

        private void ShowScreen(bool instant)
        {
            IsOpen = true;
            live.ProfilesVisibility = Visibility.Visible;
            transition.Show(instant: instant);
            if (model.FirstSetup || IsSignInOpen) Focus();
            ShowFocus();
        }

        internal void Focus() => host?.Focus();

        public bool Handle(NagiInput input)
        {
            if (!IsOpen) return false;
            if (choosingFile || enteringName) return true;
            var press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            touched = true;
            if (model.Confirming) HandleConfirm(input.Action, press);
            else if (model.Step == ProfileStep.Picker) HandlePicker(input.Action, press);
            else if (model.Step == ProfileStep.Name) HandleName(input.Action, press);
            else HandleAvatars(input.Action, press);
            return true;
        }

        private void HandlePicker(NagiAction action, bool press)
        {
            switch (action)
            {
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    tileIndex = Math.Max(0, Math.Min(model.Tiles.Count - 1, tileIndex + (action == NagiAction.MoveRight ? 1 : -1)));
                    ShowFocus();
                    break;
                case NagiAction.Confirm:
                    if (!press) break;
                    if (FocusedTile.IsAdd) StartSteps(null);
                    else SignIn(FocusedTile.Profile);
                    break;
                case NagiAction.GameMenu:
                    if (press && !FocusedTile.IsAdd) StartSteps(FocusedTile.Profile);
                    break;
            }
        }

        private void HandleName(NagiAction action, bool press)
        {
            switch (action)
            {
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    nameIndex = action == NagiAction.MoveDown ? 1 : 0;
                    ShowFocus();
                    break;
                case NagiAction.Confirm:
                    if (!press) break;
                    if (nameIndex == 0) host.Dispatcher.BeginInvoke(new Action(AskName));
                    else NameDone();
                    break;
                case NagiAction.Search:
                    if (press) Ask();
                    break;
                case NagiAction.Back:
                    if (press && !model.FirstSetup) BackToPicker(editing?.Id);
                    break;
            }
        }

        private void HandleAvatars(NagiAction action, bool press)
        {
            switch (action)
            {
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    if (avatarAction == model.ImportPicture)
                    {
                        if (action == NagiAction.MoveDown) avatarAction = null;
                        ShowFocus();
                        break;
                    }
                    if (avatarAction != null)
                    {
                        if (action == NagiAction.MoveLeft) avatarAction = model.PreviousAvatars;
                        if (action == NagiAction.MoveRight) avatarAction = model.NextAvatars;
                        if (action == NagiAction.MoveUp) avatarAction = null;
                        ShowFocus();
                        break;
                    }
                    if (action == NagiAction.MoveUp && avatarIndex < AvatarColumns)
                    {
                        avatarAction = model.ImportPicture;
                        ShowFocus();
                        break;
                    }
                    var count = model.Avatars.Count;
                    var rows = Enumerable.Range(0, (count + AvatarColumns - 1) / AvatarColumns)
                        .Select(r => Math.Min(AvatarColumns, count - r * AvatarColumns)).ToList();
                    var row = avatarIndex / AvatarColumns;
                    var column = avatarIndex % AvatarColumns;
                    var dRow = action == NagiAction.MoveDown ? 1 : action == NagiAction.MoveUp ? -1 : 0;
                    var dColumn = action == NagiAction.MoveRight ? 1 : action == NagiAction.MoveLeft ? -1 : 0;
                    if (dRow == 1 && row == rows.Count - 1 && AvatarPageCount > 1)
                    {
                        avatarAction = column < AvatarColumns / 2 ? model.PreviousAvatars : model.NextAvatars;
                        ShowFocus();
                        break;
                    }
                    QuickGrid.Step(rows, ref row, ref column, dRow, dColumn);
                    avatarIndex = row * AvatarColumns + column;
                    ShowFocus();
                    break;
                case NagiAction.Confirm:
                    if (press && avatarAction == model.ImportPicture) host.Dispatcher.BeginInvoke(new Action(ChoosePicture));
                    else if (press && avatarAction != null) avatarAction.Activate.Execute(null);
                    else if (press) model.Avatars[avatarIndex].Activate.Execute(null);
                    break;
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                    if (press) MoveAvatarPage(action == NagiAction.NextTab ? 1 : -1);
                    break;
                case NagiAction.Back:
                    if (!press) break;
                    model.Step = ProfileStep.Name;
                    model.Problem = null;
                    nameIndex = 1;
                    ShowFocus();
                    break;
            }
        }

        private void HandleConfirm(NagiAction action, bool press)
        {
            switch (action)
            {
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    confirmIndex = action == NagiAction.MoveRight ? 1 : 0;
                    ShowFocus();
                    break;
                case NagiAction.Confirm:
                    if (!press) break;
                    if (confirmIndex == 1) RemoveEditing();
                    else CancelAsk();
                    break;
                case NagiAction.Back:
                    if (press) CancelAsk();
                    break;
            }
        }

        private void BuildTiles(Guid? focus)
        {
            var now = DateTime.Now;
            var tiles = keeper.Store.Profiles.Select(p => new ProfileTile(p, keeper.ViewOf(p), keeper.LastPlayed(p, now), p == keeper.SignedIn ? keeper.DisplayName : null)).ToList();
            if (ProfileRules.CanAdd(tiles.Count)) tiles.Add(new ProfileTile(null, null, null));
            model.Tiles = tiles;
            tileIndex = Math.Max(0, tiles.FindIndex(t => t.Profile != null && t.Profile.Id == focus));
        }

        // A streaming device's profile, while "Who's playing?" still waits at start for its first press.
        public bool SignInAtStart(Guid id)
        {
            var profile = keeper.Store.Find(id);
            if (!IsOpen || !atStart || touched || model.Step != ProfileStep.Picker || model.Confirming || profile == null) return false;
            SignIn(profile);
            return true;
        }

        private void SignIn(ProfileRecord profile)
        {
            if (atStart) StartingProfile?.Invoke(profile.Id);
            keeper.SignIn(profile.Id);
            SignedIn?.Invoke();
            Hide();
        }

        private void StartSteps(ProfileRecord profile)
        {
            editing = profile;
            adding = profile == null;
            draft = adding ? new ProfileDraft() : null;
            if (adding) PreviewAdditional?.Invoke(draft.Settings.Clone());
            name = profile?.Name ?? "";
            model.StepTitle = Words.Say(model.FirstSetup ? "NagiCoreTextCreateFirstProfile" : adding ? "NagiCoreTextAddProfile" : "NagiCoreTextEditProfile");
            model.Problem = null;
            model.CanRemove = !adding && ProfileRules.CanRemove(profile.Id, keeper.Store.SignedInId, keeper.Store.Profiles.Count);
            model.InWizard = adding || model.FirstSetup;
            ShowName();
            model.Step = ProfileStep.Name;
            nameIndex = !model.FirstSetup && (adding || directEdit) ? 0 : 1;
            // Adding opens on the same Name card as editing; A on the field opens the keyboard.
            ShowFocus();
        }

        private void ShowName() => model.NameField.Label = name.Length > 0 ? name : Words.Say("NagiCoreTextTypeAName");

        // Playnite's text entry is a modal window of its own; it runs after the press that opened it is handled.
        private void AskName()
        {
            if (!IsOpen || model.Step != ProfileStep.Name || model.Confirming || enteringName) return;
            enteringName = true;
            try { ReadName(); }
            finally { enteringName = false; }
        }

        private void ReadName()
        {
            var typed = api.Dialogs.SelectString(Words.Say("NagiCoreTextUpTo0Characters2", ProfileRules.MaxName), Words.Say(adding ? "NagiCoreTextNewProfile" : "NagiCoreTextProfileName"), name);
            if (typed == null || !typed.Result) return;

            name = ProfileRules.Clean(typed.SelectedString);
            ShowName();
            model.Problem = Problem();
            if (model.Problem == null && adding) ShowAvatars();
            else
            {
                nameIndex = model.Problem == null ? 1 : 0;
                ShowFocus();
            }
        }

        private string Problem() =>
            ProfileRules.NameProblem(name, keeper.Store.Profiles.Where(p => p != editing).Select(p => p.Name));

        private void NameDone()
        {
            if (!IsOpen || model.Step != ProfileStep.Name || model.Confirming || enteringName) return;
            model.Problem = Problem();
            if (model.Problem == null) ShowAvatars();
            else
            {
                nameIndex = 0;
                ShowFocus();
            }
        }

        private void ShowAvatars(AvatarChoice? focus = null)
        {
            var savedAvatar = editing?.Avatar ?? draft?.Profile.Avatar;
            var current = focus ?? (!model.FirstSetup && !string.IsNullOrEmpty(savedAvatar) ? AvatarChoice.Parse(savedAvatar) : default(AvatarChoice?));
            gamerpics = AvatarArt.Gamerpics(api?.Paths?.ConfigurationPath);
            ownAvatars = keeper.Pictures().Select(AvatarChoice.OfPicture)
                .Concat(Enumerable.Range(0, AvatarChoice.Colors).Select(AvatarChoice.Color)).ToList();
            var index = current.HasValue ? ownAvatars.FindIndex(item => item.ToString() == current.Value.ToString()) : -1;
            var start = index < 0 ? 0 : gamerpics.Count + index;
            model.AvatarHelp = Words.Say(gamerpics.Count > 0 ? "NagiCoreTextSeleneAvatarHelp" : "NagiCoreTextNoSeleneAvatarHelp");
            model.ImportPicture.Activate = new ActionCommand(ChoosePicture);
            model.PreviousAvatars.Activate = new ActionCommand(() => MoveAvatarPage(-1));
            model.NextAvatars.Activate = new ActionCommand(() => MoveAvatarPage(1));
            model.Step = ProfileStep.Avatar;
            ShowAvatarPage(start / AvatarsPerPage, start % AvatarsPerPage);
        }

        private void MoveAvatarPage(int direction)
        {
            if (!IsOpen || model.Step != ProfileStep.Avatar || choosingFile || AvatarPageCount < 2) return;
            ShowAvatarPage((avatarPage + direction + AvatarPageCount) % AvatarPageCount, 0);
        }

        private void ShowAvatarPage(int page, int focus)
        {
            avatarPage = page;
            var start = page * AvatarsPerPage;
            var count = Math.Min(AvatarsPerPage, gamerpics.Count + ownAvatars.Count - start);
            model.Avatars = Enumerable.Range(start, count).Select(index => index < gamerpics.Count
                ? GamerpicTile(gamerpics[index], index + 1)
                : OwnAvatarTile(ownAvatars[index - gamerpics.Count])).ToList();
            model.AvatarPageLabel = AvatarPageCount > 1 ? Words.Say("NagiCoreTextAvatarPage0Of1", page + 1, AvatarPageCount) : null;
            avatarIndex = Math.Min(focus, count - 1);
            avatarAction = null;
            ShowFocus();
        }

        private ProfileChoice GamerpicTile(string path, int number) =>
            new ProfileChoice(Words.Say("NagiCoreTextXboxGamerpic0", number),
                new AvatarView(ProfileRules.Initial(name), keeper.ColorBrush(0), ArtLoader.Decode(path, 160)))
            {
                LabelVisibility = Visibility.Hidden,
                Activate = new ActionCommand(() =>
                {
                    if (!IsOpen || model.Step != ProfileStep.Avatar || choosingFile) return;
                    var picture = AvatarArt.Import(path, keeper.Store.AvatarsFolder);
                    if (picture.HasValue) Finish(picture.Value);
                    else model.Problem = Words.Say("NagiCoreTextAvatarImportFailed");
                })
            };

        private ProfileChoice OwnAvatarTile(AvatarChoice choice)
        {
            var label = Words.Say("NagiCoreTextAvatarInitial0", choice.ColorIndex + 1);
            if (choice.IsPicture)
            {
                var fileName = Path.GetFileNameWithoutExtension(choice.Picture);
                label = Guid.TryParseExact(fileName, "N", out _) ? Words.Say("NagiCoreTextCustomPicture") : fileName;
            }

            // Initials need no caption: the letter and its color say it. A picture keeps its name.
            return new ProfileChoice(label, keeper.ViewOf(name, choice), choice)
            {
                LabelVisibility = choice.IsPicture ? Visibility.Visible : Visibility.Hidden,
                Activate = new ActionCommand(() =>
                {
                    if (IsOpen && model.Step == ProfileStep.Avatar && !choosingFile) Finish(choice);
                })
            };
        }

        private void ChoosePicture()
        {
            if (!IsOpen || model.Step != ProfileStep.Avatar || choosingFile) return;
            avatarAction = model.ImportPicture;
            model.Problem = null;
            ShowFocus();
            var picker = new OpenFileDialog
            {
                Title = Words.Say("NagiCoreTextUseYourOwnPicture"),
                Filter = Words.Say("NagiCoreTextAvatarPictureFiles") + "|*.png;*.jpg;*.jpeg",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
            };
            choosingFile = true;
            try
            {
                if (picker.ShowDialog(Window.GetWindow(host)) != true) return;
                var picture = AvatarArt.Import(picker.FileName, keeper.Store.AvatarsFolder);
                if (picture.HasValue) ShowAvatars(picture);
                else model.Problem = Words.Say("NagiCoreTextAvatarImportFailed");
            }
            finally
            {
                choosingFile = false;
                Focus();
            }
        }

        private void Finish(AvatarChoice avatar)
        {
            if (model.FirstSetup)
            {
                if (!keeper.CompleteFirstSetup(editing, name, avatar))
                {
                    model.Problem = Words.Say("NagiCoreTextFirstProfileSaveFailed");
                    return;
                }

                model.FirstSetup = false;
                Close();
                return;
            }

            if (draft != null)
            {
                draft.Profile.Name = name;
                draft.Profile.Avatar = avatar.ToString();
                draft.Profile.Created = DateTime.Now;
                IsOpen = false;
                live.ProfilesVisibility = Visibility.Collapsed;
                backdropPreview?.Reset();
                if (BeginAdditionalSetup?.Invoke(draft) != true)
                {
                    model.Problem = Words.Say("NagiCoreTextFirstProfileSaveFailed");
                    ShowScreen(true);
                }
                return;
            }

            keeper.Edit(editing, name, avatar);
            BackToPicker(editing.Id);
        }

        private void Ask()
        {
            if (!IsOpen || model.Step != ProfileStep.Name || !model.CanRemove || model.Confirming) return;
            model.ConfirmTitle = Words.Say("NagiCoreTextRemove0", editing.Name);
            model.Confirming = true;
            confirmIndex = 0;
            ShowFocus();
            NagiLog.Info("Profiles: asking to confirm removing " + editing.Name);
        }

        private void CancelAsk()
        {
            model.Confirming = false;
            ShowFocus();
        }

        private void RemoveEditing()
        {
            if (!IsOpen || !model.Confirming) return;
            if (!keeper.Remove(editing))
            {
                model.Problem = Words.Say("NagiCoreTextProfileDeleteFailed");
                CancelAsk();
                return;
            }
            BackToPicker(keeper.Store.SignedInId);
        }

        internal void ResumeAdditionalAvatar()
        {
            PreviewAdditional?.Invoke(new NagiSettings { PerformanceMode = draft.Settings.PerformanceMode });
            ShowAvatars(AvatarChoice.Parse(draft.Profile.Avatar));
            ShowScreen(false);
        }

        internal void FinishAdditionalSetup(Guid id)
        {
            BackToPicker(id);
            mousePosition = Mouse.GetPosition(host);
            ShowScreen(false);
        }

        private void BackToPicker(Guid? focus)
        {
            if (draft != null) PreviewAdditional?.Invoke(null);
            draft = null;
            editing = null;
            if (directEdit)
            {
                Close();
                return;
            }
            model.Confirming = false;
            model.Step = ProfileStep.Picker;
            BuildTiles(focus ?? keeper.Store.SignedInId);
            ShowFocus();
        }

        private void ShowFocus()
        {
            for (var i = 0; i < model.Tiles.Count; i++) model.Tiles[i].IsFocused = model.Step == ProfileStep.Picker && i == tileIndex;
            var onNameStep = model.Step == ProfileStep.Name && !model.Confirming;
            model.NameField.IsFocused = onNameStep && nameIndex == 0;
            model.Next.IsFocused = onNameStep && nameIndex == 1;
            model.ImportPicture.IsFocused = model.Step == ProfileStep.Avatar && avatarAction == model.ImportPicture;
            model.PreviousAvatars.IsFocused = model.Step == ProfileStep.Avatar && avatarAction == model.PreviousAvatars;
            model.NextAvatars.IsFocused = model.Step == ProfileStep.Avatar && avatarAction == model.NextAvatars;
            for (var i = 0; i < model.Avatars.Count; i++)
                model.Avatars[i].IsFocused = model.Step == ProfileStep.Avatar && avatarAction == null && i == avatarIndex;
            if (IsOpen && model.Step == ProfileStep.Avatar && avatarAction == null)
                host.Dispatcher.BeginInvoke(new Action(ShowFocusedAvatar), DispatcherPriority.Loaded);
            model.Cancel.IsFocused = model.Confirming && confirmIndex == 0;
            model.ConfirmRemove.IsFocused = model.Confirming && confirmIndex == 1;
            if (IsOpen)
            {
                var previewProfile = model.Step == ProfileStep.Picker ? FocusedTile?.Profile : editing;
                backdropPreview?.Select(previewProfile?.Id ?? Guid.Empty);
                if (model.Step == ProfileStep.Picker)
                    host.Dispatcher.BeginInvoke(new Action(ShowFocusedProfile), DispatcherPriority.Loaded);
                FocusMoved?.Invoke();
            }
        }

        private void ShowFocusedProfile()
        {
            if (!IsOpen || model.Step != ProfileStep.Picker) return;
            var list = VisualTree.Named<ItemsControl>(host, "NagiProfileTiles");
            (list?.ItemContainerGenerator.ContainerFromIndex(tileIndex) as FrameworkElement)?.BringIntoView();
        }

        private void ShowFocusedAvatar()
        {
            if (!IsOpen || model.Step != ProfileStep.Avatar || avatarAction != null) return;
            var grid = VisualTree.Named<ItemsControl>(host, "NagiAvatarGrid");
            (grid?.ItemContainerGenerator.ContainerFromIndex(avatarIndex) as FrameworkElement)?.BringIntoView();
        }

        public void Close()
        {
            if (!IsOpen || IsFirstSetupOpen || IsSignInOpen) return;
            Hide();
        }

        private void Hide()
        {
            IsOpen = false;
            backdropPreview?.Select(null);
            transition.Hide();
            Closed?.Invoke();
        }

    }
}
