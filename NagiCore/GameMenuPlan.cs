using System;
using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    public enum GameMenuRole
    {
        Other, Play, Install, Achievements, Completion, Favorite, Hidden, Hdr,
        EditFields, EditImages, ScreenshotSource, ManageTrailer, Extensions, Remove, Uninstall, MusicInfoCard, Pin, ManageCollections, NeverPause
    }

    public static class GameMenuRoles
    {
        private static readonly Dictionary<string, GameMenuRole> ByTemplate = new Dictionary<string, GameMenuRole>
        {
            ["GameMenuPlayButtonTemplate"] = GameMenuRole.Play,
            ["GameMenuInstallButtonTemplate"] = GameMenuRole.Install,
            ["NagiGameMenuAchievementsTemplate"] = GameMenuRole.Achievements,
            ["GameMenuFavoriesButtonTemplate"] = GameMenuRole.Favorite,
            ["GameMenuVisibilityButtonTemplate"] = GameMenuRole.Hidden,
            ["GameMenuHdrButtonTemplate"] = GameMenuRole.Hdr,
            ["GameMenuSetFieldsTemplate"] = GameMenuRole.EditFields,
            ["NagiEditImagesMenuTemplate"] = GameMenuRole.EditImages,
            [ScreenshotSourceMenu.ParentRowTemplate] = GameMenuRole.ScreenshotSource,
            [ManageTrailerMenu.ParentRowTemplate] = GameMenuRole.ManageTrailer,
            ["GameMenuExtensionsTemplate"] = GameMenuRole.Extensions,
            ["GameMenuRemoveButtonTemplate"] = GameMenuRole.Remove,
            ["GameMenuUninstallButtonTemplate"] = GameMenuRole.Uninstall,
        };

        public static IEnumerable<string> TemplateKeys => ByTemplate.Keys;

        public static GameMenuRole Of(string templateKey) =>
            templateKey != null && ByTemplate.TryGetValue(templateKey, out var role) ? role : GameMenuRole.Other;

        internal static bool StaysInPanel(GameMenuRole role) =>
            IsToggle(role) || role == GameMenuRole.Completion || role == GameMenuRole.Pin ||
            role == GameMenuRole.ScreenshotSource || role == GameMenuRole.ManageTrailer;

        public static bool IsToggle(GameMenuRole role) =>
            role == GameMenuRole.Favorite || role == GameMenuRole.Hidden ||
            role == GameMenuRole.Hdr || role == GameMenuRole.NeverPause;
    }

    // Game settings' groups, top to bottom. Each line is one row of focus: the tiles, toggles and the destructive pair
    // sit side by side, every list item has a line of its own.
    public sealed class GameMenuPlan<T>
    {
        public T Primary { get; internal set; }
        public bool HasPrimary { get; internal set; }
        public IReadOnlyList<T> Tiles { get; internal set; }
        public IReadOnlyList<T> Toggles { get; internal set; }
        public IReadOnlyList<T> List { get; internal set; }
        public IReadOnlyList<T> Danger { get; internal set; }

        public IReadOnlyList<IReadOnlyList<T>> Lines
        {
            get
            {
                var lines = new List<IReadOnlyList<T>>();
                if (HasPrimary) lines.Add(new[] { Primary });
                if (Tiles.Count > 0) lines.Add(Tiles);
                if (Toggles.Count > 0) lines.Add(Toggles);
                lines.AddRange(List.Select(item => (IReadOnlyList<T>)new[] { item }));
                if (Danger.Count > 0) lines.Add(Danger);
                return lines;
            }
        }
    }

    public static class GameMenuPlan
    {
        private static readonly GameMenuRole[] ListOrder =
        {
            GameMenuRole.Pin, GameMenuRole.ManageCollections,
            GameMenuRole.EditFields, GameMenuRole.EditImages, GameMenuRole.MusicInfoCard,
            GameMenuRole.ScreenshotSource, GameMenuRole.ManageTrailer, GameMenuRole.Extensions
        };

        // Items Nagi does not recognise keep Playnite's order. Those Playnite lists before its first editing or
        // destructive item (custom play actions sit next to Play) open the list; the rest close it.
        public static GameMenuPlan<T> Arrange<T>(IReadOnlyList<T> items, Func<T, GameMenuRole> roleOf)
        {
            var roles = items.Select(roleOf).ToList();
            var plan = new GameMenuPlan<T>();
            var primary = roles.FindIndex(role => role == GameMenuRole.Play);
            if (primary < 0) primary = roles.FindIndex(role => role == GameMenuRole.Install);
            if (primary >= 0)
            {
                plan.Primary = items[primary];
                plan.HasPrimary = true;
            }

            var used = new HashSet<int>();
            if (primary >= 0) used.Add(primary);
            IReadOnlyList<T> Pick(params GameMenuRole[] wanted)
            {
                var picked = new List<T>();
                foreach (var role in wanted)
                {
                    var index = -1;
                    for (var i = 0; i < items.Count && index < 0; i++)
                        if (!used.Contains(i) && roles[i] == role) index = i;
                    if (index < 0) continue;
                    used.Add(index);
                    picked.Add(items[index]);
                }
                return picked;
            }

            var hasAchievements = roles.Contains(GameMenuRole.Achievements);
            plan.Tiles = hasAchievements ? Pick(GameMenuRole.Achievements, GameMenuRole.Completion) : Array.Empty<T>();
            var completion = hasAchievements ? Array.Empty<T>() : Pick(GameMenuRole.Completion);
            plan.Toggles = Pick(GameMenuRole.Favorite, GameMenuRole.Hidden, GameMenuRole.Hdr, GameMenuRole.NeverPause);
            plan.Danger = Pick(GameMenuRole.Remove, GameMenuRole.Uninstall);
            var managed = Pick(ListOrder);

            // UniPlaySong can insert its shortcut before custom play actions in the native menu.
            var firstManaged = roles.FindIndex(role => role != GameMenuRole.MusicInfoCard &&
                (ListOrder.Contains(role) || role == GameMenuRole.Remove || role == GameMenuRole.Uninstall));
            var others = Enumerable.Range(0, items.Count).Where(i => !used.Contains(i)).ToList();
            plan.List = completion.Concat(others.Where(i => firstManaged < 0 || i < firstManaged).Select(i => items[i]))
                .Concat(managed)
                .Concat(others.Where(i => firstManaged >= 0 && i > firstManaged).Select(i => items[i]))
                .ToList();
            return plan;
        }
    }

    public struct GameMenuSpot : IEquatable<GameMenuSpot>
    {
        public GameMenuSpot(int line, int index)
        {
            Line = line;
            Index = index;
        }

        public int Line { get; }
        public int Index { get; }

        public bool Equals(GameMenuSpot other) => Line == other.Line && Index == other.Index;
        public override bool Equals(object obj) => obj is GameMenuSpot other && Equals(other);
        public override int GetHashCode() => Line * 31 + Index;
        public override string ToString() => Line + ":" + Index;
    }

    public static class GameMenuNavigation
    {
        // Lines share the panel's width evenly, so an item's centre is its share of the line. Ties go to the left.
        public static GameMenuSpot Move(IReadOnlyList<int> lineSizes, GameMenuSpot from, PadButton button)
        {
            if (lineSizes.Count == 0) return from;
            var line = Math.Max(0, Math.Min(lineSizes.Count - 1, from.Line));
            var index = Math.Max(0, Math.Min(lineSizes[line] - 1, from.Index));
            switch (button)
            {
                case PadButton.Left: return new GameMenuSpot(line, Math.Max(0, index - 1));
                case PadButton.Right: return new GameMenuSpot(line, Math.Min(lineSizes[line] - 1, index + 1));
                case PadButton.Up:
                case PadButton.Down:
                    var next = line + (button == PadButton.Up ? -1 : 1);
                    if (next < 0 || next >= lineSizes.Count) return new GameMenuSpot(line, index);
                    var centre = (index + 0.5) / lineSizes[line];
                    var best = 0;
                    for (var i = 1; i < lineSizes[next]; i++)
                        if (Math.Abs((i + 0.5) / lineSizes[next] - centre) < Math.Abs((best + 0.5) / lineSizes[next] - centre) - 1e-9)
                            best = i;
                    return new GameMenuSpot(next, best);
                default:
                    return new GameMenuSpot(line, index);
            }
        }
    }

    public sealed class GameMenuRow
    {
        public GameMenuRow(GameMenuRole role, string label)
        {
            Role = role;
            Label = label;
        }

        public GameMenuRole Role { get; }
        public string Label { get; }

        // Rows Nagi does not recognise can share a role, so their label tells them apart.
        public bool Matches(GameMenuRole role, string label) =>
            role == Role && (role != GameMenuRole.Other || string.Equals(label, Label, StringComparison.Ordinal));
    }

    // Rows whose follow-up closes Game settings: once it is over, whether backed out of or finished, Game settings
    // opens again on the same row. Play and Install start the game, as do Playnite's own extra play actions;
    // Achievements is a place of its own, and Uninstall hands over to the game's store. Rows from other add-ons open
    // their own windows, which Game settings must not cover. Remove comes back only when the game is still there,
    // which is when its confirmation was cancelled.
    public static class GameMenuReturns
    {
        public static bool Reopens(GameMenuRole role) =>
            role == GameMenuRole.EditFields || role == GameMenuRole.EditImages ||
            role == GameMenuRole.Extensions || role == GameMenuRole.Remove;
    }

    // Rows another add-on puts straight into the menu, known by the assembly that defines their command. A known
    // add-on gets an icon that says what it does; any other gets the add-on puzzle piece.
    public static class GameMenuAddons
    {
        public const string FallbackIcon = "NagiIconPuzzle";
        internal const string MusicInfoCardTitle = "Music Info Card";

        internal static GameMenuRole RoleFor(string owner, string title) =>
            string.Equals(owner, "UniPlaySong", StringComparison.OrdinalIgnoreCase) && title == MusicInfoCardTitle
                ? GameMenuRole.MusicInfoCard : GameMenuRole.Other;

        private static readonly Dictionary<string, string> Icons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["UniPlaySong"] = "NagiIconMusic",
        };

        // Null for Playnite's own rows, such as custom play actions, and when the owner is unknown.
        public static string IconFor(string owner) =>
            string.IsNullOrEmpty(owner) || IsHost(owner) ? null
            : Icons.TryGetValue(owner, out var icon) ? icon : FallbackIcon;

        // Playnite, Nagi Core and the framework: their command types carry another assembly's delegate.
        public static bool IsHost(string assembly) =>
            assembly == "Playnite" || assembly == "NagiCore" || assembly == "mscorlib" || assembly == "WindowsBase" ||
            assembly == "PresentationCore" || assembly == "PresentationFramework" ||
            assembly.StartsWith("Playnite.", StringComparison.Ordinal) || assembly.StartsWith("System", StringComparison.Ordinal);
    }

    public static class GameMenuText
    {
        public static string Details(string source, ulong playtime, bool installed)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(source)) parts.Add(source.Trim());
            if (playtime > 0) parts.Add(MetaText.Duration(playtime));
            parts.Add(Words.Say(installed ? "NagiCoreTextGameStatusInstalled" : "NagiCoreTextNotInstalled"));
            return string.Join(" · ", parts);
        }

        public static string Trophies(int unlocked, int total) =>
            total <= 0 ? null : TrophyText.Number(unlocked) + " / " + TrophyText.Number(total);

        public static string Completion(string status) =>
            string.IsNullOrWhiteSpace(status) ? Words.Say("NagiCoreTextNotSet") : status;
    }
}
