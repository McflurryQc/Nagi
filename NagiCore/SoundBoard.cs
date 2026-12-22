using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    public enum InterfaceSound { None, Move, Select, Back, Panel, Startup }

    // What a press did, beyond its button.
    [Flags]
    public enum PressFacts
    {
        None = 0,
        OpenedDetails = 1,
        ClosedQuickMenu = 2,
        BackGoesNowhere = 4,
        SteppedWithin = 8,
        Typed = 16,
        OpenedGameMenu = 32,
    }

    public static class PressSounds
    {
        // A held direction ticks no faster than this, however fast it repeats.
        public const double RepeatTickMs = 100;

        // A press that opens a game's details or Game settings sounds like entering a page, whichever button opened it,
        // so X sounds like A on the game page's settings button. The Quick menu closes
        // with the panel sound it opens with. Stepping between a list and its rows, or typing a key on an on-screen keyboard,
        // is a move, and B with nowhere to go is silent.
        public static InterfaceSound For(NagiInput input, bool quickMenuOpen, bool enabled = true, PressFacts facts = PressFacts.None)
        {
            if (!enabled || input.Kind == InputKind.Release) return InterfaceSound.None;
            var back = input.Action == NagiAction.Back;
            if (facts.HasFlag(PressFacts.ClosedQuickMenu) && (back || input.Action == NagiAction.QuickMenu)) return InterfaceSound.Panel;
            if (back && facts.HasFlag(PressFacts.BackGoesNowhere)) return InterfaceSound.None;
            if (facts.HasFlag(PressFacts.SteppedWithin) && (back || input.Action == NagiAction.Confirm)) return InterfaceSound.Move;
            if (facts.HasFlag(PressFacts.Typed) && input.Action == NagiAction.Confirm) return InterfaceSound.Move;
            var sound = ForAction(input, quickMenuOpen);
            var opened = (facts & (PressFacts.OpenedDetails | PressFacts.OpenedGameMenu)) != 0;
            return sound == InterfaceSound.None && opened && input.Kind == InputKind.Press ? InterfaceSound.Select : sound;
        }

        public static bool Ticks(NagiInput input, double sinceLastMoveMs) =>
            input.Kind != InputKind.Repeat || sinceLastMoveMs >= RepeatTickMs;

        private static InterfaceSound ForAction(NagiInput input, bool quickMenuOpen)
        {
            switch (input.Action)
            {
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                case NagiAction.PreviousSection:
                case NagiAction.NextSection:
                    return InterfaceSound.Move;
                case NagiAction.Confirm:
                    return InterfaceSound.Select;
                case NagiAction.Back:
                    return InterfaceSound.Back;
                case NagiAction.QuickMenu:
                    return quickMenuOpen ? InterfaceSound.Panel : InterfaceSound.Back;
                default:
                    return InterfaceSound.None;
            }
        }

        // Playnite answers A and B in its views by moving focus, which plays its move cue. Nagi voices those presses instead,
        // with a tick for a key its on-screen keyboard writes; null leaves a move to Playnite's cue, which stays quiet when
        // focus cannot move.
        public static InterfaceSound? ForPlaynite(PadButton pressed, bool backGoesNowhere = false, bool typesOnKeyboard = false)
        {
            switch (ButtonGrammar.ActionFor(pressed))
            {
                case NagiAction.Confirm: return typesOnKeyboard ? InterfaceSound.Move : InterfaceSound.Select;
                case NagiAction.Back: return backGoesNowhere ? InterfaceSound.None : InterfaceSound.Back;
                default: return null;
            }
        }

        public static bool Audible(double volume, bool muteInBackground, bool playniteInFront) =>
            volume > 0 && (playniteInFront || !muteInBackground);
    }

    // Playnite's engine keeps native and Nagi cues at the same Interface volume. WPF plays Nagi cues when that engine is unavailable.
    public sealed class SoundBoard : IDisposable
    {
        private readonly string configPath;
        private readonly PlayniteAudio playnite;
        private readonly Dictionary<InterfaceSound, Cue> defaults = new Dictionary<InterfaceSound, Cue>();
        private readonly Dictionary<InterfaceSound, Cue> overrides = new Dictionary<InterfaceSound, Cue>();
        private readonly Queue<Cue> retired = new Queue<Cue>();
        private readonly DispatcherTimer retireTimer;
        private static readonly TimeSpan NativeHold = TimeSpan.FromMilliseconds(350);
        private DispatcherOperation quietAgain;
        private DispatcherOperation nativeHeld;
        private DateTime nativeHeldUntil;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private double lastMoveMs = double.NegativeInfinity;
        private FullscreenConfig config;
        private DateTime configRead;
        private bool interfaceSounds = true;
        private string selectedId;
        private bool preloaded;
        private bool awaitingEngine;
        private bool disposed;
        private bool startupPlayed;
        private MediaPlayer previewPlayer;

        internal SoundBoard(SoundPacks packs, string playniteConfigFolder)
        {
            Packs = packs;
            configPath = Path.Combine(playniteConfigFolder, "fullscreenConfig.json");
            retireTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
            retireTimer.Tick += (s, e) => ReleaseRetired();
            try
            {
                var nativeAudio = PlayniteAudio.Find();
                // The main window can play a focus cue before OnApplicationStarted.
                nativeAudio?.Silence();
                playnite = nativeAudio;
            }
            catch (Exception e)
            {
                NagiLog.Info($"Sounds: Playnite's audio engine not usable: {e.GetBaseException().Message}");
            }
        }

        internal SoundPacks Packs { get; }

        public void Preload()
        {
            preloaded = true;
            DeckThemesImport.RemoveLeftovers(Packs.DownloadedFolder);
            RefreshPacks();
            NagiLog.Info($"Sounds: {Packs.Available.Count} packs; cues play via {Route()}");
        }

        public void RefreshPacks()
        {
            if (disposed) return;
            Packs.Refresh();
            if (preloaded) PrepareSelection();
        }

        internal void ClosePackFiles(SoundPacks.Pack pack)
        {
            var paths = new HashSet<string>(SoundPacks.Files.Keys.Select(pack.ClipFor)
                .Where(clip => clip != null).Select(clip => clip.Path), StringComparer.OrdinalIgnoreCase);
            foreach (var cue in overrides.Values.Concat(retired))
            {
                if (cue.Player == null || !paths.Contains(cue.Clip.Path)) continue;
                // MediaPlayer can hold a file open. Native cues are loaded in memory and retire normally.
                cue.Failed = true;
                cue.Player.Close();
                cue.Player = null;
            }
        }

        public void Apply(NagiSettings settings)
        {
            if (disposed) return;
            playnite?.Silence();
            if (interfaceSounds != settings.InterfaceSounds)
            {
                interfaceSounds = settings.InterfaceSounds;
                NagiLog.Info($"Sounds: interface sounds {(interfaceSounds ? "on" : "off, Playnite's own too")}");
            }
            if (string.Equals(selectedId, settings.SoundPack, StringComparison.OrdinalIgnoreCase)) return;
            selectedId = settings.SoundPack;
            if (preloaded) PrepareSelection();
        }

        // Native views also play sounds on programmatic focus changes. Expose their cues only for input Playnite handles.
        public void Delivering(NagiInput input)
        {
            if (!disposed) playnite?.Silence();
        }

        public void Delivered(NagiInput input, bool taken, bool quickMenuOpen, PressFacts facts)
        {
            if (!taken) return;
            var sound = PressSounds.For(input, quickMenuOpen, interfaceSounds, facts);
            if (sound == InterfaceSound.Move)
            {
                if (!PressSounds.Ticks(input, clock.Elapsed.TotalMilliseconds - lastMoveMs)) return;
                lastMoveMs = clock.Elapsed.TotalMilliseconds;
            }
            Play(sound);
        }

        // button is the controller button or navigation key the event stands for, None for a key that types; fresh marks a
        // new press. Only events that stand for a button let Playnite's own cues through.
        public void PassedToPlaynite(PadButton button, bool fresh, bool backGoesNowhere, bool typesOnKeyboard)
        {
            if (disposed || !interfaceSounds) return;
            var voiced = fresh ? PressSounds.ForPlaynite(button, backGoesNowhere, typesOnKeyboard) : null;
            if (voiced.HasValue)
            {
                playnite?.Silence();
                Play(voiced.Value);
                HoldNativeQuiet();
                return;
            }

            if (button == PadButton.None || playnite == null || NativeHeld) return;
            AdoptPlayniteEngine();
            var volume = Volume();
            if (!Audible(volume)) return;
            playnite.Expose(NativeHandle(InterfaceSound.Move), NativeHandle(InterfaceSound.Select), volume);
            if (quietAgain != null) return;
            quietAgain = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                quietAgain = null;
                playnite.Silence();
            }));
        }

        // Until the press settles, Playnite's focus change, its key copy of the press and the release stay quiet. The copy
        // can arrive after the dispatcher goes idle, so the hold also lasts a moment.
        private void HoldNativeQuiet()
        {
            nativeHeldUntil = DateTime.UtcNow + NativeHold;
            if (nativeHeld != null) return;
            nativeHeld = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => nativeHeld = null));
        }

        private bool NativeHeld => nativeHeld != null || DateTime.UtcNow < nativeHeldUntil;

        public void PlayStartup(bool wanted)
        {
            if (startupPlayed) return;
            startupPlayed = true;
            if (wanted) Play(InterfaceSound.Startup);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            StopPreview();
            quietAgain?.Abort();
            nativeHeld?.Abort();
            playnite?.Restore();
            retireTimer.Stop();
            foreach (var cue in defaults.Values.Concat(overrides.Values).Concat(retired)) Release(cue);
            defaults.Clear();
            overrides.Clear();
            retired.Clear();
        }

        internal async Task<bool> Preview(SoundPacks.Pack pack, CancellationToken token)
        {
            var heard = false;
            var clips = new[] { InterfaceSound.Move, InterfaceSound.Select, InterfaceSound.Back, InterfaceSound.Panel, InterfaceSound.Startup }
                .Select(pack.ClipFor).Where(clip => clip != null).Take(3);
            foreach (var clip in clips)
            {
                token.ThrowIfCancellationRequested();
                var volume = Volume();
                if (disposed || !interfaceSounds || !Audible(volume)) break;

                var player = previewPlayer = new MediaPlayer { Volume = volume };
                var ended = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                player.MediaEnded += (s, e) => ended.TrySetResult(true);
                player.MediaFailed += (s, e) => ended.TrySetResult(false);
                try
                {
                    player.Open(new Uri(clip.Path, UriKind.Absolute));
                    player.Play();
                    await Task.WhenAny(ended.Task, Task.Delay(4500, token));
                    token.ThrowIfCancellationRequested();
                    heard |= ended.Task.Status == TaskStatus.RanToCompletion && ended.Task.Result;
                }
                finally
                {
                    if (previewPlayer == player) StopPreview();
                }
                await Task.Delay(120, token);
            }
            return heard;
        }

        internal void StopPreview()
        {
            var player = previewPlayer;
            previewPlayer = null;
            player?.Close();
        }

        private void Play(InterfaceSound sound)
        {
            if (disposed || sound == InterfaceSound.None) return;
            AdoptPlayniteEngine();
            var cue = GetCue(overrides, sound) ?? GetCue(defaults, sound);
            if (cue == null) return;
            var volume = Volume();
            if (!Audible(volume)) return;

            try
            {
                if (cue.Handle != IntPtr.Zero) playnite.Play(cue.Handle, volume);
                else
                {
                    cue.Player.Volume = volume;
                    cue.Player.Stop();
                    cue.Player.Play();
                }
            }
            catch (Exception e) { MarkFailed(cue, e); }
        }

        private double Volume() => playnite?.InterfaceVolume ?? Config().InterfaceVolume;

        private bool Audible(double volume)
        {
            var mute = playnite?.MuteInBackground ?? Config().MuteInBackground;
            return PressSounds.Audible(volume, mute, mute && PlayniteInFront());
        }

        private IntPtr NativeHandle(InterfaceSound sound)
        {
            var selected = GetCue(overrides, sound)?.Handle ?? IntPtr.Zero;
            return selected != IntPtr.Zero ? selected : GetCue(defaults, sound)?.Handle ?? IntPtr.Zero;
        }

        private static Cue GetCue(Dictionary<InterfaceSound, Cue> cues, InterfaceSound sound) =>
            cues.TryGetValue(sound, out var cue) && !cue.Failed ? cue : null;

        private void PrepareSelection()
        {
            playnite?.Silence();
            foreach (var sound in SoundPacks.Files.Keys)
            {
                var fallback = Packs.DefaultClip(sound);
                var selected = Packs.Resolve(selectedId, sound);
                Replace(defaults, sound, fallback);
                Replace(overrides, sound, fallback?.Matches(selected) == true ? null : selected);
            }
        }

        private void Replace(Dictionary<InterfaceSound, Cue> cues, InterfaceSound sound, SoundPacks.Clip clip)
        {
            if (cues.TryGetValue(sound, out var old))
            {
                if (!old.Failed && old.Clip.Matches(clip)) return;
                cues.Remove(sound);
                Retire(old);
            }
            if (clip == null) return;
            var cue = new Cue(clip) { Handle = playnite?.Load(clip.Path) ?? IntPtr.Zero };
            if (cue.Handle == IntPtr.Zero)
            {
                // Before Playnite opens its audio, WPF plays the cue until the engine can take it.
                cue.AwaitingEngine = playnite?.CanLoad == true && !playnite.Ready;
                awaitingEngine |= cue.AwaitingEngine;
                var player = cue.Player = new MediaPlayer();
                player.MediaFailed += (s, e) =>
                {
                    if (cue.Player == player) MarkFailed(cue, e.ErrorException);
                };
                try { player.Open(new Uri(clip.Path, UriKind.Absolute)); }
                catch (Exception e) { MarkFailed(cue, e); }
            }
            cues[sound] = cue;
        }

        private void AdoptPlayniteEngine()
        {
            if (!awaitingEngine || playnite?.Ready != true) return;
            awaitingEngine = false;
            foreach (var cue in defaults.Values.Concat(overrides.Values).Where(cue => cue.AwaitingEngine))
            {
                cue.AwaitingEngine = false;
                var handle = playnite.Load(cue.Clip.Path);
                if (handle == IntPtr.Zero) continue;
                Retire(new Cue(cue.Clip) { Player = cue.Player });
                cue.Player = null;
                cue.Handle = handle;
                cue.Failed = false;
            }
            NagiLog.Info("Sounds: Playnite's audio opened; cues now play via " + Route());
        }

        private void Retire(Cue cue)
        {
            // A cue can still be playing when it is replaced. The longest supported clip runs for three seconds.
            cue.ReleaseAt = DateTime.UtcNow.AddSeconds(3.25);
            retired.Enqueue(cue);
            retireTimer.Start();
        }

        private string Route()
        {
            var cues = defaults.Values.Concat(overrides.Values).ToArray();
            var engine = cues.Count(cue => cue.Handle != IntPtr.Zero);
            if (cues.Length == 0) return "nothing (no readable cues)";
            if (engine == cues.Length) return "Playnite's audio engine";
            if (awaitingEngine) return "MediaPlayer until Playnite's audio opens";
            return engine == 0 ? "MediaPlayer" : "Playnite's audio engine and MediaPlayer";
        }

        private static void MarkFailed(Cue cue, Exception error)
        {
            cue.Failed = true;
            NagiLog.Info($"Sounds: {Path.GetFileName(cue.Clip.Path)} could not play: {error?.GetBaseException().Message}");
        }

        private void ReleaseRetired()
        {
            var now = DateTime.UtcNow;
            while (retired.Count != 0 && retired.Peek().ReleaseAt <= now) Release(retired.Dequeue());
            if (retired.Count == 0) retireTimer.Stop();
        }

        private void Release(Cue cue)
        {
            if (cue.Handle != IntPtr.Zero) playnite.DisposeSound(cue.Handle);
            cue.Player?.Close();
        }

        private sealed class Cue
        {
            public Cue(SoundPacks.Clip clip) => Clip = clip;
            public SoundPacks.Clip Clip { get; }
            public IntPtr Handle { get; set; }
            public MediaPlayer Player { get; set; }
            public bool Failed { get; set; }
            public bool AwaitingEngine { get; set; }
            public DateTime ReleaseAt { get; set; }
        }

        private static bool PlayniteInFront() => Application.Current?.Windows.Cast<Window>().Any(w => w.IsActive) == true;

        private FullscreenConfig Config()
        {
            try
            {
                var written = File.GetLastWriteTimeUtc(configPath);
                if (config == null || written != configRead)
                {
                    config = new JavaScriptSerializer().Deserialize<FullscreenConfig>(File.ReadAllText(configPath)) ?? new FullscreenConfig();
                    configRead = written;
                }
            }
            catch (Exception)
            {
                config = config ?? new FullscreenConfig();
            }

            return config;
        }

        private sealed class FullscreenConfig
        {
            public double InterfaceVolume { get; set; } = 0.5;
            public bool MuteInBackground { get; set; } = true;
        }

        private sealed class PlayniteAudio
        {
            private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

            private PropertyInfo audio;
            private PropertyInfo navigateSound;
            private PropertyInfo activateSound;
            private PropertyInfo current;
            private MethodInfo loadSound;
            private MethodInfo playSound;
            private MethodInfo setSoundVolume;
            private MethodInfo disposeSound;
            private IntPtr originalNavigate;
            private IntPtr originalActivate;
            private bool captured;

            public static PlayniteAudio Find()
            {
                var type = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("Playnite.FullscreenApp.FullscreenApplication", false))
                    .FirstOrDefault(t => t != null);
                if (type == null) return null;
                var found = new PlayniteAudio
                {
                    audio = type.GetProperty("Audio", Any),
                    navigateSound = type.GetProperty("NavigateSound", Any),
                    activateSound = type.GetProperty("ActivateSound", Any),
                    current = type.GetProperty("Current", Any | BindingFlags.DeclaredOnly),
                };
                if (found.audio == null || !IsWritableHandle(found.navigateSound) || !IsWritableHandle(found.activateSound)) return null;
                var engine = found.audio.PropertyType;
                found.loadSound = Method(engine, "LoadSound", typeof(string));
                found.playSound = Method(engine, "PlaySound", typeof(IntPtr));
                found.setSoundVolume = Method(engine, "SetSoundVolume", typeof(IntPtr), typeof(float));
                found.disposeSound = Method(engine, "DisposeSound", typeof(IntPtr));
                return found;
            }

            private static bool IsWritableHandle(PropertyInfo property) => property?.PropertyType == typeof(IntPtr) && property.CanRead && property.CanWrite;

            public double? InterfaceVolume => Read("InterfaceVolume") is float volume ? volume : (double?)null;
            public bool? MuteInBackground => Read("MuteInBackground") as bool?;

            private object Engine => audio.GetValue(null);

            private object Read(string name)
            {
                var app = current?.GetValue(null);
                var settings = app?.GetType().GetProperty("AppSettings", Any)?.GetValue(app);
                var fullscreen = settings?.GetType().GetProperty("Fullscreen", Any)?.GetValue(settings);
                return fullscreen?.GetType().GetProperty(name, Any)?.GetValue(fullscreen);
            }

            public bool CanLoad => loadSound?.ReturnType == typeof(IntPtr) && playSound != null && setSoundVolume != null && disposeSound != null;

            public bool Ready => Engine != null;

            public IntPtr Load(string path)
            {
                if (!CanLoad) return IntPtr.Zero;
                var engine = Engine;
                if (engine == null) return IntPtr.Zero;
                try { return (IntPtr)loadSound.Invoke(engine, new object[] { path }); }
                catch (Exception e)
                {
                    NagiLog.Info($"Sounds: Playnite could not load {Path.GetFileName(path)}: {e.GetBaseException().Message}");
                    return IntPtr.Zero;
                }
            }

            public void Play(IntPtr sound, double volume)
            {
                var engine = Engine;
                if (engine == null) return;
                SetVolume(engine, sound, volume);
                playSound.Invoke(engine, new object[] { sound });
            }

            public void DisposeSound(IntPtr sound)
            {
                var engine = Engine;
                if (engine == null) return;
                try { disposeSound.Invoke(engine, new object[] { sound }); }
                catch (Exception e) { NagiLog.Info($"Sounds: Playnite could not release a cue: {e.GetBaseException().Message}"); }
            }

            public void Silence()
            {
                if (!Capture()) return;
                SetNative(IntPtr.Zero, IntPtr.Zero);
            }

            public void Expose(IntPtr navigate, IntPtr activate, double volume)
            {
                if (!Capture()) return;
                var engine = Engine;
                if (engine == null) return;
                if (navigate == IntPtr.Zero) navigate = originalNavigate;
                if (activate == IntPtr.Zero) activate = originalActivate;
                SetVolume(engine, navigate, volume);
                SetVolume(engine, activate, volume);
                SetNative(navigate, activate);
            }

            public void Restore()
            {
                if (captured) SetNative(originalNavigate, originalActivate);
            }

            private bool Capture()
            {
                if (captured) return true;
                if (Engine == null) return false;
                originalNavigate = (IntPtr)navigateSound.GetValue(null);
                originalActivate = (IntPtr)activateSound.GetValue(null);
                captured = true;
                return true;
            }

            private void SetNative(IntPtr navigate, IntPtr activate)
            {
                navigateSound.SetValue(null, navigate);
                activateSound.SetValue(null, activate);
            }

            private void SetVolume(object engine, IntPtr sound, double volume)
            {
                if (sound != IntPtr.Zero) setSoundVolume?.Invoke(engine, new object[] { sound, (float)volume });
            }

            private static MethodInfo Method(Type type, string name, params Type[] types) => type.GetMethod(name, Any, null, types, null);
        }
    }
}
