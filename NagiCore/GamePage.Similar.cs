using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed partial class GamePage
    {
        private const string SimilarName = "NagiGamePageSimilar";
        private readonly GameHistory trail = new GameHistory();
        private GameVisit returning;
        private Guid? reopenGame;
        private bool switchingGame;
        private int refreshQueued;

        internal sealed class GameHistory
        {
            private readonly Stack<GameVisit> visits = new Stack<GameVisit>();
            internal int Profile { get; private set; }
            internal int Revision { get; private set; }
            internal int Count => visits.Count;
            internal string ParentName => visits.Peek().Name;
            internal GameVisit[] Snapshot() => visits.Reverse().ToArray();
            internal void Push(GameVisit visit) => visits.Push(visit);
            internal void Clear() => visits.Clear();
            internal int Invalidate() => ++Revision;

            internal void ChangeProfile()
            {
                Clear();
                Invalidate();
                Profile++;
            }

            internal GameVisit Previous(Func<Guid, bool> available)
            {
                while (visits.Count > 0)
                {
                    var visit = visits.Pop();
                    if (available(visit.Parent)) return visit;
                }
                return null;
            }
        }

        internal sealed class GameVisit
        {
            internal Guid Parent;
            internal string Name;
            internal Guid Child;
            internal int Index;
            internal int Action;
            internal int Media;
            internal int Dlc;
        }

        internal void ProfileChanged()
        {
            returning = null;
            reopenGame = null;
            if (trail.Count > 0 || switchingGame) CloseImmediately();
            trail.ChangeProfile();
            QueueSimilar();
        }

        private void QueueSimilar()
        {
            if (details == null || model == null || Interlocked.Exchange(ref refreshQueued, 1) != 0) return;
            details.Dispatcher.BeginInvoke(new Action(() =>
            {
                Interlocked.Exchange(ref refreshQueued, 0);
                if (IsOpen && !switchingGame) RefreshSimilar(trail.Invalidate());
            }), DispatcherPriority.Background);
        }

        private bool Current(int revision) => revision == trail.Revision && IsOpen;

        private async void RefreshSimilar(int revision)
        {
            try
            {
                var game = api.Database.Games.Get(model.Info.Game.Id);
                if (game == null || game.Hidden && trail.Count > 0)
                {
                    BackToGame();
                    return;
                }

                var query = new SimilarGames { Current = game.Id, Name = game.Name };
                if (game.Series != null)
                    foreach (var series in game.Series)
                        if (!string.IsNullOrWhiteSpace(series?.Name)) query.Series.Add(series.Id);
                if (game.Developers != null)
                    foreach (var developer in game.Developers)
                        if (developer != null) query.Developers[developer.Id] = developer.Name;
                if (game.Genres != null)
                    foreach (var genre in game.Genres)
                        if (genre != null) query.Genres[genre.Id] = genre.Name;

                var library = new List<LibraryCandidate>();
                if (query.Series.Count > 0 || query.Genres.Count > 0)
                {
                    foreach (var other in api.Database.Games.ToList())
                    {
                        library.Add(new LibraryCandidate
                        {
                            Id = other.Id, Name = other.Name, Hidden = other.Hidden, Installed = other.IsInstalled,
                            Series = other.SeriesIds?.ToArray(), Developers = other.DeveloperIds?.ToArray(),
                            Genres = other.GenreIds?.ToArray()
                        });
                        if (library.Count % 200 != 0) continue;
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        if (!Current(revision)) return;
                    }
                }

                var matches = await Task.Run(() => query.Rank(library));
                if (!Current(revision)) return;
                matches = matches.Where(m => Available(m.Id) != null).ToArray();
                var shots = model.Screenshots;
                var focused = shots.Zone == GamePageZone.Similar;
                shots.ShowSimilar(matches);
                var visit = returning;
                returning = null;
                if (visit != null && model.Tab == GamePageTab.Overview && shots.Zone == GamePageZone.Actions)
                {
                    shots.RestoreSimilar(visit.Child, visit.Index, visit.Media, visit.Dlc);
                    focused = true;
                }
                if (focused)
                {
                    if (shots.Zone == GamePageZone.Similar) FocusSimilar(true);
                    else if (shots.Zone == GamePageZone.Dlc) FocusDlcTile(true);
                    else
                    {
                        overviewGlide?.Reset();
                        if (shots.Zone == GamePageZone.Shots) FocusShot();
                        else FocusAction(actionIndex);
                    }
                }

                await LoadSimilarArt(matches, () => Current(revision), Available,
                    path => api.Database.GetFullFilePath(path), file => Task.Run<ImageSource>(() => ArtLoader.Decode(file, 640)));
            }
            catch (Exception error)
            {
                if (Current(revision)) returning = null;
                NagiLog.Info("Similar games unavailable: " + error.Message);
            }
        }

        internal static async Task LoadSimilarArt(IEnumerable<SimilarGame> matches, Func<bool> current,
            Func<Guid, Game> available, Func<string, string> resolve, Func<string, Task<ImageSource>> decode)
        {
            foreach (var match in matches)
            {
                if (!current()) return;
                var item = available(match.Id);
                if (item == null) continue;
                foreach (var path in new[] { item.BackgroundImage, item.CoverImage, item.Icon })
                {
                    if (!LocalArt(path)) continue;
                    ImageSource image;
                    try
                    {
                        var file = resolve(path);
                        if (!LocalArt(file)) continue;
                        image = await decode(file);
                    }
                    catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException ||
                        error is ArgumentException || error is NotSupportedException)
                    {
                        if (!current()) return;
                        continue;
                    }
                    if (!current()) return;
                    if (image == null) continue;
                    match.Contain = path != item.BackgroundImage;
                    match.Picture = image;
                    break;
                }
            }
        }

        internal static bool LocalArt(string path) => !string.IsNullOrWhiteSpace(path)
            && !path.Replace('/', '\\').StartsWith(@"\\", StringComparison.Ordinal)
            && (!Uri.TryCreate(path, UriKind.Absolute, out var uri) || uri.IsFile && !uri.IsUnc);

        private Game Available(Guid id)
        {
            var game = api.Database.Games.Get(id);
            return game == null || game.Hidden || string.IsNullOrWhiteSpace(game.Name) ? null : game;
        }

        private void AlignSimilar(object sender, SizeChangedEventArgs e)
        {
            if (sender != overviewRows || model?.Screenshots.Zone != GamePageZone.Similar) return;
            // The ScrollViewer publishes the new extent after its content's SizeChanged.
            details.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (sender == overviewRows && model?.Screenshots.Zone == GamePageZone.Similar)
                    ShowOverviewRow("SimilarRow", true);
            }), DispatcherPriority.Loaded);
        }

        private void FocusSimilar(bool instant)
        {
            var shots = model.Screenshots;
            details.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (model?.Screenshots != shots || shots.Zone != GamePageZone.Similar) return;
                var list = VisualTree.Named<ItemsControl>(page, SimilarName);
                if (list?.ItemContainerGenerator.ContainerFromIndex(shots.SimilarIndex) is FrameworkElement tile)
                    VisualTree.Descendants(tile).OfType<Button>().FirstOrDefault()?.Focus();
                ShowOverviewRow("SimilarRow", instant);
                FocusMoved?.Invoke();
            }), DispatcherPriority.Loaded);
        }

        private void OpenSimilar(SimilarGame match)
        {
            var shots = model.Screenshots;
            var index = shots.Similar.ToList().IndexOf(match);
            if (index < 0 || switchingGame) return;
            if (Available(match.Id) == null)
            {
                QueueSimilar();
                return;
            }

            trail.Push(new GameVisit
            {
                Parent = model.Info.Game.Id, Name = model.Info.Name, Child = match.Id, Index = index,
                Action = actionIndex, Media = shots.ReturnShot, Dlc = shots.DlcIndex
            });
            SwitchGame(match.Id, null);
        }

        private void BackToGame()
        {
            var visit = trail.Previous(id => Available(id) != null);
            if (visit == null) playnite.CloseDetails();
            else SwitchGame(visit.Parent, visit);
        }

        private async void SwitchGame(Guid id, GameVisit visit)
        {
            var ticket = opened;
            trail.Invalidate();
            switchingGame = true;
            var picture = await ReadArtwork(Available(id)?.BackgroundImage);
            if (ticket != opened || !IsOpen || !switchingGame) return;
            if (Available(id) == null)
            {
                switchingGame = false;
                if (visit != null) BackToGame();
                else
                {
                    trail.Previous(_ => true);
                    QueueSimilar();
                }
                return;
            }
            nextClosesOnBack = closesOnBack;
            Closed(switching: true);
            OpenPage(id, visit, picture);
        }
    }
}
