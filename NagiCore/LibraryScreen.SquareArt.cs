using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed partial class LibraryScreen
    {
        private const string SquareArtLayer = "NagiLibrarySquareArt";
        private const int SquareDecodeWidth = SquareArt.DecodeWidth;
        private const int MaxSquareDecodes = 3;

        private readonly SquareArt squares;
        private readonly PictureCache<BitmapSource> squarePictures = new PictureCache<BitmapSource>(64);
        private readonly Dictionary<Border, SquareTile> squareTiles = new Dictionary<Border, SquareTile>();
        private readonly HashSet<Guid> prioritizedSquares = new HashSet<Guid>();
        private bool squareTilesOn;
        private bool prioritizeSquares;
        private DispatcherOperation squareRefresh;
        private int activeSquareDecodes;

        private bool ShowSquareArt => squareTilesOn && list.IsVisible;

        private void ObserveSquareTiles()
        {
            list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => QueueSquareTiles()), true);
            list.ItemContainerGenerator.StatusChanged += (s, e) => QueueSquareTiles();
            list.ItemContainerGenerator.ItemsChanged += (s, e) => QueueSquareTiles();
            list.IsVisibleChanged += (s, e) =>
            {
                if (list.IsVisible) QueueSquareTiles();
                else ClearSquareTiles();
            };
            squares.Arrived += id => list.Dispatcher.BeginInvoke(new Action(() => SquareArrived(id)));
        }

        internal void ApplySquareTiles(NagiSettings current)
        {
            if (list == null) return;
            squareTilesOn = current.LibrarySquareTiles;
            prioritizeSquares = squareTilesOn && !current.SquareTiles;
            if (!prioritizeSquares) prioritizedSquares.Clear();
            if (squareTilesOn) QueueSquareTiles();
            else ClearSquareTiles();
        }

        private IEnumerable<ListBoxItem> RealizedSquareCovers()
        {
            if (shapedPanel == null || list?.IsVisible != true) yield break;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(shapedPanel); i++)
            {
                if (VisualTreeHelper.GetChild(shapedPanel, i) is ListBoxItem item) yield return item;
            }
        }

        private object SquareGameId(ListBoxItem item) =>
            LibraryFocus.IdOf(list.ItemContainerGenerator.ItemFromContainer(item));

        private bool InSquareViewport(ListBoxItem item)
        {
            var top = item.TranslatePoint(new Point(), list).Y;
            return item.ActualHeight > 0 && top < list.ActualHeight && top + item.ActualHeight > 0;
        }

        private IEnumerable<Guid> VisibleSquareIds()
        {
            foreach (var item in RealizedSquareCovers())
            {
                if (InSquareViewport(item) && SquareGameId(item) is Guid id) yield return id;
            }
        }

        internal IEnumerable<Game> VisibleSquareGames() =>
            VisibleSquareIds().Select(id => api.Database.Games.Get(id)).Where(game => game != null).ToList();

        private void QueueSquareTiles()
        {
            if (!ShowSquareArt || squareRefresh != null) return;
            // LayoutUpdated runs before the grid is drawn. Keep a fallback for edits that need no layout.
            list.LayoutUpdated += SquareLayoutUpdated;
            squareRefresh = list.Dispatcher.BeginInvoke(new Action(RefreshSquareTiles), DispatcherPriority.Loaded);
        }

        private void SquareLayoutUpdated(object sender, EventArgs e)
        {
            if (!list.IsArrangeValid) return;
            RefreshSquareTiles();
        }

        private void RefreshSquareTiles()
        {
            list.LayoutUpdated -= SquareLayoutUpdated;
            if (squareRefresh?.Status == DispatcherOperationStatus.Pending) squareRefresh.Abort();
            squareRefresh = null;
            if (!ShowSquareArt) return;
            var realized = new HashSet<Border>();
            var pending = 0;
            foreach (var item in RealizedSquareCovers())
            {
                if (!(SquareGameId(item) is Guid id) || !(item.Template?.FindName(SquareArtLayer, item) is Border layer)) continue;
                realized.Add(layer);
                if (!squareTiles.TryGetValue(layer, out var tile) || tile.GameId != id)
                {
                    RemoveSquareTile(layer);
                    tile = PrepareSquareTile(item, id, layer);
                    squareTiles.Add(layer, tile);
                    layer.DataContextChanged += SquareTileRecycled;
                }

                if (tile.Started) continue;
                tile.Visible = InSquareViewport(item);
                pending++;
            }

            foreach (var layer in squareTiles.Keys.Where(layer => !realized.Contains(layer)).ToList()) RemoveSquareTile(layer);
            if (prioritizeSquares)
            {
                var visible = VisibleSquareIds().ToList();
                if (!prioritizedSquares.SetEquals(visible))
                {
                    prioritizedSquares.Clear();
                    prioritizedSquares.UnionWith(visible);
                    squares.Prefer(visible.Select(id => api.Database.Games.Get(id)).Where(game => game != null));
                }
            }
            var workers = Math.Min(pending, MaxSquareDecodes - activeSquareDecodes);
            for (var i = 0; i < workers; i++) LoadSquarePictures();
        }

        private SquareTile PrepareSquareTile(ListBoxItem item, Guid id, Border layer)
        {
            var tile = new SquareTile(item, id);
            var picture = squarePictures.Get(id.ToString());
            var fallback = picture == null;
            if (fallback)
            {
                var cover = api?.Database.Games.Get(id)?.CoverImage;
                tile.CoverPath = string.IsNullOrEmpty(cover) ? null : api.Database.GetFullFilePath(cover);
                picture = squares.CachedFallback(tile.CoverPath);
                if (picture == null || squares.FileFor(id) != null) return tile;
            }

            tile.Started = true;
            ShowSquare(layer, picture, fallback);
            return tile;
        }

        private void SquareTileRecycled(object sender, DependencyPropertyChangedEventArgs e)
        {
            RemoveSquareTile((Border)sender);
            QueueSquareTiles();
        }

        private void ClearSquareTiles()
        {
            foreach (var layer in squareTiles.Keys.ToList()) RemoveSquareTile(layer);
            prioritizedSquares.Clear();
        }

        private void RemoveSquareTile(Border layer)
        {
            if (!squareTiles.Remove(layer)) return;
            layer.DataContextChanged -= SquareTileRecycled;
            layer.ClearValue(Border.BackgroundProperty);
        }

        private void SquareArrived(Guid id)
        {
            squarePictures.Remove(id.ToString());
            var layers = squareTiles.Where(pair => pair.Value.GameId == id).Select(pair => pair.Key).ToList();
            if (layers.Count == 0) return;
            foreach (var layer in layers)
                squareTiles[layer] = PrepareSquareTile(squareTiles[layer].Container, id, layer);

            QueueSquareTiles();
        }

        private static void ShowSquare(Border layer, BitmapSource picture, bool fallback = false) =>
            layer.Background = picture == null ? null : new ImageBrush(picture)
            {
                Stretch = Stretch.UniformToFill,
                AlignmentY = fallback ? AlignmentY.Top : AlignmentY.Center
            };

        // Pick from the latest viewport whenever a slot opens. Never queue a whole filter on the thread pool.
        private async void LoadSquarePictures()
        {
            activeSquareDecodes++;
            try
            {
                while (ShowSquareArt && squareRefresh == null)
                {
                    var next = squareTiles.FirstOrDefault(pair => !pair.Value.Started && pair.Value.Visible);
                    if (next.Value == null) next = squareTiles.FirstOrDefault(pair => !pair.Value.Started);
                    var tile = next.Value;
                    if (tile == null) break;
                    tile.Started = true;
                    string fallbackKey = null;
                    var picture = await Task.Run(() =>
                    {
                        var path = squares.FileFor(tile.GameId);
                        if (path != null) return ArtLoader.Decode(path, SquareDecodeWidth);
                        fallbackKey = ArtLoader.CoverKey(tile.CoverPath, SquareDecodeWidth);
                        return fallbackKey == null ? null : ArtLoader.Decode(tile.CoverPath, SquareDecodeWidth);
                    });

                    // Playnite can recycle the container or an edit can replace this request during the decode.
                    if (!ShowSquareArt || !squareTiles.TryGetValue(next.Key, out var current) || current != tile ||
                        !Equals(SquareGameId(tile.Container), tile.GameId)) continue;

                    if (fallbackKey != null) squares.RememberFallback(tile.CoverPath, fallbackKey, picture);
                    else squarePictures.Add(tile.GameId.ToString(), picture);
                    ShowSquare(next.Key, picture, fallbackKey != null);
                }
            }
            finally
            {
                activeSquareDecodes--;
            }
        }

        private sealed class SquareTile
        {
            public SquareTile(ListBoxItem container, Guid gameId)
            {
                Container = container;
                GameId = gameId;
            }

            public ListBoxItem Container { get; }
            public Guid GameId { get; }
            public string CoverPath { get; set; }
            public bool Started { get; set; }
            public bool Visible { get; set; }
        }
    }
}
