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
        private PictureCache<BitmapSource> squarePictures = SquareCache(SquareDecodeWidth);
        private readonly PictureCache<Lazy<BitmapSource>> portraitDecodes = new PictureCache<Lazy<BitmapSource>>(MaxSquareDecodes);
        private readonly Dictionary<Border, SquareTile> squareTiles = new Dictionary<Border, SquareTile>();
        private readonly HashSet<Border> realizedLayers = new HashSet<Border>();
        private readonly HashSet<Guid> prioritizedSquares = new HashSet<Guid>();
        private bool squareTilesOn;
        private bool performanceMode;
        private int tileDecodeWidth = SquareDecodeWidth;
        private bool portraitTilesOn;
        private bool prioritizeSquares;
        private DispatcherOperation squareRefresh;
        private int activeSquareDecodes;

        private bool ShowTileArt => (squareTilesOn || portraitTilesOn) && list.IsVisible;

        private void ObserveSquareTiles()
        {
            list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) =>
            {
                // Moving a finished row does not change its art. The generator reports new and recycled rows.
                if (activeSquareDecodes > 0 || prioritizeSquares || e.ViewportHeightChange != 0 || e.ViewportWidthChange != 0 ||
                    e.ExtentHeightChange != 0 || e.ExtentWidthChange != 0) QueueSquareTiles();
            }), true);
            list.ItemContainerGenerator.StatusChanged += (s, e) => QueueSquareTiles();
            list.ItemContainerGenerator.ItemsChanged += (s, e) => QueueSquareTiles();
            list.IsVisibleChanged += (s, e) =>
            {
                if (list.IsVisible) QueueSquareTiles();
                // Hidden sections stay measured. Keep their finished covers, but let interrupted loads retry on return.
                else ClearSquareTiles(keepReady: true);
            };
            squares.Arrived += id => list.Dispatcher.BeginInvoke(new Action(() => SquareArrived(id)));
        }

        internal void ApplySquareTiles(NagiSettings current)
        {
            if (list == null) return;
            // Large portraits can exceed the shared decoder's resolution. Leave them to Playnite.
            var portraits = !current.LibrarySquareTiles && current.CoverSize != CoverSize.Large;
            if (squareTilesOn != current.LibrarySquareTiles || portraitTilesOn != portraits) ClearSquareTiles();
            performanceMode = current.PerformanceMode;
            squareTilesOn = current.LibrarySquareTiles;
            portraitTilesOn = portraits;
            // Collapsing the presenter before layout avoids a second Playnite decode underneath every tile.
            ResourceWriter.Set(list.Resources, "NagiLibraryNativeCoverVisibility",
                squareTilesOn || portraitTilesOn ? Visibility.Collapsed : Visibility.Visible);
            prioritizeSquares = squareTilesOn && !current.SquareTiles;
            if (!prioritizeSquares) prioritizedSquares.Clear();
            QueueSquareTiles();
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
            if (!ShowTileArt || squareRefresh != null) return;
            // LayoutUpdated runs before the grid is drawn. Keep a fallback for edits that need no layout.
            list.LayoutUpdated += SquareLayoutUpdated;
            squareRefresh = list.Dispatcher.BeginInvoke(new Action(RefreshSquareTiles), DispatcherPriority.Loaded);
        }

        private void SquareLayoutUpdated(object sender, EventArgs e)
        {
            if (!list.IsArrangeValid) return;
            RefreshSquareTiles();
        }

        internal static int TileDecodeWidth(double width, double height, bool performanceMode)
        {
            // Keep twice the focused width for full-quality portraits and enough height for a square crop.
            var pixels = Math.Max(performanceMode ? width : 2 * width, height) * LibraryGrid.LiftScale;
            if (pixels > 0 && pixels <= 256) return 256;
            return pixels > 0 && pixels <= SquareDecodeWidth / 2 ? SquareDecodeWidth / 2 : SquareDecodeWidth;
        }

        // Smaller squares use at most a quarter of the pixels. Keep more rows for reversals within the full-size budget.
        internal static PictureCache<BitmapSource> SquareCache(int width) =>
            new PictureCache<BitmapSource>(width <= SquareDecodeWidth / 2 ? 128 : 64);

        private void UpdateTileDecodeWidth()
        {
            var width = SquareDecodeWidth;
            if ((performanceMode || portraitTilesOn) && resources?["NagiLibraryCoverRect"] is Rect cover && PresentationSource.FromVisual(list) != null)
            {
                // Account for Playnite's scale and monitor DPI, including the focused cover's lift.
                var pixels = list.PointToScreen(cover.BottomRight) - list.PointToScreen(cover.TopLeft);
                width = TileDecodeWidth(Math.Abs(pixels.X), Math.Abs(pixels.Y), performanceMode);
            }

            if (width == tileDecodeWidth) return;
            tileDecodeWidth = width;
            ClearSquareTiles();
            squarePictures = SquareCache(width);
        }

        private void RefreshSquareTiles()
        {
            list.LayoutUpdated -= SquareLayoutUpdated;
            if (squareRefresh?.Status == DispatcherOperationStatus.Pending) squareRefresh.Abort();
            squareRefresh = null;
            if (!ShowTileArt) return;
            UpdateTileDecodeWidth();
            realizedLayers.Clear();
            var pending = 0;
            foreach (var item in RealizedSquareCovers())
            {
                if (!(item.Template?.FindName(SquareArtLayer, item) is Border layer)) continue;
                // Recycling removes the tile on DataContextChanged. Only resolve the generated item for a new row.
                if (!squareTiles.TryGetValue(layer, out var tile))
                {
                    if (!(SquareGameId(item) is Guid id)) continue;
                    tile = PrepareSquareTile(item, id, layer);
                    squareTiles.Add(layer, tile);
                    layer.DataContextChanged += SquareTileRecycled;
                }

                realizedLayers.Add(layer);
                if (tile.Started) continue;
                tile.Visible = InSquareViewport(item);
                pending++;
            }

            if (squareTiles.Count != realizedLayers.Count)
                foreach (var layer in squareTiles.Keys.Where(layer => !realizedLayers.Contains(layer)).ToList()) RemoveSquareTile(layer);
            realizedLayers.Clear();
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
            var picture = squareTilesOn ? squarePictures.Get(id.ToString()) : null;
            var fallback = picture == null;
            if (fallback)
            {
                var cover = api?.Database.Games.Get(id)?.CoverImage;
                tile.CoverPath = string.IsNullOrEmpty(cover) ? null : api.Database.GetFullFilePath(cover);
                picture = squares.CachedFallback(tile.CoverPath, width: tileDecodeWidth, cropTop: squareTilesOn);
                if (picture == null || (squareTilesOn && squares.FileFor(id) != null)) return tile;
            }

            tile.Started = true;
            ShowTile(tile, layer, picture, fallback && squareTilesOn);
            return tile;
        }

        private void SquareTileRecycled(object sender, DependencyPropertyChangedEventArgs e)
        {
            RemoveSquareTile((Border)sender);
            QueueSquareTiles();
        }

        private void ClearSquareTiles(bool keepReady = false)
        {
            foreach (var pair in squareTiles.ToList())
                if (!keepReady || !pair.Value.Ready) RemoveSquareTile(pair.Key);
            prioritizedSquares.Clear();
        }

        private void RemoveSquareTile(Border layer)
        {
            if (!squareTiles.TryGetValue(layer, out var tile)) return;
            squareTiles.Remove(layer);
            tile.NativeCover?.ClearValue(UIElement.VisibilityProperty);
            layer.DataContextChanged -= SquareTileRecycled;
            layer.ClearValue(Border.BackgroundProperty);
        }

        private void SquareArrived(Guid id)
        {
            squarePictures.Remove(id.ToString());
            if (!squareTilesOn) return;
            var layers = squareTiles.Where(pair => pair.Value.GameId == id).Select(pair => pair.Key).ToList();
            if (layers.Count == 0) return;
            foreach (var layer in layers)
            {
                if (!ShowTileArt)
                {
                    RemoveSquareTile(layer);
                    continue;
                }
                var tile = squareTiles[layer];
                tile.NativeCover?.ClearValue(UIElement.VisibilityProperty);
                squareTiles[layer] = PrepareSquareTile(tile.Container, id, layer);
            }

            QueueSquareTiles();
        }

        private static void ShowTile(SquareTile tile, Border layer, BitmapSource picture, bool cropTop)
        {
            // Playnite supplies its missing-cover title and the portrait visible through transparent artwork.
            if (picture == null || (picture.Format != PixelFormats.Bgr24 && picture.Format != PixelFormats.Bgr32 &&
                picture.Format != PixelFormats.Rgb24 && picture.Format != PixelFormats.Gray8))
            {
                var item = tile.Container;
                tile.NativeCover = item.Template?.FindName("NagiLibraryNativeCover", item) as ContentPresenter;
                if (tile.NativeCover != null) tile.NativeCover.Visibility = Visibility.Visible;
            }

            tile.Ready = picture != null;
            var brush = picture == null ? null : new ImageBrush(picture)
            {
                Stretch = Stretch.UniformToFill,
                AlignmentY = cropTop ? AlignmentY.Top : AlignmentY.Center
            };
            brush?.Freeze();
            layer.Background = brush;
        }

        // Pick from the latest viewport whenever a slot opens. Never queue a whole filter on the thread pool.
        private async void LoadSquarePictures()
        {
            activeSquareDecodes++;
            try
            {
                while (ShowTileArt && squareRefresh == null)
                {
                    var next = squareTiles.FirstOrDefault(pair => !pair.Value.Started && pair.Value.Visible);
                    if (next.Value == null) next = squareTiles.FirstOrDefault(pair => !pair.Value.Started);
                    var tile = next.Value;
                    if (tile == null) break;
                    tile.Started = true;
                    string fallbackKey = null;
                    var square = squareTilesOn;
                    var width = tileDecodeWidth;
                    var picture = await Task.Run(() =>
                    {
                        var path = square ? squares.FileFor(tile.GameId) : null;
                        // Many local squares are 512px. Avoid materializing an enlarged 560px copy for each.
                        if (path != null) return WallpaperPictures.DecodeAtMost(path, width);
                        fallbackKey = ArtLoader.CoverKey(tile.CoverPath, width);
                        if (square) fallbackKey = SquareArt.CropKey(fallbackKey);
                        return fallbackKey == null ? null : DecodePortrait(tile.CoverPath, fallbackKey, width, square);
                    });

                    // Playnite can recycle the container or an edit can replace this request during the decode.
                    if (!ShowTileArt || !squareTiles.TryGetValue(next.Key, out var current) || current != tile ||
                        !Equals(SquareGameId(tile.Container), tile.GameId)) continue;

                    if (fallbackKey != null) squares.RememberFallback(tile.CoverPath, fallbackKey, picture);
                    else squarePictures.Add(tile.GameId.ToString(), picture);
                    ShowTile(tile, next.Key, picture, square && fallbackKey != null);
                }
            }
            finally
            {
                activeSquareDecodes--;
            }
        }

        // Adjacent editions can request the same file before the UI has cached the first result.
        // Share just a worker batch, keyed by file revision. Different files decode in parallel.
        internal BitmapSource DecodePortrait(string path, string key, int width = SquareDecodeWidth, bool cropTop = false)
        {
            Lazy<BitmapSource> decode;
            lock (portraitDecodes)
            {
                decode = portraitDecodes.Get(key);
                if (decode == null)
                {
                    decode = new Lazy<BitmapSource>(() =>
                    {
                        var cover = ArtLoader.Decode(path, width, cropTop);
                        // UniformToFill scales landscape covers by their short edge.
                        return width < SquareDecodeWidth && cover != null && cover.PixelWidth > cover.PixelHeight
                            ? ArtLoader.Decode(path, SquareDecodeWidth) : cover;
                    });
                    portraitDecodes.Add(key, decode);
                }
            }

            var picture = decode.Value;
            if (picture == null)
            {
                lock (portraitDecodes)
                {
                    if (portraitDecodes.Get(key) == decode) portraitDecodes.Remove(key);
                }
            }
            return picture;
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
            public ContentPresenter NativeCover { get; set; }
            public string CoverPath { get; set; }
            public bool Started { get; set; }
            public bool Ready { get; set; }
            public bool Visible { get; set; }
        }
    }
}
