using System;
using System.IO;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    // Extra Metadata Loader's full trailer; its short silent clip is not a trailer.
    public static class GameTrailer
    {
        public const string FileName = "VideoTrailer.mp4";

        public static string PathFor(IPlayniteAPI api, Game game) =>
            api == null || game == null ? null : PathFor(api.Paths.ConfigurationPath, game.Id);

        public static string PathFor(string configurationPath, Guid gameId)
        {
            if (string.IsNullOrEmpty(configurationPath)) return null;
            try
            {
                var path = Path.Combine(configurationPath, "ExtraMetadata", "games", gameId.ToString(), FileName);
                return File.Exists(path) ? path : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                return null;
            }
        }
    }
}
