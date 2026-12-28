using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed partial class ReplayScreen : IDisposable
    {
        private readonly Grid host;
        private readonly Func<ActivityGame[]> captureGames;
        private readonly Func<CancellationToken, Func<List<GalleryFile>>> captureFiles;
        private readonly Func<Guid, string> backdropPath;
        private readonly PlaySessions source;
        private readonly TrophyStore trophies;
        private readonly HintBar hints;
        private readonly ActivityModel activity;
        private readonly Action restore;
        private readonly Func<bool> canFocus;
        private readonly ActivityRefresh<ReplayHistory> reader;
        private readonly ActivityRefresh<ReplayStats> calculator;
        private readonly ActivityRefresh<List<GalleryFile>> gallery;
        private readonly ActivityRefresh<ReplayExtras> previews;
        private readonly ActivityRefresh<ReplayExtras> achievements;
        private readonly ActivityRefresh<ImageSource[]> artwork;
        private CancellationTokenSource visit, period;
        private ReplayHistory history;
        private ReplayNavigation nav;
        private ReplayStats stats;
        private ReplayExtras unlocks, captures;
        private List<GalleryFile> files;
        private ImageSource[] images;
        private UIElement origin;
        private bool failed, stale;
        internal bool Open => visit != null;

        internal ReplayScreen(Grid host, PlaySessions source, TrophyStore trophies, HintBar hints,
            ActivityModel activity, Action restore, Func<ActivityGame[]> captureGames,
            Func<CancellationToken, Func<List<GalleryFile>>> captureFiles, Func<Guid, string> backdropPath, Func<bool> canFocus)
        {
            this.host = host;
            this.captureGames = captureGames;
            this.captureFiles = captureFiles;
            this.backdropPath = backdropPath;
            this.source = source;
            this.trophies = trophies;
            this.hints = hints;
            this.activity = activity;
            this.restore = restore;
            this.canFocus = canFocus;
            var dispatcher = host.Dispatcher;
            reader = new ActivityRefresh<ReplayHistory>(dispatcher, Loaded, null);
            calculator = new ActivityRefresh<ReplayStats>(dispatcher, Calculated, null);
            gallery = new ActivityRefresh<List<GalleryFile>>(dispatcher, value => { files = value; ReadPictures(); }, null);
            previews = new ActivityRefresh<ReplayExtras>(dispatcher, value =>
            {
                captures = value;
                if (nav.View != ReplayView.Story) UpdateAvailability();
            }, null);
            achievements = new ActivityRefresh<ReplayExtras>(dispatcher, value =>
            {
                if (nav.View == ReplayView.Story) return;
                if (unlocks?.Unlocks == value?.Unlocks && unlocks?.Days == value?.Days &&
                    unlocks?.Games == value?.Games && unlocks?.Highest == value?.Highest) return;
                unlocks = value;
                UpdateAvailability();
                Render();
            }, null);
            artwork = new ActivityRefresh<ImageSource[]>(dispatcher, value => { images = value; ShowImages(); }, null);
            activity.OpenReplay = new ActionCommand(Start);
            hints.StyleChanged += HintsChanged;
            HintsChanged();
        }

        private void HintsChanged()
        {
            activity.ReplayHint = new Hint(ButtonLabels.For(PadButton.X, hints.Style), "NagiCoreTextReplay");
            if (Open) ShowHints();
        }

        private void Start()
        {
            if (Open || !canFocus()) return;
            origin = Keyboard.FocusedElement as UIElement;
            stale = false;
            nav = new ReplayNavigation();
            host.Visibility = Visibility.Visible;
            trophies.Changed += ReadUnlocks;
            Load();
        }

        // A library change waits for the landing page or Full stats, so it never moves the current chapter or the picker.
        internal void Refresh()
        {
            if (!Open) return;
            if (nav.View == ReplayView.Story || nav.View == ReplayView.Picker)
            {
                stale = true;
                return;
            }
            stale = false;
            StopReads();
            nav.View = nav.View == ReplayView.Stats ? ReplayView.Stats : ReplayView.Landing;
            Load();
        }

        private void Load()
        {
            visit = new CancellationTokenSource();
            var token = visit.Token;
            failed = false;
            Render();
            var games = captureGames();
            var now = DateTime.Now;
            reader.Request(() => ReplayHistory.Read(source.Read, games, now, token));
        }

        private void Loaded(ReplayHistory value)
        {
            history = value;
            if (value == null || !value.First.HasValue)
            {
                failed = value == null || value.Incomplete;
                nav.Periods = Array.Empty<ReplayPeriod>();
                Render();
                return;
            }
            nav.Load(history, nav.Periods.Length == 0 ? (ReplayPeriod?)null : nav.Period);
            Calculate();
            gallery.Request(captureFiles(visit.Token));
        }

        private void Calculate()
        {
            ClearPeriod();
            period = new CancellationTokenSource();
            var snapshot = history;
            var selected = nav.Period;
            var week = Words.Culture.DateTimeFormat.FirstDayOfWeek;
            calculator.Request(() => new ReplayStats(snapshot, selected, week));
            Render();
        }

        private void Calculated(ReplayStats value)
        {
            stats = value;
            failed = stats == null;
            if (stats?.Top.Length > 0)
            {
                var games = stats.Top.Select(g => g.Game).ToArray();
                var path = backdropPath(games[0].Id);
                var token = period.Token;
                artwork.Request(() =>
                {
                    var result = new ImageSource[games.Length + 1];
                    for (int i = 0; i < games.Length && !token.IsCancellationRequested; i++)
                        result[i] = ActivityTile.ReadCover(games[i], 360);
                    if (!token.IsCancellationRequested && ArtLoader.IsLocalFile(path))
                        result[games.Length] = ArtLoader.Decode(path, 1920);
                    return result;
                });
                ReadUnlocks();
                ReadPictures();
            }
            UpdateAvailability();
            Render();
        }

        private void ReadPictures()
        {
            if (files == null || stats == null || stats.Top.Length == 0) return;
            var token = period.Token;
            var snapshot = history;
            var selected = stats.Period;
            var galleryFiles = files;
            previews.Request(() =>
            {
                var result = new ReplayExtras();
                result.Preview(snapshot, selected, galleryFiles, c => CapturePictures.ReadTile(c).GetAwaiter().GetResult(), token);
                return result;
            });
        }

        private void ReadUnlocks()
        {
            if (stats == null || stats.Top.Length == 0 || nav.View == ReplayView.Story) return;
            var snapshot = history;
            var selected = stats.Period;
            var sets = trophies.Availability == TrophyAvailability.Ready ? trophies.All : null;
            achievements.Request(() =>
            {
                var result = new ReplayExtras();
                result.Count(snapshot, selected, sets);
                return result;
            });
        }

        private void UpdateAvailability() =>
            nav.Ready(stats?.Top.Length > 0, unlocks?.Unlocks > 0, captures?.Pictures.Count > 0);

        private void ClearPeriod()
        {
            period?.Cancel();
            period?.Dispose();
            period = null;
            calculator.Hide();
            artwork.Hide();
            previews.Hide();
            achievements.Hide();
            images = null;
            stats = null;
            unlocks = captures = null;
            failed = false;
        }

        private void StopReads()
        {
            visit.Cancel();
            visit.Dispose();
            visit = null;
            reader.Hide();
            gallery.Hide();
            ClearPeriod();
            history = null;
            files = null;
        }

        internal void Close(bool returnFocus)
        {
            if (!Open) return;
            trophies.Changed -= ReadUnlocks;
            StopReads();
            host.Visibility = Visibility.Collapsed;
            host.Children.Clear();
            ClearControls();
            nav = null;
            if (returnFocus && canFocus())
            {
                if (origin is ListBoxItem || origin?.IsVisible != true || !origin.Focus()) restore();
            }
            origin = null;
        }

        public void Dispose()
        {
            Close(false);
            hints.StyleChanged -= HintsChanged;
            reader.Dispose();
            gallery.Dispose();
            calculator.Dispose();
            artwork.Dispose();
            previews.Dispose();
            achievements.Dispose();
        }

        internal bool Handle(NagiInput input)
        {
            if (!Open)
            {
                if (input.Kind == InputKind.Press) Start();
                return true;
            }
            var action = input.Action;
            if (input.Kind == InputKind.Press || input.Kind == InputKind.Repeat &&
                (action == NagiAction.MoveUp || action == NagiAction.MoveDown ||
                 action == NagiAction.MoveLeft || action == NagiAction.MoveRight) && nav.View != ReplayView.Story)
                Act(action);
            return true;
        }

        private void Act(NagiAction action)
        {
            if (!Open) return;
            var before = nav.View;
            var old = nav.Selected;
            if (action == NagiAction.Back)
            {
                if (before == ReplayView.Landing) { Close(true); return; }
                nav.Back();
            }
            else if (history == null || nav.Periods.Length == 0) return;
            else if (before == ReplayView.Story)
            {
                if (action == NagiAction.MoveLeft && nav.Chapter > 0) nav.Chapter--;
                else if (action == NagiAction.Confirm || action == NagiAction.MoveRight && !nav.Last) nav.Confirm();
                else return;
            }
            else if (action == NagiAction.PreviousTab || action == NagiAction.NextTab)
            {
                int delta = action == NagiAction.PreviousTab ? -1 : 1;
                if (before == ReplayView.Picker) nav.Year(delta);
                else nav.Step(delta);
            }
            else if (stats == null && !failed) return;
            else if (action == NagiAction.Confirm) nav.Confirm();
            else
            {
                var draft = nav.Draft;
                nav.Move(action == NagiAction.MoveLeft ? -1 : action == NagiAction.MoveRight ? 1 : 0,
                    action == NagiAction.MoveUp ? -1 : action == NagiAction.MoveDown ? 1 : 0);
                if (before != ReplayView.Picker || nav.Periods[draft].Year == nav.Periods[nav.Draft].Year)
                {
                    Focus();
                    return;
                }
            }
            if (stale && nav.View != ReplayView.Story && nav.View != ReplayView.Picker)
            {
                Refresh();
                return;
            }
            if (before == ReplayView.Story && nav.View != before) { UpdateAvailability(); ReadUnlocks(); }
            if (nav.Selected != old) Calculate();
            else Render();
        }
    }
}
