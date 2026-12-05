using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    // Trophy icons, decoded off the UI thread and kept while Playnite runs; shared by the Trophies and Timeline tabs.
    public sealed class TrophyPictures
    {
        private const int DecodeWidth = 128;

        private readonly Dictionary<string, ImageSource> pictures = new Dictionary<string, ImageSource>();
        private readonly Func<string, ImageSource> decode;

        public TrophyPictures(Func<string, ImageSource> decode = null)
        {
            this.decode = decode ?? (path => ArtLoader.Decode(path, DecodeWidth));
        }

        public void Load(IList<TrophyRow> rows, Dispatcher dispatcher)
        {
            foreach (var item in rows) item.Icon = item.Trophy.Icon != null && pictures.TryGetValue(item.Trophy.Icon, out var known) ? known : null;
            var paths = rows.Where(r => r.Icon == null && r.Trophy.Icon != null && !pictures.ContainsKey(r.Trophy.Icon)).Select(r => r.Trophy.Icon).Distinct().ToList();
            if (paths.Count == 0 || dispatcher == null) return;
            Task.Run(() =>
            {
                foreach (var path in paths)
                {
                    var picture = decode(path);
                    dispatcher.BeginInvoke(new Action(() =>
                    {
                        pictures[path] = picture;
                        foreach (var item in rows.Where(r => r.Trophy.Icon == path)) item.Icon = picture;
                    }));
                }
            }).ContinueWith(t => NagiLog.Error("Trophies: icons failed", t.Exception), TaskContinuationOptions.OnlyOnFaulted);
        }
    }
}
