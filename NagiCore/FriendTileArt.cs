using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Media;

namespace Nagi.Core
{
    public sealed class FriendTileArt
    {
        private readonly Func<uint, Task<ImageSource>> background;
        private readonly Func<uint, Task<ImageSource>> header;
        private readonly Dictionary<uint, Task<ImageSource>> pictures = new Dictionary<uint, Task<ImageSource>>();

        public FriendTileArt(Func<uint, Task<ImageSource>> background, Func<uint, Task<ImageSource>> header)
        {
            this.background = background;
            this.header = header;
        }

        // Called on the UI thread. Rebuilt tiles share pending loads and receive completed pictures synchronously.
        public async Task<ImageSource> Get(uint appId)
        {
            if (pictures.TryGetValue(appId, out var cached)) return await cached;
            var loading = Load(appId);
            pictures.Add(appId, loading);
            try
            {
                return await loading;
            }
            finally
            {
                if (loading.Status != TaskStatus.RanToCompletion || loading.Result == null) pictures.Remove(appId);
            }
        }

        private async Task<ImageSource> Load(uint appId) => await background(appId) ?? await header(appId);
    }
}
