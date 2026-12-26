using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace Nagi.Core
{
    internal sealed class GuideGoals
    {
        private readonly string file;
        private readonly Guid game;
        private string selected;

        public GuideGoals(string profile, Guid game)
        {
            this.game = game;
            file = Path.Combine(Path.GetDirectoryName(profile), Path.GetFileNameWithoutExtension(profile) + "-guide-" + game.ToString("N") + ".txt");
            try { if (File.Exists(file)) selected = File.ReadAllText(file); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        public static string Id(Trophy item) => string.IsNullOrWhiteSpace(item.ProviderId)
            ? item.Order.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + item.Name : item.ProviderId;

        public static bool Visible(Trophy item) => item != null && !item.Hidden && !item.Unlocked && !string.IsNullOrWhiteSpace(item.Name);
        public Trophy Current(TrophySet set)
        {
            if (set == null || set.GameId != game || selected == null) return null;
            var found = set.Trophies.FirstOrDefault(t => Id(t) == selected);
            if (found?.Unlocked == true) Save(null);
            return Visible(found) ? found : null;
        }

        public bool Toggle(TrophySet set, Trophy item)
        {
            if (set == null || set.GameId != game || !Visible(item) || !set.Trophies.Contains(item)) return false;
            return Save(Id(item) == selected ? null : Id(item));
        }

        private bool Save(string name)
        {
            try
            {
                if (name == null) File.Delete(file);
                else ProfileFile.Write(file, name, File.Replace);
                selected = name;
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
        }
    }

    internal sealed class GuideMetrics
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Memory
        {
            public uint Length, Load;
            public ulong Total, Free, Page, PageFree, Virtual, VirtualFree, Extended;
        }

        [DllImport("kernel32.dll")]
        private static extern bool GlobalMemoryStatusEx(ref Memory memory);
        [DllImport("kernel32.dll")]
        private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        private long lastIdle, lastTotal;
        private readonly Queue<double> frames = new Queue<double>();
        private int missed;
        public int? Fps { get; private set; }
        public string SystemReadings { get; private set; }
        public PointCollection Graph => frames.Count < 2 ? null :
            new PointCollection(frames.Select((ms, index) => new Point(index, ms)));

        public void Sample(double? frameMs, int? gpu)
        {
            int? cpu = null;
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                long total = kernel + user;
                if (lastTotal > 0 && total > lastTotal)
                    cpu = (int)Math.Round(100.0 * (1 - (double)(idle - lastIdle) / (total - lastTotal)));
                lastIdle = idle;
                lastTotal = total;
            }
            var memory = new Memory { Length = (uint)Marshal.SizeOf(typeof(Memory)) };
            double? ram = GlobalMemoryStatusEx(ref memory) ? (memory.Total - memory.Free) / 1073741824.0 : (double?)null;
            Update(cpu, ram, gpu, frameMs);
        }

        internal void Update(int? cpu, double? ram, int? gpu, double? frameMs)
        {
            var parts = new List<string>();
            if (cpu >= 0 && cpu <= 100) parts.Add(Words.Say("NagiCoreTextGuideCpu", cpu));
            if (gpu >= 0 && gpu <= 100) parts.Add(Words.Say("NagiCoreTextGuideGpu", gpu));
            if (ram >= 0) parts.Add(Words.Say("NagiCoreTextGuideRam", ram.Value.ToString("0.0", Words.Culture)));
            SystemReadings = string.Join("   ", parts);
            if (frameMs >= 0.1 && frameMs < 10000)
            {
                missed = 0;
                frames.Enqueue(frameMs.Value);
                while (frames.Count > 30) frames.Dequeue();
                Fps = (int)Math.Round(1000 / frameMs.Value);
            }
            else if (++missed >= 3)
            {
                Fps = null;
                frames.Clear();
            }
        }
    }
}
