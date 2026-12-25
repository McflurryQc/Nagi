using System;
using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    public sealed class QuickSound : Observable
    {
        private bool available;
        private int volume;
        private bool muted;
        private string outputName = "";
        private string outputPlace = "";

        public bool Available
        {
            get => available;
            private set => Set(ref available, value);
        }

        public int Volume
        {
            get => volume;
            private set
            {
                Set(ref volume, value);
                Notify(nameof(Level));
                Notify(nameof(VolumeText));
                Notify(nameof(VolumeValue));
            }
        }

        public bool Muted
        {
            get => muted;
            private set
            {
                Set(ref muted, value);
                Notify(nameof(Level));
                Notify(nameof(VolumeText));
                Notify(nameof(VolumeValue));
            }
        }

        public double Level => muted ? 0 : volume / 100.0;

        public string VolumeValue => muted ? Words.Say("NagiCoreTextMuted") : volume.ToString(Words.Culture);

        public string VolumeText => VolumeValue + " · " + outputName;
        public string OutputDetail => (Words.Say("NagiCoreTextOutput") + " " + OutputPlace).TrimEnd();

        public string OutputName
        {
            get => outputName;
            private set
            {
                Set(ref outputName, value);
                Notify(nameof(VolumeText));
            }
        }

        public string OutputPlace
        {
            get => outputPlace;
            private set
            {
                Set(ref outputPlace, value);
                Notify(nameof(OutputDetail));
            }
        }

        public string CurrentId { get; private set; }

        public IList<AudioOutput> Outputs { get; private set; } = new List<AudioOutput>();

        public void Show(AudioState state, IList<AudioOutput> outputs)
        {
            if (outputs != null) Outputs = outputs;
            if (state == null)
            {
                Available = false;
                return;
            }

            CurrentId = state.Id;
            OutputName = state.Name ?? Words.Say("NagiCoreTextSpeakers");
            Volume = state.Volume;
            Muted = state.Muted;
            OutputPlace = QuickVolume.Place(Outputs.Select(o => o.Id).ToList(), state.Id);
            Available = true;
        }
    }

    public static class QuickVolume
    {
        public const int StepSize = 2;

        internal static bool Adjust(QuickSound sound, int direction, Func<int, bool> volume, Func<bool, bool> mute)
        {
            if (!sound.Available) return false;
            int next = Step(sound.Volume, direction);
            if (next == sound.Volume && !sound.Muted) return false;
            if (volume(next) && sound.Muted) mute(false);
            return true;
        }

        internal static string Output(QuickSound sound, int direction) => !sound.Available ? null :
            Neighbour(sound.Outputs.Select(o => o.Id).ToList(), sound.CurrentId, direction);

        public static int Step(int volume, int direction) => Math.Max(0, Math.Min(100, volume + direction * StepSize));

        // The output next to the current one in Windows' list, or null at either end.
        public static string Neighbour(IList<string> ids, string current, int direction)
        {
            if (ids == null || ids.Count < 2) return null;
            var at = ids.IndexOf(current);
            if (at < 0) return null;
            var next = at + direction;
            return next < 0 || next >= ids.Count ? null : ids[next];
        }

        public static string Place(IList<string> ids, string current)
        {
            var at = ids?.IndexOf(current) ?? -1;
            return ids == null || ids.Count < 2 || at < 0 ? "" : Words.Say("NagiCoreText0Of1", at + 1, ids.Count);
        }
    }
}
