using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    public enum InterfaceSound { None, Move, Select, Back, Panel, Startup }

    public static class PressSounds
    {
        public static InterfaceSound For(NagiInput input, bool quickMenuOpen)
        {
            if (input.Kind == InputKind.Release) return InterfaceSound.None;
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

        public static bool Audible(double volume, bool muteInBackground, bool playniteInFront) =>
            volume > 0 && (playniteInFront || !muteInBackground);
    }

    // Plays Nagi's sounds through Playnite's own audio engine (FullscreenApplication, reached by reflection), so they
    // share its mixer and Interface volume. If those members are missing in a later Playnite, WPF MediaPlayers play the
    // theme's files instead.
    public sealed class SoundBoard : IDisposable
    {
        private static readonly Dictionary<InterfaceSound, string> Files = new Dictionary<InterfaceSound, string>
        {
            [InterfaceSound.Move] = "navigation.wav",
            [InterfaceSound.Select] = "activation.wav",
            [InterfaceSound.Back] = "back.wav",
            [InterfaceSound.Panel] = "panel.wav",
            [InterfaceSound.Startup] = "startup.wav",
        };

        private readonly string audioFolder;
        private readonly string configPath;
        private readonly PlayniteAudio playnite;
        private readonly Dictionary<InterfaceSound, IntPtr> loaded = new Dictionary<InterfaceSound, IntPtr>();
        private readonly Dictionary<InterfaceSound, MediaPlayer> players = new Dictionary<InterfaceSound, MediaPlayer>();
        private FullscreenConfig config;
        private DateTime configRead;
        private bool quiet;
        private bool closing;
        private bool startupPlayed;

        public SoundBoard(string audioFolder, string playniteConfigFolder)
        {
            this.audioFolder = audioFolder;
            configPath = Path.Combine(playniteConfigFolder, "fullscreenConfig.json");
            try { playnite = PlayniteAudio.Find(); }
            catch (Exception e)
            {
                NagiLog.Info($"Sounds: Playnite's audio engine not usable: {e.GetBaseException().Message}");
            }
        }

        // Once Playnite has opened its audio, so the first press plays without a delay.
        public void Preload()
        {
            foreach (var sound in Files.Keys) Prepare(sound);
            NagiLog.Info("Sounds: " + string.Join(", ", Files.Keys.Select(s => $"{s} via {Route(s)}")) +
                         (playnite == null ? "" : $"; Playnite's move sound loaded: {playnite.HasOwnSounds}"));
        }

        public void Apply(NagiSettings settings)
        {
            var changed = quiet != !settings.InterfaceSounds;
            quiet = !settings.InterfaceSounds;
            playnite?.Quiet(true);
            if (changed) NagiLog.Info($"Sounds: interface sounds {(quiet ? "off, Playnite's own too" : "on")}");
        }

        // Playnite plays its move sound whenever focus lands on an element, press or not: as screens show, when its
        // windows close, and on top of Nagi's when a Nagi screen moves real focus. So its own sounds stay set aside and
        // are let through only for a press Playnite handles itself, until that press has been handled.
        public void Delivering(NagiInput input) => playnite?.Quiet(true);

        public void Delivered(NagiInput input, bool taken, bool quickMenuOpen)
        {
            if (taken && !quiet) Play(PressSounds.For(input, quickMenuOpen));
        }

        public void PassedToPlaynite()
        {
            if (playnite == null || quiet) return;
            playnite.Quiet(false);
            if (closing) return;
            closing = true;
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                closing = false;
                playnite.Quiet(true);
            }));
        }

        public void PlayStartup(bool wanted)
        {
            if (startupPlayed) return;
            startupPlayed = true;
            if (wanted) Play(InterfaceSound.Startup);
        }

        public void Dispose()
        {
            playnite?.Quiet(false);
            foreach (var player in players.Values) player.Close();
        }

        private void Play(InterfaceSound sound)
        {
            if (sound == InterfaceSound.None) return;
            var volume = playnite?.InterfaceVolume ?? Config().InterfaceVolume;
            var mute = playnite?.MuteInBackground ?? Config().MuteInBackground;

            if (!PressSounds.Audible(volume, mute, PlayniteInFront()) || playnite != null && !playnite.Ready) return;

            try
            {
                Prepare(sound);
                if (loaded.TryGetValue(sound, out var handle)) playnite.Play(handle, volume);
                else if (players.TryGetValue(sound, out var player))
                {
                    player.Volume = volume;
                    player.Stop();
                    player.Play();
                }
            }
            catch (Exception e)
            {
                NagiLog.Info($"Sounds: {sound} failed: {e.GetBaseException().Message}");
            }
        }

        private void Prepare(InterfaceSound sound)
        {
            if (loaded.ContainsKey(sound) || players.ContainsKey(sound) || playnite != null && !playnite.Ready) return;
            var path = Path.Combine(audioFolder, Files[sound]);
            var handle = playnite?.Load(path) ?? IntPtr.Zero;
            if (handle != IntPtr.Zero)
            {
                loaded[sound] = handle;
                return;
            }

            var player = new MediaPlayer();
            player.Open(new Uri(path));
            players[sound] = player;
        }

        private string Route(InterfaceSound sound) =>
            loaded.ContainsKey(sound) ? "Playnite's audio engine"
            : players.ContainsKey(sound) ? "MediaPlayer"
            : "nothing yet (Playnite's audio not open)";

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
            private IntPtr savedNavigate;
            private IntPtr savedActivate;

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
                var complete = found.audio != null && found.navigateSound?.PropertyType == typeof(IntPtr) && found.activateSound?.PropertyType == typeof(IntPtr);
                return complete ? found : null;
            }

            public bool Ready => Engine != null;

            public bool HasOwnSounds => Get(navigateSound) != IntPtr.Zero || savedNavigate != IntPtr.Zero;

            public double? InterfaceVolume => Read("InterfaceVolume") is float volume ? volume : (double?)null;

            public bool? MuteInBackground => Read("MuteInBackground") as bool?;

            private object Engine => audio.GetValue(null);

            private object Fullscreen
            {
                get
                {
                    var app = current?.GetValue(null);
                    var settings = app?.GetType().GetProperty("AppSettings", Any)?.GetValue(app);
                    return settings?.GetType().GetProperty("Fullscreen", Any)?.GetValue(settings);
                }
            }

            public IntPtr Load(string path)
            {
                try { return (IntPtr)Call(Engine, "LoadSound", path); }
                catch (Exception e)
                {
                    NagiLog.Info($"Sounds: Playnite could not load {Path.GetFileName(path)}: {e.GetBaseException().Message}");
                    return IntPtr.Zero;
                }
            }

            public void Play(IntPtr sound, double volume)
            {
                var engine = Engine;
                Call(engine, "SetSoundVolume", sound, (float)volume);
                Call(engine, "PlaySound", sound);
            }


            // Playnite plays nothing for a cleared sound; the loaded one is kept to put back.
            public void Quiet(bool on)
            {
                Swap(navigateSound, ref savedNavigate, on);
                Swap(activateSound, ref savedActivate, on);
            }

            private static void Swap(PropertyInfo sound, ref IntPtr saved, bool quiet)
            {
                var now = Get(sound);
                if (quiet && now != IntPtr.Zero)
                {
                    saved = now;
                    sound.SetValue(null, IntPtr.Zero);
                }
                else if (!quiet && now == IntPtr.Zero && saved != IntPtr.Zero)
                {
                    sound.SetValue(null, saved);
                    saved = IntPtr.Zero;
                }
            }

            private static IntPtr Get(PropertyInfo sound) => (IntPtr)sound.GetValue(null);

            private object Read(string name)
            {
                var fullscreen = Fullscreen;
                return fullscreen?.GetType().GetProperty(name, Any)?.GetValue(fullscreen);
            }

            private static object Call(object target, string name, params object[] args) =>
                target.GetType().GetMethod(name, Any, null, args.Select(a => a.GetType()).ToArray(), null).Invoke(target, args);
        }
    }
}
