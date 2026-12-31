using System;
using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    public enum HubStart { Home, Hub, Library, Last, Friends, Trophies, Store, Activity }
    public enum HubPreset { Balanced, Minimal, Social, Completionist, Custom }
    internal enum Widget
    {
        Continue, Friends, Week, Latest, Suggestion, Deals, Captures, News,
        Short, Together, Almost, Upcoming, Messages, Voice, Music, Storage, Battery, Replay
    }

    internal struct HubSlot
    {
        public readonly Widget Id;
        public readonly CoverSize Size;

        public HubSlot(Widget id, CoverSize size = CoverSize.Medium)
        {
            Id = id;
            Size = size;
        }

        public override string ToString() => Id + ":" + Size;
    }

    internal static class HubLayout
    {
        internal static bool CanStart(HubStart choice, NagiSettings settings, IEnumerable<NagiScreen> missing = null) =>
            choice == HubStart.Last || TopBar.VisibleOrder(settings, missing).Contains(StartScreen(choice));

        private static NagiScreen StartScreen(HubStart choice) =>
            Enum.IsDefined(typeof(HubStart), choice) && Enum.TryParse(choice.ToString(), out NagiScreen screen)
                ? screen : NagiScreen.Home;

        internal static NagiScreen Destination(NagiSettings settings, IEnumerable<NagiScreen> visible, bool switching, bool homeReady)
        {
            if (!homeReady) return NagiScreen.Library;
            if (switching) return NagiScreen.Home;
            var target = StartScreen(settings.StartupSection);
            if (settings.StartupSection == HubStart.Last && !Enum.TryParse(settings.LastSection, out target))
                target = NagiScreen.Home;
            return visible.Contains(target) ? target : NagiScreen.Home;
        }

        // Guide with no game goes where Nagi opens. Last section would leave the player where they are, so it means Home.
        internal static NagiScreen GuideDestination(NagiSettings settings, IEnumerable<NagiScreen> visible, bool homeReady) =>
            settings.StartupSection == HubStart.Last ? (homeReady ? NagiScreen.Home : NagiScreen.Library)
                : Destination(settings, visible, false, homeReady);

        public static readonly Widget[] Catalog = (Widget[])Enum.GetValues(typeof(Widget));

        public static List<HubSlot> Preset(HubPreset preset, string custom = null)
        {
            switch (preset)
            {
                case HubPreset.Minimal: return Make(Widget.Continue, Widget.Suggestion, Widget.Friends);
                case HubPreset.Social: return Make(Widget.Continue, Widget.Friends, Widget.Voice, Widget.Messages, Widget.Together);
                case HubPreset.Completionist: return Make(Widget.Continue, Widget.Almost, Widget.Latest, Widget.Week, Widget.Short, Widget.Suggestion);
                case HubPreset.Balanced: return Make(Catalog.Take(8).ToArray());
                default:
                    var slots = new List<HubSlot>();
                    foreach (var pair in (custom ?? "").Split(','))
                    {
                        var parts = pair.Split(':');
                        if (!Enum.TryParse(parts[0], out Widget id) || id.ToString() != parts[0] ||
                            !Catalog.Contains(id) || slots.Any(s => s.Id == id)) continue;
                        if (parts.Length != 2 || !Enum.TryParse(parts[1], out CoverSize size) ||
                            !Enum.IsDefined(typeof(CoverSize), size)) size = CoverSize.Medium;
                        slots.Add(new HubSlot(id, size));
                    }
                    return slots.Count > 0 ? slots : Make(Catalog.Take(5).ToArray());
            }
        }

        private static List<HubSlot> Make(params Widget[] ids) => ids.Select((id, i) =>
            new HubSlot(id, id == Widget.Continue ? CoverSize.Large : i >= 5 ? CoverSize.Small : CoverSize.Medium)).ToList();
    }
}
