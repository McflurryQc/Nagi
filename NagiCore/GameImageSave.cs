using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    internal sealed class GameImageSave
    {
        private readonly IPlayniteAPI api;
        private readonly SquareArt squares;

        internal GameImageSave(IPlayniteAPI api, SquareArt squares)
        {
            this.api = api;
            this.squares = squares;
        }

        internal string CurrentPath(Game game, GameImageKind kind)
        {
            if (kind == GameImageKind.Logo) return HomeGame.LogoPathFor(api, game);
            if (kind == GameImageKind.Square)
                return squares.FileFor(game.Id) ?? CurrentPath(game, GameImageKind.Cover);
            var id = ImageId(game, kind);
            return string.IsNullOrEmpty(id) || Uri.TryCreate(id, UriKind.Absolute, out var uri) && !uri.IsFile
                ? null : api.Database.GetFullFilePath(id);
        }

        internal async Task Apply(Guid gameId, IReadOnlyDictionary<GameImageKind, GameImageChoice> choices, GameImageSource source)
        {
            var folder = Path.Combine(Path.GetTempPath(), "Nagi-images-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var staged = new Dictionary<GameImageKind, string>();
                foreach (var choice in choices)
                {
                    var bytes = await source.Download(choice.Value, CancellationToken.None);
                    staged.Add(choice.Key, await Task.Run(() => Stage(folder, choice.Key, bytes)));
                }

                var game = api.Database.Games.Get(gameId);
                if (game == null) throw new InvalidOperationException("The selected game was removed.");
                Commit(game, staged);
            }
            finally
            {
                Cleanup(() => Directory.Delete(folder, true));
            }
        }

        private static string Stage(string folder, GameImageKind kind, byte[] bytes)
        {
            using (var stream = new MemoryStream(bytes))
            {
                var decoded = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                var frame = decoded.Frames.OrderByDescending(image => (long)image.PixelWidth * image.PixelHeight).First();
                if (kind == GameImageKind.Square && (frame.PixelWidth != frame.PixelHeight || frame.PixelWidth > SquareArt.MaxSide))
                    throw new IOException("SteamGridDB did not return a supported square cover.");
                if (IsPlayniteMedia(kind) && (decoded is PngBitmapDecoder || decoded is JpegBitmapDecoder))
                {
                    var file = Path.Combine(folder, kind + (decoded is PngBitmapDecoder ? ".png" : ".jpg"));
                    File.WriteAllBytes(file, bytes);
                    return file;
                }

                var png = Path.Combine(folder, kind + ".png");
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(frame));
                using (var target = File.Create(png)) encoder.Save(target);
                return png;
            }
        }

        private void Commit(Game game, IReadOnlyDictionary<GameImageKind, string> staged)
        {
            var saved = new Dictionary<GameImageKind, string>();
            var original = new Dictionary<GameImageKind, string>();
            var files = new List<ArtworkReplacement>();
            if (staged.TryGetValue(GameImageKind.Logo, out var logo))
                files.Add(new ArtworkReplacement(logo, HomeGame.LogoPathFor(api, game)));
            if (staged.TryGetValue(GameImageKind.Square, out var square))
                files.Add(new ArtworkReplacement(square, squares.ManualPath(game.Id)));
            try
            {
                foreach (var image in staged.Where(image => IsPlayniteMedia(image.Key)))
                {
                    original.Add(image.Key, ImageId(game, image.Key));
                    var id = api.Database.AddFile(image.Value, game.Id);
                    if (string.IsNullOrEmpty(id)) throw new IOException("Playnite did not store the image.");
                    saved.Add(image.Key, id);
                }

                foreach (var file in files) file.Write();

                foreach (var image in saved) SetId(game, image.Key, image.Value);
                api.Database.Games.Update(game);
            }
            catch
            {
                foreach (var image in original) SetId(game, image.Key, image.Value);
                foreach (var file in files) Cleanup(file.Restore);

                foreach (var id in saved.Values) Cleanup(() => api.Database.RemoveFile(id));
                throw;
            }
            finally
            {
                foreach (var file in files) Cleanup(file.RemovePending);
            }

            foreach (var file in files) Cleanup(file.RemoveBackup);
            if (square != null) squares.ManualChanged(game.Id);
            var oldIds = original.Values.Where(id => !string.IsNullOrWhiteSpace(id) &&
                id.Replace('\\', '/').StartsWith(game.Id + "/", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var id in oldIds)
            {
                Cleanup(() =>
                {
                    if (!api.Database.Games.Any(entry => SameFile(entry.CoverImage, id) ||
                        SameFile(entry.BackgroundImage, id) || SameFile(entry.Icon, id)))
                        api.Database.RemoveFile(id);
                });
            }
        }

        private sealed class ArtworkReplacement
        {
            private readonly string source;
            private readonly string path;
            private readonly string backup;
            private readonly string pending;
            private bool written;

            internal ArtworkReplacement(string source, string path)
            {
                this.source = source;
                this.path = path;
                var suffix = "." + Guid.NewGuid().ToString("N");
                backup = path + suffix + ".bak";
                pending = path + suffix + ".tmp";
            }

            internal void Write()
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.Copy(source, pending);
                if (File.Exists(path)) File.Replace(pending, path, backup);
                else File.Move(pending, path);
                written = true;
            }

            internal void Restore()
            {
                if (!written) return;
                if (File.Exists(backup)) File.Replace(backup, path, null);
                else File.Delete(path);
            }

            internal void RemovePending() => File.Delete(pending);
            internal void RemoveBackup() => File.Delete(backup);
        }

        private static bool IsPlayniteMedia(GameImageKind kind) => kind != GameImageKind.Logo && kind != GameImageKind.Square;

        private static bool SameFile(string left, string right) => string.Equals(left?.Replace('\\', '/'), right?.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);

        private static string ImageId(Game game, GameImageKind kind)
        {
            switch (kind)
            {
                case GameImageKind.Cover: return game.CoverImage;
                case GameImageKind.Background: return game.BackgroundImage;
                default: return game.Icon;
            }
        }

        private static void SetId(Game game, GameImageKind kind, string id)
        {
            switch (kind)
            {
                case GameImageKind.Cover: game.CoverImage = id; break;
                case GameImageKind.Background: game.BackgroundImage = id; break;
                case GameImageKind.Icon: game.Icon = id; break;
            }
        }

        private static void Cleanup(Action action)
        {
            try { action(); }
            catch (Exception e) { NagiLog.Info("Edit images cleanup: " + e.GetType().Name); }
        }
    }
}
