// Ported on purpose from Selene's SeleneCore\src\AchievementsData.cs (the add-on set up without its desktop page) and
// SeleneCore\SelenePaths.cs (Steam desktop's most recent user), https://github.com/mattxslv/Selene, MIT License,
// Copyright (c) 2026 Matthew Silva. See NOTICE.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;
using Playnite.SDK;

namespace Nagi.Core
{
    public enum TrophyPass { Missing, Full, Recent }

    // What the next check does, from Nagi's note of the last one.
    public sealed class TrophySetupPlan
    {
        public TrophyPass Pass { get; set; }

        // A check cut short goes on with the games it had not got to.
        public bool Resuming { get; set; }
        public HashSet<Guid> Checked { get; } = new HashSet<Guid>();

        // Every game of the whole check, counted across a cut; 0 until the add-on says.
        public int Total { get; set; }

        // The add-on's first-time page is marked done before every pass but Recent.
        public bool MarksSetupDone => Pass != TrophyPass.Recent;
    }

    // Nagi's note of the add-on's check, trophy-setup.txt: "started", "total N", a checked game's id a line, then
    // "done <version>[ steam]" once it ended ("steam": the add-on had a Steam account for that check).
    public static class TrophySetupNote
    {
        private const string Done = "done";
        private const string SteamTag = " steam";

        // steamFilled: Nagi gave the add-on its Steam account just now; steamSet: it has one.
        public static TrophySetupPlan Plan(IReadOnlyList<string> lines, string version, bool steamFilled, bool steamSet)
        {
            var head = lines.Count > 0 ? lines[0].Trim() : "";
            var plan = new TrophySetupPlan { Pass = TrophyPass.Missing };
            if (steamFilled)
            {
                plan.Pass = TrophyPass.Full;
                return plan;
            }

            if (head.StartsWith(Done))
            {
                var doneVersion = head.Substring(Done.Length).Replace(SteamTag, "").Trim();
                // A new version of the add-on can read games the old one could not: every game it holds nothing for again.
                if (doneVersion != version) return plan;
                // Its one full pass ran before it had a Steam account, so a Missing pass would skip every game.
                if (!head.EndsWith(SteamTag) && steamSet) plan.Pass = TrophyPass.Full;
                else plan.Pass = TrophyPass.Recent;
                return plan;
            }

            if (lines.Count == 0) return plan;
            foreach (var line in lines)
            {
                if (line.StartsWith("total ") && int.TryParse(line.Substring(6), out var total)) plan.Total = total;
                else if (Guid.TryParse(line.Trim(), out var id)) plan.Checked.Add(id);
            }

            plan.Resuming = plan.Checked.Count > 0;
            return plan;
        }

        public static string Finished(string version, bool steamSet) => Done + " " + version + (steamSet ? SteamTag : "");
    }

    public static class SteamDesktopUsers
    {
        // loginusers.vdf's most recent user, else its first; null without one.
        public static string MostRecent(string vdf)
        {
            string found = null;
            foreach (Match user in Regex.Matches(vdf ?? "", "\"(\\d{17})\"\\s*\\{(.*?)\\}", RegexOptions.Singleline))
            {
                if (found == null) found = user.Groups[1].Value;
                if (!Regex.IsMatch(user.Groups[2].Value, "\"MostRecent\"\\s*\"1\"")) continue;
                return user.Groups[1].Value;
            }

            return found;
        }

        public static string FromSteamDesktop()
        {
            try
            {
                var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
                var file = steam == null ? null : Path.Combine(steam.Replace('/', '\\'), "config", "loginusers.vdf");
                return file != null && File.Exists(file) ? MostRecent(File.ReadAllText(file)) : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException)
            {
                NagiLog.Info("Trophies: Steam desktop's users could not be read (" + e.GetType().Name + ")");
                return null;
            }
        }
    }

    // Playnite Achievements checks nothing until its first-time page, a desktop-mode page, is gone through. From the couch
    // it never is, so Nagi marks it done, gives the add-on a Steam account, and has it check the player's games quietly
    // through its own (private) refresh entry. Every step is reflective and guarded: a missing member stops the setup.
    public sealed class TrophySetup
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly Regex GamesOf = new Regex(@"(\d+)\s*/\s*(\d+)");

        private readonly IPlayniteAPI api;
        private readonly TrophyStore store;
        private readonly string notePath;
        private readonly Func<bool> mayRun;
        private readonly Func<string> nagiSteamId;
        private readonly Dispatcher dispatcher;
        private readonly object gate = new object();
        private readonly DispatcherTimer progressTimer;
        private DispatcherTimer startTimer;
        private object runtime;
        private TrophySetupPlan plan;
        private Guid? onGame;
        private int resumeFrom;
        private bool tracking;

