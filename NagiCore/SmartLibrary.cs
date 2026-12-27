using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed class SmartSnapshot
    {
        internal readonly Dictionary<Guid, SmartGame> Games = new Dictionary<Guid, SmartGame>();
        internal readonly Dictionary<Guid, string> Statuses = new Dictionary<Guid, string>();
        internal readonly Dictionary<Guid, string> Features = new Dictionary<Guid, string>();
        internal DateTime Today;
        internal bool HasStories, HasAchievements;

        internal bool Mapped(SmartRule rule)
        {
            if (!rule.NeedsMapping) return true;
            var source = rule.Field == SmartField.Feature ? Features : Statuses;
            return rule.Mapping.Count > 0 && rule.Mapping.All(source.ContainsKey);
        }

        internal List<Guid> Evaluate(SmartDefinition definition)
        {
            var d = definition.Copy();
            foreach (var rule in d.Rules.Where(r => !Mapped(r))) rule.Mapping.Clear();
            return d.Evaluate(Games.Values, Today);
        }
    }

    internal sealed class SmartLibrary : IDisposable
    {
        private readonly IPlayniteAPI api;
        private readonly ProfileKeeper profiles;
        private readonly TrophyStore trophies;
        private readonly InputRouter input;
        private readonly DispatcherTimer timer;
        private readonly Action<bool> publish;
        private CancellationTokenSource pending;
        private DateTime checkedAt;
        private DateTime due = DateTime.MaxValue;
        private bool disposed, browsing, running, readExtras;
        private HltbReader times;
        private DateTime trophyRead;
        internal SmartSnapshot Snapshot { get; private set; }

        internal SmartLibrary(IPlayniteAPI api, ProfileKeeper profiles, TrophyStore trophies, InputRouter input,
            Dispatcher dispatcher, Action<bool> publish)
        {
            this.api = api;
            this.profiles = profiles;
            this.trophies = trophies;
            this.input = input;
            this.publish = publish;
            timer = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, Tick, dispatcher);
            profiles.SignedInChanged += SwitchProfile;
            api.Database.Games.ItemUpdated += Changed;
            api.Database.Games.ItemCollectionChanged += Changed;
            api.Database.CompletionStatuses.ItemCollectionChanged += Changed;
            api.Database.Features.ItemCollectionChanged += Changed;
            api.Database.Features.ItemUpdated += Changed;
            api.Database.CompletionStatuses.ItemUpdated += Changed;
            trophies.Changed += TrophyChanged;
            SwitchProfile();
        }

        private void SwitchProfile()
        {
            pending?.Cancel();
            Snapshot = null;
            times = null;
            browsing = false;
            checkedAt = DateTime.MinValue;
            Request(true);
        }

        private void Changed(object sender, EventArgs e) => Request(false);

        private void TrophyChanged()
        {
            if (trophies.ReadAt == trophyRead || trophies.Reading) return;
            trophyRead = trophies.ReadAt;
            Request(false);
        }

        internal void Browse(bool active)
        {
            browsing = active;
            if (active) Request(true);
        }

        internal void Request(bool extras)
        {
            if (!timer.Dispatcher.CheckAccess())
            {
                timer.Dispatcher.BeginInvoke(new Action(() => Request(extras)));
                return;
            }
            if (disposed) return;
            readExtras |= extras;
            if (due == DateTime.MaxValue) due = DateTime.Now.AddMilliseconds(150);
        }

        internal static bool Expired(DateTime now, DateTime last) =>
            now.Date != last.Date || now < last || now - last >= TimeSpan.FromMinutes(15);

        internal static bool CanPublish(PersonalGames expected, PersonalGames current, DateTime captured,
            DateTime today, bool newerRequest, CancellationToken token) =>
            !token.IsCancellationRequested && current == expected && captured.Date == today.Date && !newerRequest;

        private async void Tick(object sender, EventArgs args)
        {
            if (disposed || running || input.ButtonIdle.TotalMilliseconds < 300) return;
            var data = profiles.SignedIn?.Personal;
            var now = DateTime.Now;
            if (data == null || now < due && !Expired(now, checkedAt)) return;
            due = DateTime.MaxValue;
            var lists = data.Lists.Where(c => c.Definition != null).ToList();
            if (!browsing && lists.Count == 0) { checkedAt = now; return; }
            var reload = readExtras || Expired(now, checkedAt);
            if (reload) checkedAt = now;
            readExtras = false;
            running = true;
            pending?.Dispose();
            pending = new CancellationTokenSource();
            var token = pending.Token;
            try
            {
                var snapshot = new SmartSnapshot { Today = now.Date };
                foreach (var s in api.Database.CompletionStatuses) snapshot.Statuses[s.Id] = s.Name;
                foreach (var f in api.Database.Features) snapshot.Features[f.Id] = f.Name;
                foreach (var game in api.Database.Games)
                {
                    if (game.Hidden) continue;
                    var item = new SmartGame(game);
                    if (!snapshot.Statuses.ContainsKey(item.Status)) item.Status = Guid.Empty;
                    snapshot.Games[item.Id] = item;
                }
                var definitions = lists.Select(c => c.Definition.Copy()).ToList();
                bool Need(SmartField field) => browsing || definitions.Any(d => d.Rules.Any(r => r.Field == field));
                bool story = Need(SmartField.Story) || definitions.Any(d => d.Sort == SmartSort.Story);
                bool achievements = Need(SmartField.Achievements);
                if (achievements && reload) trophies.RefreshIfOld();
                var sets = achievements ? trophies.All : null;
                var reader = times;
                var results = await Task.Run(() =>
                {
                    if (story && (reload || reader == null))
                    {
                        try { reader = HltbReader.Find(api); }
                        catch (Exception e) { reader = null; NagiLog.Error("Smart collection story data", e); }
                    }
                    if (story && reader != null)
                    {
                        foreach (var g in snapshot.Games.Values)
                        {
                            token.ThrowIfCancellationRequested();
                            g.Seconds = reader.Read(g.Id)?.MainStory ?? 0;
                            snapshot.HasStories |= g.Seconds > 0;
                        }
                    }
                    if (sets != null)
                        foreach (var set in sets)
                            if (snapshot.Games.TryGetValue(set.GameId, out var g))
                            {
                                g.Total = set.Total;
                                g.Unlocked = set.Unlocked;
                                snapshot.HasAchievements |= g.Total > 0;
                            }
                    return definitions.Select(snapshot.Evaluate).ToList();
                }, token);
                while (!token.IsCancellationRequested && input.ButtonIdle.TotalMilliseconds < 300)
                    await Task.Delay(150, token);
                if (token.IsCancellationRequested || disposed) return;
                if (!CanPublish(data, profiles.SignedIn?.Personal, now, DateTime.Today, due != DateTime.MaxValue, token))
                {
                    Request(false);
                    return;
                }
                times = reader;
                Snapshot = snapshot;
                var changed = false;
                for (int i = 0; i < lists.Count; i++)
                {
                    changed |= !lists[i].Matches.SequenceEqual(results[i]);
                    lists[i].Matches = results[i];
                }
                publish(changed);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { NagiLog.Error("Smart collections refresh", e); }
            finally { running = false; }
        }

        public void Dispose()
        {
            disposed = true;
            pending?.Cancel();
            timer.Stop();
            profiles.SignedInChanged -= SwitchProfile;
            api.Database.Games.ItemUpdated -= Changed;
            api.Database.Games.ItemCollectionChanged -= Changed;
            api.Database.CompletionStatuses.ItemCollectionChanged -= Changed;
            api.Database.Features.ItemCollectionChanged -= Changed;
            api.Database.Features.ItemUpdated -= Changed;
            api.Database.CompletionStatuses.ItemUpdated -= Changed;
            trophies.Changed -= TrophyChanged;
        }
    }
}
