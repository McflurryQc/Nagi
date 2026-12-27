using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    // Profile files store the numeric IDs. Keep them stable when adding fields or sort choices.
    public enum SmartField { Installation = 0, Playtime = 1, LastPlayed = 2, Completion = 3, Story = 4, Achievements = 5, Added = 6, Feature = 7 }
    public enum SmartSort { LastPlayed = 0, Title = 1, Story = 2 }

    public sealed class SmartRule
    {
        public SmartField Field { get; set; }
        public int Option { get; set; }
        public List<Guid> Mapping { get; set; } = new List<Guid>();

        internal SmartRule Copy() => new SmartRule { Field = Field, Option = Option, Mapping = Mapping.ToList() };
        internal bool NeedsMapping => Field == SmartField.Completion || Field == SmartField.Feature;
        internal int Choices => Field == SmartField.LastPlayed || Field == SmartField.Story ? 3 : 2;

        internal bool Matches(SmartGame g, DateTime today)
        {
            switch (Field)
            {
                case SmartField.Installation: return g.Installed == (Option == 0);
                case SmartField.Playtime: return g.Played == (Option == 1);
                case SmartField.LastPlayed:
                    return g.Last.HasValue && (today.Date - g.Last.Value.Date).Days >= (Option == 0 ? 30 : Option == 1 ? 90 : 180);
                case SmartField.Completion:
                    return Mapping.Count > 0 && g.Status != Guid.Empty &&
                        (Option == 0 ? g.Played && !Mapping.Contains(g.Status) : Mapping.Contains(g.Status));
                case SmartField.Story:
                    return g.Seconds > 0 && g.Seconds < (Option + 1) * 5 * 3600;
                case SmartField.Achievements:
                    return g.Total > 0 && (Option == 0 ? g.Unlocked * 5L >= g.Total * 4L && g.Unlocked < g.Total : g.Unlocked == g.Total);
                case SmartField.Added:
                    return g.Added.HasValue && g.Added.Value.Date <= today.Date &&
                        (today.Date - g.Added.Value.Date).Days < (Option == 0 ? 7 : 30);
                case SmartField.Feature: return Mapping.Any(id => g.Features.Contains(id));
                default: return false;
            }
        }
    }

    public sealed class SmartDefinition
    {
        public int Version { get; set; } = 1;
        public bool Any { get; set; }
        public SmartSort Sort { get; set; } = SmartSort.Title;
        public List<SmartRule> Rules { get; set; } = new List<SmartRule>();

        internal SmartDefinition Copy() => new SmartDefinition { Any = Any, Sort = Sort, Rules = Rules.Select(r => r.Copy()).ToList() };

        internal static SmartDefinition Read(object raw)
        {
            try
            {
                if (!(raw is Dictionary<string, object> record) || !record.ContainsKey("Version")) return null;
                var d = new JavaScriptSerializer().ConvertToType<SmartDefinition>(raw);
                if (d.Version != 1 || !Enum.IsDefined(typeof(SmartSort), d.Sort) || d.Rules == null ||
                    d.Rules.Count == 0 || d.Rules.Any(r => r == null || r.Mapping == null ||
                    !Enum.IsDefined(typeof(SmartField), r.Field) || r.Option < 0 || r.Option >= r.Choices) ||
                    d.Rules.GroupBy(r => r.Field).Any(group => group.Count() > 1)) return null;
                return d;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException ||
                ex is FormatException || ex is InvalidCastException || ex is OverflowException) { return null; }
        }

        internal static SmartDefinition Template(int index)
        {
            var d = new SmartDefinition();
            void Add(SmartField field, int option = 0) => d.Rules.Add(new SmartRule { Field = field, Option = option });
            switch (index)
            {
                case 0: Add(SmartField.Installation); Add(SmartField.Playtime); break;
                case 1: Add(SmartField.Completion); Add(SmartField.LastPlayed, 1); d.Sort = SmartSort.LastPlayed; break;
                case 2: Add(SmartField.Playtime); Add(SmartField.Story); d.Sort = SmartSort.Story; break;
                case 3: Add(SmartField.Achievements); break;
                case 4: Add(SmartField.Added, 1); break;
                case 5: Add(SmartField.Feature); break;
            }
            return d;
        }

        internal List<Guid> Evaluate(IEnumerable<SmartGame> games, DateTime today)
        {
            var matches = games.Where(g => !g.Hidden && Rules.Count > 0 &&
                (Any ? Rules.Any(r => r.Matches(g, today)) : Rules.All(r => r.Matches(g, today))));
            var ordered = Sort == SmartSort.LastPlayed ? matches.OrderByDescending(g => g.Last)
                : Sort == SmartSort.Story ? matches.OrderBy(g => g.Seconds > 0 ? g.Seconds : long.MaxValue)
                : matches.OrderBy(g => 0);
            return ordered.ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.Id)
                .Select(g => g.Id).Distinct().ToList();
        }
    }

    internal sealed class SmartGame
    {
        internal Guid Id, Status;
        internal Guid[] Features;
        internal string Name;
        internal DateTime? Last, Added;
        internal bool Installed, Played, Hidden;
        internal long Seconds;
        internal int Total, Unlocked;

        internal SmartGame(Game game)
        {
            Id = game.Id;
            Name = game.Name;
            Last = game.LastActivity;
            Added = game.Added;
            Status = game.CompletionStatusId;
            Features = game.FeatureIds?.ToArray() ?? Array.Empty<Guid>();
            Installed = game.IsInstalled;
            Played = game.Playtime > 0 || game.PlayCount > 0 || Last.HasValue;
            Hidden = game.Hidden;
        }
    }
}
