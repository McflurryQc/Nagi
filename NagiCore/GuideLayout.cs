using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    public enum GuidePreset { Compact, Balanced, Expanded, Custom }
    internal enum GuideSection { Session, Audio, Achievements, Discord, Performance, Captures, Messages }
    internal enum GuideSize { Small, Medium, Large }

    internal sealed class GuideCard
    {
        public GuideSection Id { get; }
        public bool Enabled { get; }
        public GuideSize Size { get; }

        public GuideCard(GuideSection id, bool enabled, GuideSize size)
        {
            Id = id;
            Enabled = enabled || id == GuideSection.Session;
            Size = Supports(id, size) ? size : DefaultSize(id);
        }

        internal static GuideSize DefaultSize(GuideSection id) =>
            id == GuideSection.Messages ? GuideSize.Small : GuideSize.Medium;

        internal static bool Supports(GuideSection id, GuideSize size)
        {
            if (id == GuideSection.Session || id == GuideSection.Messages) return size == DefaultSize(id);
            return size == GuideSize.Small || size == GuideSize.Medium ||
                (size == GuideSize.Large && (id == GuideSection.Performance ||
                    id == GuideSection.Achievements || id == GuideSection.Captures));
        }
    }

    internal sealed class GuideLayout
    {
        private static readonly GuideSection[] Sections = (GuideSection[])Enum.GetValues(typeof(GuideSection));
        public IReadOnlyList<GuideCard> Cards { get; }
        public bool Left { get; }
        public int Width { get; }
        public int Opacity { get; }

        public GuideLayout(IEnumerable<GuideCard> cards, bool left = false, int width = 35, int opacity = 85)
        {
            var result = new List<GuideCard> { new GuideCard(GuideSection.Session, true, GuideSize.Medium) };
            var seen = new HashSet<GuideSection> { GuideSection.Session };
            foreach (var card in cards)
                if (card != null && Sections.Contains(card.Id) && seen.Add(card.Id)) result.Add(card);
            foreach (var id in Sections)
                if (seen.Add(id)) result.Add(new GuideCard(id, false, GuideCard.DefaultSize(id)));
            Cards = result.AsReadOnly();
            Left = left;
            Width = Step(width, 25, 40);
            Opacity = Step(opacity, 60, 100);
        }

        private static int Step(int value, int min, int max) => (Math.Max(min, Math.Min(max, value)) + 2) / 5 * 5;

        public static GuideLayout Template(GuidePreset preset)
        {
            var balanced = preset == GuidePreset.Balanced || preset == GuidePreset.Expanded;
            return new GuideLayout(Sections.Select(id => new GuideCard(id,
                id == GuideSection.Audio || (balanced && (id == GuideSection.Achievements || id == GuideSection.Discord)) ||
                (preset == GuidePreset.Expanded && id == GuideSection.Performance), GuideCard.DefaultSize(id))));
        }

        private sealed class SavedCard
        {
            public string Id { get; set; }
            public bool Enabled { get; set; }
            public string Size { get; set; }
        }

        private sealed class Snapshot
        {
            public bool Left { get; set; }
            public int Width { get; set; } = 35;
            public int Opacity { get; set; } = 85;
            public SavedCard[] Cards { get; set; }
        }

        // Draft comparisons need a stable key order across serializer and reflection caches.
        public string Encode() => new JavaScriptSerializer().Serialize(new SortedDictionary<string, object>(StringComparer.Ordinal)
        {
            [nameof(Left)] = Left,
            [nameof(Width)] = Width,
            [nameof(Opacity)] = Opacity,
            [nameof(Cards)] = Cards.Select(c => new SortedDictionary<string, object>(StringComparer.Ordinal)
            {
                [nameof(c.Id)] = c.Id.ToString(),
                [nameof(c.Enabled)] = c.Enabled,
                [nameof(c.Size)] = c.Size.ToString()
            }).ToArray()
        });

        public static GuideLayout Decode(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 16384) return null;
            try
            {
                var data = new JavaScriptSerializer { RecursionLimit = 8 }.Deserialize<Snapshot>(text);
                if (data?.Cards == null) return null;
                var cards = new List<GuideCard>();
                foreach (var card in data.Cards)
                {
                    if (card?.Id == null || !Enum.TryParse(card.Id, out GuideSection id) ||
                        !Sections.Contains(id) || id.ToString() != card.Id) continue;
                    if (!Enum.TryParse(card.Size, out GuideSize size) || size.ToString() != card.Size)
                        size = GuideCard.DefaultSize(id);
                    cards.Add(new GuideCard(id, card.Enabled, size));
                }
                return cards.Count == 0 ? null : new GuideLayout(cards, data.Left, data.Width, data.Opacity);
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException ||
                e is FormatException || e is OverflowException || e is InvalidCastException ||
                e.InnerException is FormatException || e.InnerException is OverflowException)
            {
                return null;
            }
        }
    }

    internal sealed class GuideDraft
    {
        private readonly SettingsStore store;
        private readonly string profile;
        private readonly GuidePreset original;
        private readonly string saved;
        private GuideLayout custom;
        public GuidePreset Preset { get; private set; }
        public GuideLayout Layout { get; private set; }
        public bool Dirty => original != Preset || saved != (custom?.Encode() ?? "");

        public GuideDraft(SettingsStore store)
        {
            this.store = store;
            profile = store.FilePath;
            custom = GuideLayout.Decode(store.Current.CustomGuide);
            saved = custom?.Encode() ?? "";
            original = store.Current.GuidePreset;
            Select(original);
        }

        public GuideLayout Preview(GuidePreset preset) =>
            preset == GuidePreset.Custom && custom != null ? custom : GuideLayout.Template(preset);

        public void Select(GuidePreset preset)
        {
            Preset = preset;
            Layout = Preview(preset);
        }

        public bool Edit(GuideLayout next, bool replace = false)
        {
            var text = next.Encode();
            if (text == Layout.Encode()) return true;
            if (Preset != GuidePreset.Custom && custom != null && !replace && custom.Encode() != text) return false;
            Preset = GuidePreset.Custom;
            Layout = custom = next;
            return true;
        }

        public bool Save() => store.FilePath == profile && store.SaveGuide(Preset, custom?.Encode() ?? "");
    }
}
