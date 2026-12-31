using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Nagi.Core
{
    // Realized controls hold their image through WPF. Recycled rows keep only the key and read again on rebind.
    internal sealed class BoundPictures
    {
        private readonly PictureCache<ImageSource> cache;
        private readonly Dictionary<string, HashSet<Action>> loading = new Dictionary<string, HashSet<Action>>();
        private readonly Func<string, Task<BitmapSource>> decode;

        internal BoundPictures(int capacity, Func<string, Task<BitmapSource>> decode)
        {
            cache = new PictureCache<ImageSource>(capacity, StringComparer.Ordinal);
            this.decode = decode;
        }

        internal ImageSource Read(string key, Action changed)
        {
            if (string.IsNullOrEmpty(key)) return null;
            var picture = cache.Get(key);
            if (picture != null) return picture;
            if (loading.TryGetValue(key, out var waiting))
            {
                waiting.Add(changed);
                return null;
            }

            waiting = new HashSet<Action> { changed };
            loading.Add(key, waiting);
            var dispatcher = Dispatcher.CurrentDispatcher;
            decode(key).ContinueWith(task =>
            {
                if (task.IsFaulted) NagiLog.Error("Picture load failed", task.Exception);
                var result = task.Status == TaskStatus.RanToCompletion ? task.Result : null;
                dispatcher.BeginInvoke(new Action(() =>
                {
                    loading.Remove(key);
                    if (result == null) return;
                    cache.Add(key, result);
                    foreach (var notify in waiting) notify();
                }), DispatcherPriority.Background);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return null;
        }
    }
}
