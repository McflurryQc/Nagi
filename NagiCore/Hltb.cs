using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Playnite.SDK;

namespace Nagi.Core
{
    // HowLongToBeat's times for one game, in seconds; 0 where it has none.
    public sealed class BeatTimes
    {
        public BeatTimes(long mainStory, long mainExtras, long completionist)
        {
            MainStory = mainStory;
            MainExtras = mainExtras;
            Completionist = completionist;
        }

        public long MainStory { get; }
        public long MainExtras { get; }
        public long Completionist { get; }

        public bool IsEmpty => MainStory <= 0 && MainExtras <= 0 && Completionist <= 0;
    }

    // The HowLongToBeat add-on keeps one JSON file per game; its first item is the match it picked. Its settings say
    // which of HowLongToBeat's figures it shows (Classic, Average, Median, Rushed, Leisure), and Nagi shows the same.
    public static class HltbFile
    {
        public static readonly string[] Kinds = { "Classic", "Average", "Median", "Rushed", "Leisure" };

        public static BeatTimes Parse(string json, string kind)
        {
            var file = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as Dictionary<string, object>;
            if (file == null || !file.TryGetValue("Items", out var items) || !(items is IList list) || list.Count == 0) return null;
            if (!(list[0] is Dictionary<string, object> match) || !match.TryGetValue("GameHltbData", out var data)) return null;
            if (!(data is Dictionary<string, object> times)) return null;

            long Time(string name)
            {
                var chosen = Seconds(times, name + kind);
                return chosen > 0 ? chosen : Seconds(times, name + "Classic");
            }

            var beat = new BeatTimes(Time("MainStory"), Time("MainExtra"), Time("Completionist"));
            return beat.IsEmpty ? null : beat;
        }

        public static string KindFromSettings(string json)
        {
            try
            {
                var settings = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
                return Kinds.FirstOrDefault(k => settings != null && settings.TryGetValue("UseHtltb" + k, out var on) && on is bool b && b) ?? "Classic";
            }
            catch (ArgumentException)
            {
                return "Classic";
            }
        }

        private static long Seconds(Dictionary<string, object> times, string name)
        {
            if (!times.TryGetValue(name, out var value) || value == null) return 0;
            try { return Math.Max(0, Convert.ToInt64(value)); }
            catch (FormatException) { return 0; }
            catch (InvalidCastException) { return 0; }
        }
    }

    // Reads the add-on's files, never asks HowLongToBeat itself; a game the add-on has not matched has no times.
    public sealed class HltbReader
    {
        public static readonly Guid AddonId = Guid.Parse("e08cd51f-9c9a-4ee3-a094-fde03b55492f");

        private readonly string folder;
        private readonly string kind;
        private readonly ConcurrentDictionary<Guid, BeatTimes> cache = new ConcurrentDictionary<Guid, BeatTimes>();
        private bool failureLogged;

        public HltbReader(string dataFolder)
        {
            folder = Path.Combine(dataFolder, "HowLongToBeat");
            var settings = Path.Combine(dataFolder, "config.json");
            kind = File.Exists(settings) ? HltbFile.KindFromSettings(File.ReadAllText(settings)) : "Classic";
        }

        public static HltbReader Find(IPlayniteAPI api)
        {
            if (!api.Addons.Plugins.Any(p => p.Id == AddonId))
            {
                NagiLog.Info("HowLongToBeat: the add-on is not installed");
                return null;
            }

            var reader = new HltbReader(Path.Combine(api.Paths.ExtensionsDataPath, AddonId.ToString()));
            NagiLog.Info($"HowLongToBeat: reading the add-on's {reader.kind} times");
            return reader;
        }

        public BeatTimes Read(Guid gameId) => cache.GetOrAdd(gameId, Load);

        private BeatTimes Load(Guid gameId)
        {
            var file = Path.Combine(folder, gameId + ".json");
            try
            {
                return File.Exists(file) ? HltbFile.Parse(File.ReadAllText(file), kind) : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                if (failureLogged) return null;
                failureLogged = true;
                NagiLog.Error("HowLongToBeat: could not read " + file, e);
                return null;
            }
        }
    }
}

namespace Nagi.Core
{
    // What Home and covers show of a game's times for the HowLongToBeat setting.
    public sealed class HltbShown
    {
        public HltbShown(string value, string label, double fraction)
        {
            Value = value;
            Label = label;
            Fraction = fraction;
        }

        public string Value { get; }
        public string Label { get; }

        // Time played against the largest time shown, for the line under the item.
        public double Fraction { get; }
    }

    public static class HltbText
    {
        public static HltbShown For(BeatTimes times, HltbTimes mode, ulong playedSeconds)
        {
            if (times == null || mode == HltbTimes.Off) return null;
            var parts = Parts(times, mode).Where(p => p.Key > 0).ToList();
            if (parts.Count == 0) return null;
            var label = parts.Count == 1 && mode != HltbTimes.Completionist && parts[0].Value == "main" ? "main story" : string.Join(" · ", parts.Select(p => p.Value));
            var largest = parts.Max(p => p.Key);
            return new HltbShown(string.Join(" · ", parts.Select(p => Number(p.Key))) + " h", label, Math.Min(1.0, (double)playedSeconds / largest));
        }

        public static string Pill(BeatTimes times, HltbTimes mode)
        {
            if (times == null || mode == HltbTimes.Off) return null;
            var seconds = mode == HltbTimes.Completionist ? times.Completionist : times.MainStory;
            return seconds > 0 ? Number(seconds) + " h" : null;
        }

        // Time played against the main story; null without a main story time.
        public static double? Progress(BeatTimes times, ulong playedSeconds) =>
            times == null || times.MainStory <= 0 ? (double?)null : Math.Min(1.0, (double)playedSeconds / times.MainStory);

        // Whole hours from 10 h up, half hours below, never less than a half.
        public static string Number(long seconds)
        {
            var hours = seconds / 3600.0;
            if (hours >= 10) return Math.Round(hours, MidpointRounding.AwayFromZero).ToString("0");
            var halves = Math.Max(1, (int)Math.Round(hours * 2, MidpointRounding.AwayFromZero));
            var whole = halves / 2;
            return halves % 2 == 0 ? whole.ToString() : whole == 0 ? "½" : whole + "½";
        }

        private static IEnumerable<KeyValuePair<long, string>> Parts(BeatTimes times, HltbTimes mode)
        {
            if (mode == HltbTimes.Completionist)
            {
                yield return new KeyValuePair<long, string>(times.Completionist, "completionist");
                yield break;
            }

            yield return new KeyValuePair<long, string>(times.MainStory, "main");
            if (mode == HltbTimes.MainStory) yield break;
            yield return new KeyValuePair<long, string>(times.MainExtras, "extras");
            if (mode == HltbTimes.MainExtrasCompletionist) yield return new KeyValuePair<long, string>(times.Completionist, "100%");
        }
    }
}
