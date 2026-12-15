using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Nagi.Core
{
    public sealed class SignInModel : Observable
    {
        private ImageSource code;
        private string status;
        private bool failed;

        public ImageSource Code
        {
            get => code;
            set
            {
                Set(ref code, value);
                Notify(nameof(HasCode));
            }
        }

        public bool HasCode => code != null;

        public string Status
        {
            get => status;
            set => Set(ref status, value);
        }

        public bool Failed
        {
            get => failed;
            set => Set(ref failed, value);
        }
    }

    // Signing the profile in to Steam with a QR code the Steam mobile app scans and approves (NagiSignInHost, shown
    // through NagiLive.SignInVisibility). It takes every button while open: B cancels and saves nothing; after a denied or
    // expired code, or with Steam out of reach, A starts again with a new code.
    public sealed class SteamSignInScreen
    {
        public const string HostName = "NagiSignInHost";

        private readonly LiveState live;
        private readonly SteamAccount steam;
        private readonly SignInModel model = new SignInModel();
        private ContentControl host;
        private OverlayMotion transition;
        private SteamSignIn signIn;

        public SteamSignInScreen(LiveState live, SteamAccount steam)
        {
            this.live = live;
            this.steam = steam;
            live.SignInVisibility = Visibility.Collapsed;
        }

        // True when the profile is now signed in.
        public event Action<bool> Closed;

        public event Action FocusMoved;

        public bool IsOpen { get; private set; }

        public HintPlace HintPlace => model.Failed ? HintPlace.SteamSignInFailed : HintPlace.SteamSignIn;

        public void Attach(Window window, MotionPublisher motion)
        {
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null) NagiLog.Info($"Steam sign-in: the theme has no {HostName}");
            else
            {
                host.Content = model;
                transition = new OverlayMotion(motion, host, () => live.SignInVisibility = Visibility.Collapsed);
            }
        }

        public bool Owns(PadButton button) => IsOpen;

        public void Open()
        {
            if (host == null || steam.Connection.Login == null || IsOpen) return;
            IsOpen = true;
            live.SignInVisibility = Visibility.Visible;
            transition.Show();
            Begin();
            NagiLog.Info("Steam sign-in: opened");
        }

        private void Begin()
        {
            signIn?.Cancel();
            model.Code = null;
            model.Failed = false;
            model.Status = Words.Say("NagiCoreTextAskingSteamForACode");
            signIn = new SteamSignIn(steam.Connection.Login);
            signIn.Changed += Follow;
            signIn.Start();
            FocusMoved?.Invoke();
        }

        private void Follow(SteamSignIn which)
        {
            if (which != signIn || !IsOpen) return;
            switch (which.State)
            {
                case SteamSignIn.States.Waiting:
                    model.Code = Picture(which.ChallengeUrl);
                    model.Status = Words.Say("NagiCoreTextScanTheCodeWithTheSteamAppOnYourPhone");
                    break;
                case SteamSignIn.States.Scanned:
                    model.Status = Words.Say("NagiCoreTextApproveTheSignInInTheSteamApp");
                    break;
                case SteamSignIn.States.Approved:
                    Close(true);
                    return;
                case SteamSignIn.States.Ended:
                    model.Code = null;
                    model.Failed = true;
                    model.Status = Words.Say("NagiCoreTextTheCodeWasDeniedOrExpired");
                    break;
                case SteamSignIn.States.Unreachable:
                    model.Code = null;
                    model.Failed = true;
                    model.Status = Words.Say("NagiCoreTextSteamCantBeReachedRightNow");
                    break;
            }

            FocusMoved?.Invoke();
        }

        private static ImageSource Picture(string url)
        {
            try
            {
                return url == null ? null : new QrCode(url).Picture();
            }
            catch (ArgumentException)
            {
                NagiLog.Info("Steam sign-in: the code was too long to draw");
                return null;
            }
        }

        public bool Handle(NagiInput input)
        {
            if (!IsOpen) return false;
            if (input.Kind != InputKind.Press) return true;
            if (input.Action == NagiAction.Back) Close(false);
            else if (input.Action == NagiAction.Confirm && model.Failed) Begin();
            return true;
        }

        public void Close(bool approved)
        {
            if (!IsOpen) return;
            signIn?.Cancel();
            signIn = null;
            IsOpen = false;
            transition.Hide();
            NagiLog.Info("Steam sign-in: " + (approved ? "closed, signed in" : "cancelled"));
            Closed?.Invoke(approved);
        }
    }
}
