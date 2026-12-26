using System;
using System.Threading.Tasks;
using System.Windows.Media;

namespace Nagi.Core
{
    // Owned by the running game on the UI dispatcher. Closing the panel ends only the visit.
    internal sealed class GuideAchievements : IDisposable
    {
        private readonly Guid game;
        private readonly string profile;
        private readonly Func<Guid, Task<TrophySet>> read;
        private readonly Func<DateTime> now;
        private readonly Func<string, ImageSource> decode;
        private GuideGoals goals;
        private DateTime next;
        private Task pending;
        private bool disposed;

        public TrophySet Set { get; private set; }
        public Trophy Goal { get; private set; }
        public ImageSource Icon { get; private set; }
        public int Revision { get; private set; }

        public GuideAchievements(Guid game, string profile, Func<Guid, Task<TrophySet>> read,
            Func<DateTime> now = null, Func<string, ImageSource> decode = null)
        {
            this.game = game;
            this.profile = profile;
            this.read = read;
            this.now = now ?? (() => DateTime.UtcNow);
            this.decode = decode ?? (path => ArtLoader.Decode(path, 96));
        }

        public bool Matches(Guid id, string path) => !disposed && game == id && profile == path;

        public Task Refresh()
        {
            if (disposed) return Task.CompletedTask;
            if (pending != null && !pending.IsCompleted) return pending;
            if (now() < next) return Task.CompletedTask;
            return pending = Load();
        }

        private async Task Load()
        {
            try
            {
                var saved = goals ?? await Task.Run(() => new GuideGoals(profile, game));
                if (disposed) return;
                var data = await read(game);
                if (disposed) return;
                goals = saved;
                Set = data?.GameId == game && data.Total > 0 ? data : null;
                await UpdateGoal();
            }
            catch (Exception e) { NagiLog.Error("Guide achievements", e); }
            finally { next = now().AddSeconds(Set == null ? 2 : 10); }
        }

        public bool Toggle(Trophy item)
        {
            if (disposed || goals == null || !goals.Toggle(Set, item)) return false;
            _ = UpdateGoal();
            return true;
        }

        private async Task UpdateGoal()
        {
            var tracked = goals.Current(Set);
            if (tracked?.Icon != Goal?.Icon) Icon = null;
            Goal = tracked;
            Revision++;
            if (Icon != null || string.IsNullOrEmpty(tracked?.Icon)) return;
            try
            {
                var picture = await Task.Run(() => decode(tracked.Icon));
                if (disposed || Goal != tracked) return;
                Icon = picture;
                Revision++;
            }
            catch (Exception e) { NagiLog.Error("Guide achievement icon", e); }
        }

        public void Dispose()
        {
            disposed = true;
            Set = null;
            Goal = null;
            Icon = null;
        }
    }
}
