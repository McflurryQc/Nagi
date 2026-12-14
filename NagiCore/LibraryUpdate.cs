using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Input;

namespace Nagi.Core
{
    internal sealed class LibraryUpdate
    {
        private readonly Func<Task> run;
        private readonly Func<bool> busy;
        private readonly ICommand command;
        private bool starting;
        private bool stateReadFailed;

        private LibraryUpdate(Func<Task> run, Func<bool> busy, ICommand command)
        {
            this.run = run;
            this.busy = busy;
            this.command = command;
        }

        public bool Updating
        {
            get
            {
                if (starting) return true;
                try { return busy != null ? busy() : command != null && !command.CanExecute(null); }
                catch (Exception error)
                {
                    if (!stateReadFailed) NagiLog.Error("Quick menu: cannot read library update state", error);
                    stateReadFailed = true;
                    return false;
                }
            }
        }

        public string Detail => Updating ? Words.Say("NagiCoreTextUpdating") : Words.Say("NagiCoreTextFindNewAndRemovedGames");

        public async Task Start()
        {
            try
            {
                if (Updating || command != null && !command.CanExecute(null)) return;
                starting = true;
                try { await run(); }
                finally { starting = false; }
            }
            catch (Exception e) { NagiLog.Error("Quick menu: library update failed", e); }
        }

        public static LibraryUpdate Find(object main)
        {
            var type = main.GetType();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            PropertyInfo state = null;
            LibraryUpdate Found(string member, Func<Task> run, ICommand command = null)
            {
                NagiLog.Info($"Quick menu: {type.Name}.{member}, update state: {state?.Name ?? (command != null ? "CanExecute" : "returned task")}");
                Func<bool> busy = null;
                if (state != null) busy = () => (bool)state.GetValue(main);
                return new LibraryUpdate(run, busy, command);
            }

            try
            {
                state = new[] { "ProgressActive", "DatabaseUpdateRunning", "IsUpdatingLibrary" }
                    .Select(n => type.GetProperty(n, flags)).FirstOrDefault(p => p?.PropertyType == typeof(bool) && p.CanRead);
                foreach (var name in new[] { "UpdateGamesCommand", "UpdateLibraryCommand", "UpdateAllLibrariesCommand" })
                {
                    if (type.GetProperty(name, flags)?.GetValue(main) is ICommand command)
                        return Found(name, () => { command.Execute(null); return Task.CompletedTask; }, command);
                }

                var method = type.GetMethod("UpdateLibrary", flags, null, new[] { typeof(bool), typeof(bool), typeof(bool) }, null);
                var settings = method == null ? null : type.GetProperty("AppSettings")?.GetValue(main);
                var metadata = settings?.GetType().GetProperty("DownloadMetadataOnImport");
                if (method != null && metadata?.PropertyType == typeof(bool))
                    return Found(method.Name, () => method.Invoke(main, new[] { metadata.GetValue(settings), true, true }) as Task ?? Task.CompletedTask);

                foreach (var name in new[] { "UpdateAllLibraries", "UpdateLibrary", "UpdateGames" })
                {
                    var update = type.GetMethod(name, flags, null, Type.EmptyTypes, null);
                    if (update != null) return Found(name, () => update.Invoke(main, null) as Task ?? Task.CompletedTask);
                }
            }
            catch (Exception e)
            {
                NagiLog.Error("Quick menu: library update lookup failed, hiding Update library", e);
                return null;
            }
            NagiLog.Info("Quick menu: no library update action on " + type.FullName + ", hiding Update library");
            return null;
        }
    }
}