        // mayRun: Nagi in front with no game running. nagiSteamId: the Steam account signed in to Nagi, else null.
        public TrophySetup(IPlayniteAPI api, TrophyStore store, string notePath, Func<bool> mayRun, Func<string> nagiSteamId, Dispatcher dispatcher)
        {
            this.api = api;
            this.store = store;
            this.notePath = notePath;
            this.mayRun = mayRun;
            this.nagiSteamId = nagiSteamId;
            this.dispatcher = dispatcher;
            progressTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(1) };
            progressTimer.Tick += (s, e) => ShowProgress();
        }

        // 20 s after start, and only while Nagi is in front with no game running: the add-on reads and decodes games inside
        // Playnite's own process, no help to a game starting. Asked again every 2 minutes.
        public void StartLater()
        {
            if (store.Availability != TrophyAvailability.Ready) return;
            startTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(20) };
            startTimer.Tick += (s, e) =>
            {
                if (!mayRun())
                {
                    startTimer.Interval = TimeSpan.FromMinutes(2);
                    return;
                }

                startTimer.Stop();
                Run();
            };
            startTimer.Start();
        }

        // The add-on builds its recent-game list synchronously before its first await.
        // Setup and resume still start on the dispatcher with their progress listener attached.
        internal static Task StartRefresh(TrophyPass pass, Func<Task> execute) =>
            pass == TrophyPass.Recent ? Task.Run(execute) : execute();

        internal Func<TimeSpan> ButtonIdle { get; set; }

        internal static bool WaitForNavigation(TrophyPass pass, TimeSpan idle, int secondsWaited) =>
            pass == TrophyPass.Recent && idle < TimeSpan.FromSeconds(2) && secondsWaited < 60;

        private async void Run()
        {
            var plugin = store.Source?.Plugin;
            if (plugin == null) return;
            try
            {
                var version = AddonVersion(plugin);
                var settings = Value(plugin, "Settings");
                var persisted = Value(settings, "Persisted");
                var filled = GiveSteamAccount(persisted);
                if (filled) Save(plugin, settings);
                var lines = File.Exists(notePath) ? File.ReadAllLines(notePath) : new string[0];
                plan = TrophySetupNote.Plan(lines, version, filled, SteamAccountSet(persisted));
                if (plan.MarksSetupDone) MarkSetupDone(plugin, settings, persisted);

                // The add-on competes with cover loading even on a worker. Only its routine check can wait.
                var waited = 0;
                while (WaitForNavigation(plan.Pass, ButtonIdle?.Invoke() ?? TimeSpan.MaxValue, waited))
                {
                    await Task.Delay(1000);
                    waited++;
                }

                if (waited > 0 && !mayRun())
                {
                    startTimer.Interval = TimeSpan.FromMinutes(2);
                    startTimer.Start();
                    return;
                }

                runtime = Value(plugin, "RefreshRuntime");
                if (plan.Pass == TrophyPass.Recent && (bool)Value(runtime, "IsRebuilding"))
                {
                    NagiLog.Info("Trophies: Playnite Achievements is checking already");
                    return;
                }

                var assembly = plugin.GetType().Assembly;
                var request = Create(assembly, "PlayniteAchievements.Models.RefreshRequest");
                SetValue(request, "Mode", Enum.Parse(TypeIn(assembly, "PlayniteAchievements.Models.RefreshModeType"), plan.Pass.ToString()));
                if (plan.Resuming) SetValue(request, "GameIds", GamesLeft(persisted));

                var policy = Create(assembly, "PlayniteAchievements.Services.Refresh.RefreshExecutionPolicy");
                // ValidateAuthentication would ask to sign in, in a desktop window.
                SetValue(policy, "ValidateAuthentication", false);
                SetValue(policy, "UseProgressWindow", false);
                SetValue(policy, "SwallowExceptions", true);
                SetValue(policy, "ErrorLogMessage", "Nagi: checking games failed.");
                Delegate tracker = null;
                var progress = runtime.GetType().GetEvent("RebuildProgress") ?? throw new MissingMemberException("RebuildProgress");
                Action<bool> finished = ok => dispatcher.BeginInvoke(new Action(() => Finished(ok, version, persisted, progress, tracker)));
                SetValue(policy, "OnRefreshCompleted", finished);

                if (plan.Pass != TrophyPass.Recent)
                {
                    lock (gate)
                    {
                        resumeFrom = plan.Checked.Count;
                        onGame = null;
                        if (!plan.Resuming)
                        {
                            plan.Total = 0;
                            File.WriteAllText(notePath, "started" + Environment.NewLine);
                        }

                        tracking = true;
                    }

                    // Listening before it starts: its first reports come at once.
                    tracker = Delegate.CreateDelegate(progress.EventHandlerType, this, typeof(TrophySetup).GetMethod(nameof(OnProgress), Any));
                    progress.AddEventHandler(runtime, tracker);
                }

                var entry = Value(plugin, "RefreshEntryPoint");
                var execute = entry.GetType().GetMethod("ExecuteAsync", Any, null, new[] { request.GetType(), policy.GetType() }, null)
                    ?? throw new MissingMemberException("ExecuteAsync");
                progressTimer.Start();
                NagiLog.Info(plan.Pass == TrophyPass.Recent ? "Trophies: checking the games played last"
                    : plan.Resuming ? $"Trophies: going on with the check cut short, {resumeFrom} games done before"
                    : plan.Pass == TrophyPass.Full ? "Trophies: checking every game in full"
                    : "Trophies: Playnite Achievements set up, checking every game");
                await StartRefresh(plan.Pass, () => execute.Invoke(entry, new[] { request, policy }) as Task ?? Task.CompletedTask);
            }
            catch (Exception e)
            {
                progressTimer.Stop();
                var missing = (e as MissingMemberException ?? e.InnerException as MissingMemberException)?.Message;
                if (missing != null) NagiLog.Info("Trophies: this Playnite Achievements has no " + missing);
                else NagiLog.Error("Trophies: setting Playnite Achievements up failed", e.InnerException ?? e);
                lock (gate) tracking = false;
            }
        }

        private void Finished(bool ok, string version, object persisted, EventInfo progress, Delegate tracker)
        {
            if (tracker != null)
            {
                try
                {
                    progress.RemoveEventHandler(runtime, tracker);
                }
                catch (Exception e) when (e is TargetInvocationException || e is InvalidOperationException)
                {
                    NagiLog.Info("Trophies: the check's progress could not be let go (" + e.GetType().Name + ")");
                }
            }

            lock (gate) tracking = false;
            progressTimer.Stop();
            store.ShowChecking(null);
            NagiLog.Info("Trophies: " + (plan.Pass == TrophyPass.Recent ? "games played last" : "every game") + " checked, " + (ok ? "done" : "with errors"));
            if (plan.Pass != TrophyPass.Recent)
            {
                try
                {
                    File.WriteAllText(notePath, TrophySetupNote.Finished(version, SteamAccountSet(persisted)));
                }
                catch (IOException e)
                {
                    NagiLog.Error("Trophies: the setup note could not be written", e);
                }
            }

            store.Refresh();
        }

        // Each of the add-on's progress reports, from its threads: the game before the one it is on now is done.
        private void OnProgress(object sender, object report)
        {
            try
            {
                var id = Value(report, "CurrentGameId") as Guid?;
                lock (gate)
                {
                    if (!tracking) return;
                    if (plan.Total == 0)
                    {
                        var games = GamesOf.Match(Value(report, "Message") as string ?? "");
                        if (games.Success)
                        {
                            plan.Total = resumeFrom + int.Parse(games.Groups[2].Value);
                            File.AppendAllText(notePath, "total " + plan.Total + Environment.NewLine);
                        }
                    }

                    if (id == null) return;
                    if (onGame.HasValue && onGame.Value != id.Value && plan.Checked.Add(onGame.Value))
                        File.AppendAllText(notePath, onGame.Value + Environment.NewLine);
                    onGame = id;
                }
            }
            catch (Exception e) when (e is IOException || e is MissingMemberException || e is TargetInvocationException)
            {
                NagiLog.Info("Trophies: a progress report was not noted (" + e.GetType().Name + ")");
            }
        }

        // The add-on's line reads "… 12/384: <game>"; its steps are finer units.
        private void ShowProgress()
        {
            try
            {
                if (runtime == null || !(bool)Value(runtime, "IsRebuilding")) return;
                var report = runtime.GetType().GetMethod("GetLastRebuildProgress", Type.EmptyTypes)?.Invoke(runtime, null);
                if (report == null) return;
                var step = (int)Value(report, "CurrentStep");
                var steps = (int)Value(report, "TotalSteps");
                var share = steps > 0 ? Math.Min(1.0, (double)step / steps) : 0;
                var games = GamesOf.Match(Value(report, "Message") as string ?? "");
                var done = games.Success ? int.Parse(games.Groups[1].Value) : 0;
                var total = games.Success ? int.Parse(games.Groups[2].Value) : 0;
                lock (gate)
                {
                    if (tracking && plan.Total > 0 && games.Success)
                    {
                        done += resumeFrom;
                        total = plan.Total;
                        share = (double)done / total;
                    }
                }

                store.ShowChecking(new TrophyChecking(done, total, share));
            }
            catch (Exception e) when (e is MissingMemberException || e is TargetInvocationException || e is InvalidCastException)
            {
                progressTimer.Stop();
                NagiLog.Info("Trophies: the check's progress could not be read (" + e.GetType().Name + ")");
            }
        }

        private List<Guid> GamesLeft(object persisted)
        {
            var hiddenToo = persisted.GetType().GetProperty("IncludeHiddenGamesInBulkScans");
            var withHidden = hiddenToo == null || (bool)hiddenToo.GetValue(persisted, null);
            return api.Database.Games.Where(g => (withHidden || !g.Hidden) && !plan.Checked.Contains(g.Id)).Select(g => g.Id).ToList();
        }

        // Its theme question too: left unanswered, it held the add-on's updates.
        private static void MarkSetupDone(object plugin, object settings, object persisted)
        {
            var done = persisted.GetType().GetProperty("FirstTimeSetupCompleted") ?? throw new MissingMemberException("FirstTimeSetupCompleted");
            var seen = persisted.GetType().GetProperty("SeenThemeMigration");
            if ((bool)done.GetValue(persisted, null) && (seen == null || (bool)seen.GetValue(persisted, null))) return;
            done.SetValue(persisted, true, null);
            seen?.SetValue(persisted, true, null);
            Save(plugin, settings);
            NagiLog.Info("Trophies: Playnite Achievements' first-time page marked done");
        }

        private static object SteamSettings(object persisted) =>
            Value(persisted, "ProviderSettings") is IDictionary providers && providers.Contains("Steam") ? providers["Steam"] : null;

        private static bool SteamAccountSet(object persisted)
        {
            var steam = SteamSettings(persisted);
            if (steam == null) return false;
            var property = steam.GetType().GetProperty("SteamUserId");
            if (property != null) return !string.IsNullOrEmpty(property.GetValue(steam, null) as string);
            var token = steam.GetType().GetMethod("GetValue", new[] { typeof(string) })?.Invoke(steam, new object[] { "SteamUserId" });
            return token != null && !string.IsNullOrEmpty(token.ToString());
        }

        // The add-on reads public Steam profiles by this id; left empty, it never gets a Steam game's trophies.
        private bool GiveSteamAccount(object persisted)
        {
            var steam = SteamSettings(persisted);
            if (steam == null || SteamAccountSet(persisted)) return false;
            var steamId = nagiSteamId() ?? SteamDesktopUsers.FromSteamDesktop();
            if (string.IsNullOrEmpty(steamId)) return false;
            var property = steam.GetType().GetProperty("SteamUserId");
            if (property != null) property.SetValue(steam, steamId, null);
            else if (steam.GetType().Name == "JObject")
            {
                var value = steam.GetType().Assembly.GetType("Newtonsoft.Json.Linq.JValue");
                steam.GetType().GetProperty("Item", new[] { typeof(string) }).SetValue(steam, Activator.CreateInstance(value, (object)steamId), new object[] { "SteamUserId" });
            }
            else return false;

            NagiLog.Info("Trophies: Steam account given to Playnite Achievements");
            return true;
        }

        private static void Save(object plugin, object settings) =>
            typeof(Playnite.SDK.Plugins.Plugin).GetMethod("SavePluginSettings").MakeGenericMethod(settings.GetType()).Invoke(plugin, new[] { settings });

        private static string AddonVersion(object plugin)
        {
            try
            {
                var yaml = Path.Combine(Path.GetDirectoryName(plugin.GetType().Assembly.Location), "extension.yaml");
                return File.ReadAllLines(yaml).Where(l => l.StartsWith("Version:")).Select(l => l.Substring(8).Trim()).FirstOrDefault() ?? "";
            }
            catch (IOException)
            {
                return "";
            }
        }

        private static object Value(object target, string name)
        {
            var property = target?.GetType().GetProperty(name, Any) ?? throw new MissingMemberException(name);
            return property.GetValue(target, null);
        }

        private static void SetValue(object target, string name, object value)
        {
            var property = target.GetType().GetProperty(name, Any) ?? throw new MissingMemberException(name);
            property.SetValue(target, value, null);
        }

        private static Type TypeIn(Assembly assembly, string name) => assembly.GetType(name) ?? throw new MissingMemberException(name.Substring(name.LastIndexOf('.') + 1));

        private static object Create(Assembly assembly, string name) => Activator.CreateInstance(TypeIn(assembly, name));
    }
}
