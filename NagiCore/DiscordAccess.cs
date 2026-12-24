using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Playnite.SDK;

namespace Nagi.Core
{
    internal enum DiscordAvailability { Missing, Disabled, NotLoaded, Incompatible, Ready }
    internal enum DiscordResult { Ok, Failed, Unknown }

    // Read only the public theme settings surface. The optional assembly is never referenced by Nagi.
    internal sealed class DiscordAccess
    {
        internal const string AddonId = "DiscordBridge";
        internal static readonly Guid PluginId = Guid.Parse("7f3c2a1e-5b7d-4c0e-9a2f-1d2e3f4a5b6c");
        private readonly ICommand run;
        private readonly System.Reflection.MethodInfo poll;
        internal readonly INotifyPropertyChanged Root;
        internal readonly DiscordAvailability Availability;

        internal static DiscordAccess Find(IAddons addons)
        {
            return new DiscordAccess(addons.Addons.Contains(AddonId, StringComparer.OrdinalIgnoreCase),
                addons.DisabledAddons.Contains(AddonId, StringComparer.OrdinalIgnoreCase),
                addons.Plugins.FirstOrDefault(p => p.Id == PluginId));
        }

        internal DiscordAccess(bool installed, bool disabled, object plugin)
        {
            if (disabled) Availability = DiscordAvailability.Disabled;
            else if (plugin == null) Availability = installed ? DiscordAvailability.NotLoaded : DiscordAvailability.Missing;
            else
            {
                Availability = DiscordAvailability.Incompatible;
                Root = Read(plugin, "Bridge") as INotifyPropertyChanged;
                if (Root == null) return;
                run = Read(Root, "Run") as ICommand;
                poll = Root.GetType().GetMethod("RefreshLightAsync", Type.EmptyTypes);
                var properties = TypeDescriptor.GetProperties(Root);
                const string required = "DataSource DesktopAccount WebAccount UsingDesktop LoggedIn AccountMismatch WebBlocked " +
                    "Busy Pending LastCommand LastResult Friends Dms Servers Channels Messages OpenGuildId OpenConversation " +
                    "ComposeText ComposeMode ComposeLimit HasComposeAttachments RecordingVoice CanType CanSend " +
                    "InVoice InVoiceElsewhere Muted Deafened Voice VoiceUsers HasIncomingCall Ringing CallsHere";
                if (run != null && required.Split(' ').All(key => properties[key] != null) && !properties["ComposeText"].IsReadOnly)
                    Availability = DiscordAvailability.Ready;
            }
        }

        internal void Configure(SettingRow row)
        {
            row.EnabledWhen = s => Ready || s.ShowDiscord;
            row.Explain = s =>
            {
                switch (Availability)
                {
                    case DiscordAvailability.Missing: return "NagiCoreTextDiscordMissing";
                    case DiscordAvailability.Disabled: return "NagiCoreTextDiscordDisabled";
                    case DiscordAvailability.NotLoaded: return "NagiCoreTextDiscordRestart";
                    case DiscordAvailability.Incompatible: return "NagiCoreTextDiscordUpdate";
                    default: return s.ShowFriendsSection ? "NagiCoreTextDiscordDescription" : "NagiCoreTextDiscordHidden";
                }
            };
        }

        internal static object Read(object source, string key)
        {
            if (source == null) return null;
            try { return TypeDescriptor.GetProperties(source)[key]?.GetValue(source); }
            catch (Exception) { return null; }
        }

        internal static string Text(object row, string key) => Read(row, key)?.ToString() ?? "";
        internal static bool Flag(object row, string key) => true.Equals(Read(row, key));
        internal string Text(string key) => Text(Root, key);
        internal bool Flag(string key) => Flag(Root, key);
        internal IEnumerable<object> Rows(string key) => (Read(Root, key) as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>();
        internal bool Ready => Availability == DiscordAvailability.Ready;
        internal string Account => Flag("UsingDesktop") ? Text("DesktopAccount") : Flag("LoggedIn") ? Text("WebAccount") : "";
        internal string Session => !Ready || !false.Equals(Read(Root, "AccountMismatch")) || !false.Equals(Read(Root, "WebBlocked"))
            || string.IsNullOrWhiteSpace(Account) || Text("DataSource") == "none" || Text("DataSource") == ""
            ? "" : Text("DataSource") + (Flag("UsingDesktop") ? "/desktop/" : "/web/") + Account;

        internal bool Busy => !false.Equals(Read(Root, "Busy")) || Text("Pending").Length != 0;

        // The bridge's own periodic check, run now. Without it the next one still comes, up to five seconds later in a game.
        internal void Poll()
        {
            try { if (Ready && !Busy) poll?.Invoke(Root, null); }
            catch (Exception) { }
        }

        internal bool Available(string command)
        {
            try { return Ready && !string.IsNullOrEmpty(command) && !Busy && run.CanExecute(command); }
            catch (Exception) { return false; }
        }

        internal bool CanCompose(string target, string restored = "")
        {
            return Session != "" && !string.IsNullOrEmpty(target) && !target.EndsWith("?") && target == Text("OpenConversation")
                && Flag("CanType") && Flag("CanSend") && Text("ComposeMode") == "None"
                && false.Equals(Read(Root, "HasComposeAttachments")) && false.Equals(Read(Root, "RecordingVoice"))
                && (Text("ComposeText") == "" || Text("ComposeText") == restored);
        }

        internal int Limit => Read(Root, "ComposeLimit") as int? ?? 0;

        internal async Task<DiscordResult> Execute(string command, string session, string target = "", string draft = null, string restored = "")
        {
            if (session == "" || Session != session || !Available(command)) return DiscordResult.Failed;
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            PropertyChangedEventHandler changed = (s, e) =>
            {
                if (e.PropertyName == "LastResult" && Text("LastCommand") == command)
                    done.TrySetResult(Text("LastResult") == "ok");
            };
            Root.PropertyChanged += changed;
            try
            {
                if (command == "msg.send")
                {
                    if (!CanCompose(target, restored) || string.IsNullOrWhiteSpace(draft) ||
                        draft.Count(c => !char.IsLowSurrogate(c)) > Limit) return DiscordResult.Failed;
                    TypeDescriptor.GetProperties(Root)["ComposeText"].SetValue(Root, draft);
                    if (Text("ComposeText") != draft || Session != session || !CanCompose(target, draft)) return DiscordResult.Failed;
                }
                run.Execute(command);
                if (await Task.WhenAny(done.Task, Task.Delay(20000)) != done.Task) return DiscordResult.Unknown;
                return await done.Task ? DiscordResult.Ok : DiscordResult.Failed;
            }
            catch (Exception) { return DiscordResult.Unknown; }
            finally { Root.PropertyChanged -= changed; }
        }
    }
}
