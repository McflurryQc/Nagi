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
        private const int SquareDecodeWidth = 560;

        private readonly SquareArt squares;
        private readonly PictureCache<BitmapSource> squarePictures = new PictureCache<BitmapSource>(64);
        private readonly Dictionary<Border, SquareTile> squareTiles = new Dictionary<Border, SquareTile>();
        private readonly HashSet<Guid> prioritizedSquares = new HashSet<Guid>();
        private bool squareTilesOn;
        private bool prioritizeSquares;
        private bool squareRefreshQueued;
        private bool loadingSquare;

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

        private IEnumerable<Guid> VisibleSquareIds()
        {
            foreach (var item in RealizedSquareCovers())
            {
                var top = item.TranslatePoint(new Point(), list).Y;
                if (item.ActualHeight > 0 && top < list.ActualHeight && top + item.ActualHeight > 0 && SquareGameId(item) is Guid id)
                    yield return id;
            }
        }

        internal IEnumerable<Game> VisibleSquareGames() =>
            VisibleSquareIds().Select(id => api.Database.Games.Get(id)).Where(game => game != null).ToList();

        private void QueueSquareTiles()
        {
            if (!ShowSquareArt || squareRefreshQueued) return;
            squareRefreshQueued = true;
            list.Dispatcher.BeginInvoke(new Action(RefreshSquareTiles), DispatcherPriority.Background);
        }

        private void RefreshSquareTiles()
        {
            squareRefreshQueued = false;
            if (!ShowSquareArt) return;
            var realized = new HashSet<Border>();
            foreach (var item in RealizedSquareCovers())
            {
                if (!(SquareGameId(item) is Guid id) || !(item.Template?.FindName(SquareArtLayer, item) is Border layer)) continue;
                realized.Add(layer);
                if (squareTiles.TryGetValue(layer, out var existing) && existing.GameId == id) continue;
                RemoveSquareTile(layer);
                squareTiles.Add(layer, new SquareTile(item, id));
                layer.DataContextChanged += SquareTileRecycled;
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
            LoadSquarePictures();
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
            foreach (var layer in squareTiles.Where(pair => pair.Value.GameId == id).Select(pair => pair.Key).ToList())
                squareTiles[layer] = new SquareTile(squareTiles[layer].Container, id);

            if (ShowSquareArt) LoadSquarePictures();
        }

        // Keep one decode in flight. After it finishes, pick from the current viewport instead of work queued during scrolling.
        private async void LoadSquarePictures()
        {
            if (loadingSquare) return;
            loadingSquare = true;
            try
            {
                while (ShowSquareArt)
                {
                    var next = squareTiles.FirstOrDefault(pair => !pair.Value.Loaded);
                    if (next.Value == null) break;
                    var tile = next.Value;
                    tile.Loaded = true;
                    var key = tile.GameId.ToString();
                    var picture = squarePictures.Get(key) ??
                        await Task.Run(() => ArtLoader.Decode(squares.FileFor(tile.GameId), SquareDecodeWidth));

                    // Playnite can recycle the container or an edit can replace this request during the decode.
                    if (!ShowSquareArt || !squareTiles.TryGetValue(next.Key, out var current) || current != tile ||
                        !Equals(SquareGameId(tile.Container), tile.GameId)) continue;

                    squarePictures.Add(key, picture);
                    next.Key.Background = picture == null ? null : new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
                }
            }
            finally
            {
                loadingSquare = false;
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
            public bool Loaded { get; set; }
        }
    }
}
