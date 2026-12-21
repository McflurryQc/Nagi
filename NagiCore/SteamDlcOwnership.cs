using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Nagi.Core
{
    internal sealed class SteamDlcOwnership
    {
        private readonly object gate = new object();
        private readonly SemaphoreSlim slots = new SemaphoreSlim(4);
        private readonly Func<ulong> account;
        private readonly Func<bool> connected;
        private readonly Func<int, Task<bool?>> fetch;
        private readonly DlcCache<bool> answers;
        private readonly Dictionary<int, Task<bool?>> pending = new Dictionary<int, Task<bool?>>();
        private int revision;

        public SteamDlcOwnership(SteamConnection steam, string cachePath) : this(() => steam.Login?.SteamId ?? 0,
            () => steam.ActiveAccountOnline,
            async appId => Read(await steam.CallAsync("Store.GetUserGameInterestState#1",
                new SteamProtoWriter().Int(1, appId).Int(2, appId).ToArray(), 5000).ConfigureAwait(false)), cachePath: cachePath)
        {
        }

        internal SteamDlcOwnership(Func<ulong> account, Func<bool> connected, Func<int, Task<bool?>> fetch, Func<DateTime> now = null,
            string cachePath = null)
        {
            this.account = account;
            this.connected = connected;
            this.fetch = fetch;
            answers = new DlcCache<bool>(cachePath, now);
        }

        public int Revision => Volatile.Read(ref revision);

        public bool? Kept(int appId, out bool fresh) => Kept(account(), appId, out fresh);

        private bool? Kept(ulong owner, int appId, out bool fresh)
        {
            fresh = false;
            return owner != 0 && answers.TryGet(Key(owner, appId), out var owned, out fresh) ? owned : (bool?)null;
        }

        public Task<bool?> Check(int appId)
        {
            lock (gate)
            {
                var owner = account();
                var kept = Kept(owner, appId, out var fresh);
                if (fresh || owner == 0 || !connected()) return Task.FromResult(kept);
                if (pending.TryGetValue(appId, out var task)) return task;
                task = Fetch(owner, appId, kept, revision);
                if (!task.IsCompleted) pending.Add(appId, task);
                return task;
            }
        }

        private async Task<bool?> Fetch(ulong owner, int appId, bool? kept, int startedAt)
        {
            await slots.WaitAsync().ConfigureAwait(false);
            try
            {
                if (startedAt != Revision || owner != account()) return null;
                if (!connected()) return kept;
                var owned = await fetch(appId).ConfigureAwait(false);
                Task save = Task.CompletedTask;
                lock (gate)
                {
                    if (startedAt != revision || owner != account()) return null;
                    if (owned.HasValue) save = answers.Keep(Key(owner, appId), owned.Value);
                }

                await save.ConfigureAwait(false);
                return startedAt == Revision && owner == account() ? owned ?? kept : null;
            }
            finally
            {
                lock (gate)
                    if (startedAt == revision) pending.Remove(appId);
                slots.Release();
            }
        }

        public void Forget()
        {
            lock (gate)
            {
                revision++;
                pending.Clear();
            }
        }

        private static string Key(ulong owner, int appId) =>
            owner.ToString(CultureInfo.InvariantCulture) + ":" + appId.ToString(CultureInfo.InvariantCulture);

        internal static bool? Read(SteamPacket answer)
        {
            if (answer?.EResult != 1) return null;
            try
            {
                var state = SteamProto.Parse(answer.Body);
                // owned is field 1. The independent temporarily_owned field never counts as a purchase.
                return state.U64(1) == 1;
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }
    }
}
