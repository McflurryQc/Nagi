using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

// Words is one language for the whole process, so tests that switch it must not run beside the others.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Nagi.Core.Tests
{
    [Collection("Words")]
    public class TranslationTests : IDisposable
    {
        // Phrases that reach Words.Say through a variable, a constant or an enum name rather than a literal in the call.
        private static readonly string[] Indirect =
        {
            "PlayStation", "Sega",
            "Choose", "Veil", "Shuffle my wallpapers", "Low", "Normal", "High",
            "Wallpaper behind the logo", "Show your wallpaper behind the start-up logo.", "Use",
            "Display game art full screen", "Fill the screen with the selected game's artwork.",
            "General",
            "Language",
            "Choose the language Playnite uses.",
            "Start with Windows",
            "Launch Playnite when you sign in to Windows.",
            "Open in fullscreen",
            "Start Playnite in fullscreen mode.",
            "After a game closes",
            "Choose what Playnite does when you leave a game.",
            "Check for Playnite updates",
            "How often Playnite checks for a new version.",
            "Check for add-on updates",
            "How often Playnite checks installed add-ons for updates.",
            "Check for library updates",
            "How often Playnite refreshes your libraries.",
            "Display",
            "Screen",
            "Choose the display for fullscreen mode.",
            "Hide the mouse pointer",
            "Hide the pointer while browsing in fullscreen.",
            "Minimize when a game starts",
            "Minimize Playnite while your game opens.",
            "Audio",
            "Interface sounds",
            "Set the volume of Playnite’s interface sounds.",
            "Background music",
            "Set the volume of Playnite’s background music.",
            "Quiet in the background",
            "Mute Playnite when another window is active.",
            "Controller",
            "Guide brings Playnite up",
            "Bring Playnite to the front with the Guide button.",
            "Only when no game runs",
            "Ignore Guide while a game is running.",
            "Guide opens fullscreen from desktop mode",
            "Switch from desktop to fullscreen with Guide.",
            "Library",
            "Download metadata on import",
            "Fetch game details when importing games.",
            "Measure install sizes on update",
            "Measure installed games when refreshing libraries.",
            "Automatic backups",
            "Automatic",
            "Back up your Playnite data automatically.",
            "Backup frequency",
            "Choose how often Playnite creates a backup.",
            "Do nothing",
            "Show Playnite",
            "Show for games launched here",
            "Exit Playnite",
            "Every startup",
            "Once a day",
            "Once a week",
            "Manually",
            "Main display",
            "Restart now",
            RunningViewModel.ReturnLabel, RunningViewModel.BackLabel, RunningViewModel.CancelLabel,
            "Use Steam avatar and name", "Use your Steam picture and display name for this profile.",
            "Show Steam status ring", "Show your Steam status around your profile icon in the top bar and Quick menu.",
            SessionText.CloseLabel, SessionText.PlayAgainLabel, ProfileText.NotPlayed, SettingsCatalog.Thanks,
            SettingsCatalog.SquareTilesNeedAKey, "Key added", "Using the SteamGridDB add-on's key", "No key",
            "Main story", "+ Extras", "Completionist", "main", "extras", "completionist", "finish the main story", "finish Extras",
            "Developer", "Publisher", "Released", "Genres", "Developers", "Publishers", "Features", "Platforms", "Library",
            "Tabs", "View", "Nagi's", "Playnite's presets",
            "Play", "Resume", "Install", "Details", HintSets.GameSettings,
            "Sets Home's shelves and Library's filters. Playnite's presets are those marked 'Show in fullscreen'.",
            "Recent", "Installed", "Favorites", "Unplayed", "Your library is empty.", "No games are installed.",
            "No favorites yet. Mark a game as a favorite in its game menu.", "You have played every game.", "No games match this filter.",
            "All", "Your library is empty", "Nothing installed", "No favorites yet", "You have played every game", "Nothing matches this filter",
            "Home", "Not a SteamGridDB key", "Checking…", "Key not accepted", "SteamGridDB could not be reached",
            "Music", "Themes", "Edit profile", "Palette, accent, corners", "Update library", "Find new and removed games", "Pause", "Track",
            "Switch profile", "Return to game", "Close game", "Volume", "Output", "Nagi settings", "Look, screens, controls",
            "Playnite settings", "Audio, input, libraries", "Sleep", "Restart", "Shut down", "Desktop", "Exit Playnite", "Cancel", "Exit stream", "OK",
            "Open game page", "Open Store page", "Installed [game]", "Mute", "Unmute", "Invisible", "Not signed in", "Sign out", "Reply", "Other shops", "Keyshops", "Lowest ever",
            "Streaming", "Connection", "Setup needed",
            "Checking Vibepollo…", "Not streaming", "Multiple devices connected", "Streaming device could not be identified",
            "Vibepollo rejected the token", "Vibepollo certificate needs checking", "Vibepollo client list could not be read",
            "Vibepollo is unavailable", "Now", "Device preferences", "Stream look", "Use Performance mode while this device is streaming.",
            "Use this cover size in Library while this device is streaming.", "Sign in this profile when Playnite starts while this device is streaming.", "Ask", "Profile", "As in Library settings",
            "Vibepollo token", "HTTPS port", "Vibepollo's local HTTPS port.",
            "An API token with GET access to /api/clients/list and POST access to /api/apps/close.", "No token",
            "Create an API token in Vibepollo's web UI, then enter it in Vibepollo token below.", "Enter a new token in Vibepollo token below.",
            "Enter the token again in Vibepollo token below to check Vibepollo's certificate.", "Not a Vibepollo token", "Not a port number",
            "Certificate not trusted", "Nagi could not save the Vibepollo connection."
        };

        public void Dispose() => Words.Use("en");

        [Fact]
        public void EveryPhraseHasAFrenchEntryWithTheSamePlaceholders()
        {
            var french = Words.Load(Words.Read("fr"));
            var wanted = Phrases();
            var missing = wanted.Where(p => !french.ContainsKey(p)).ToList();
            Assert.True(missing.Count == 0, "No French for:\n" + string.Join("\n", missing));

            var mismatched = french.Where(p => !Placeholders(p.Key).SetEquals(Placeholders(p.Value))).Select(p => p.Key).ToList();
            Assert.True(mismatched.Count == 0, "Placeholders differ for:\n" + string.Join("\n", mismatched));

            var unformattable = french.Where(p => Placeholders(p.Key).Count > 0 && !Formats(p.Value)).Select(p => p.Value).ToList();
            Assert.True(unformattable.Count == 0, "Not a valid format:\n" + string.Join("\n", unformattable));

            var stale = french.Keys.Where(k => !wanted.Contains(k)).ToList();
            Assert.True(stale.Count == 0, "No longer used:\n" + string.Join("\n", stale));
        }

        [Fact]
        public void PlayniteFrenchMeansFrenchAndEverythingElseEnglish()
        {
            Assert.Equal("fr", Words.LanguageFor("fr_FR"));
            Assert.Equal("fr", Words.LanguageFor("fr_CA"));
            Assert.Equal("en", Words.LanguageFor("english"));
            Assert.Equal("en", Words.LanguageFor("de_DE"));
            Assert.Equal("en", Words.LanguageFor(null));
        }

        [Fact]
        public void FrenchFactsCountsAndDates()
        {
            Words.Use("fr");
            var now = new DateTime(2026, 12, 3, 20, 0, 0);
            Assert.Equal("30 min de jeu · Dernière partie hier", MetaText.For(1800, now.AddDays(-1), null, now));
            Assert.Equal("48,7 k", PlayerCountText.Compact(48700));
            Assert.Equal("jeu. 3 décembre", QuickMenuText.DateText(now));
            Assert.Equal("Apparence", SettingsCatalog.Build(new Palette[0]).First().Name);
            Assert.Equal("Retour", HintSets.For(HintPlace.LibrarySort, ButtonStyle.Xbox)[1].Label);
        }

        [Fact]
        public void APhraseWithoutTranslationStaysEnglish()
        {
            Words.Use("fr");
            Assert.Equal("Hollow Knight", Words.Say("Hollow Knight"));
            Words.Use("en");
            Assert.Equal("Last played {0}", Words.Say("Last played {0}"));
        }

        private static readonly Regex NumberFormat = new Regex("^[0#.,]+$");

        private static HashSet<string> Phrases()
        {
            var phrases = new HashSet<string>(Indirect.Concat(ChatText.Replies).Concat(TrophyOrders.Labels).Concat(TrophyListing.Shows).Concat(TrophyListing.Orders).Concat(TrophyListing.GradeNames));
            foreach (var file in Directory.GetFiles(Path.Combine(RepoFolder(), "NagiCore"), "*.cs"))
            {
                foreach (var literal in LiteralsInCalls(File.ReadAllText(file), "Words.Say(", "Words.Count("))
                {
                    if (!NumberFormat.IsMatch(literal)) phrases.Add(literal);
                }
            }

            foreach (var group in SettingsCatalog.Build(new Palette[0]))
            {
                phrases.Add(group.Key);
                foreach (var row in group.Rows)
                {
                    phrases.Add(row.Key);
                    if (row.Description.Length > 0) phrases.Add(row.Description);
                    foreach (var option in row.Options) phrases.Add(option.Key);
                }
            }

            phrases.Add("On");
            phrases.Add("Off");
            foreach (var option in SettingsCatalog.Accents) phrases.Add(option.Key);
            foreach (HintPlace place in Enum.GetValues(typeof(HintPlace)))
            {
                foreach (var reset in new[] { false, true })
                {
                    foreach (var hint in HintSets.For(place, ButtonStyle.Xbox, reset)) phrases.Add(hint.English);
                }
            }

            foreach (var mode in PlayersText.ModeLabels) phrases.Add(mode);
            foreach (var tab in StoreTabs.All)
            {
                phrases.Add(tab);
                foreach (var row in StoreTabs.Rows(tab, null, StoreCurrencies.All[0]).Where(r => r.Key != "cheap" && !r.IsGenre)) phrases.Add(row.Title);
            }

            foreach (var genre in StoreTabs.Genres) phrases.Add(genre.Name);
            foreach (var currency in StoreCurrencies.All) phrases.Add(currency.CurrencyName);
            foreach (StoreMainButton button in Enum.GetValues(typeof(StoreMainButton))) phrases.Add(StorePageText.English(button));
            phrases.UnionWith(StorePageText.ReviewLabels);
            foreach (PriceVerdict verdict in Enum.GetValues(typeof(PriceVerdict))) phrases.Add(PriceVerdicts.English(verdict));
            var constants = File.ReadAllText(Path.Combine(RepoFolder(), "theme", "Constants.xaml"));
            foreach (Match match in Regex.Matches(constants, "x:Key=\"NagiSay\\w+\">([^<]*)<"))
            {
                phrases.Add(System.Net.WebUtility.HtmlDecode(match.Groups[1].Value));
            }

            phrases.Remove("");
            phrases.Remove(null);
            return phrases;
        }

        // Every string literal inside the parentheses of the named calls, nested ones included.
        private static IEnumerable<string> LiteralsInCalls(string source, params string[] calls)
        {
            foreach (var call in calls)
            {
                for (var at = source.IndexOf(call, StringComparison.Ordinal); at >= 0; at = source.IndexOf(call, at + 1, StringComparison.Ordinal))
                {
                    var depth = 1;
                    for (var i = at + call.Length; i < source.Length && depth > 0; i++)
                    {
                        var c = source[i];
                        if (c == '(') depth++;
                        else if (c == ')') depth--;
                        else if (c == '"' && source[i - 1] != '\'')
                        {
                            var text = new StringBuilder();
                            for (i++; i < source.Length && source[i] != '"'; i++)
                            {
                                if (source[i] == '\\' && i + 1 < source.Length) text.Append(source[++i]);
                                else text.Append(source[i]);
                            }

                            yield return text.ToString();
                        }
                    }
                }
            }
        }

        private static bool Formats(string text)
        {
            try
            {
                string.Format(text, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private static HashSet<string> Placeholders(string text) =>
            new HashSet<string>(Regex.Matches(text, "\\{\\d+[^}]*\\}").Cast<Match>().Select(m => m.Value));

        private static string RepoFolder()
        {
            for (var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "NagiCore")) && Directory.Exists(Path.Combine(dir.FullName, "theme"))) return dir.FullName;
            }

            throw new DirectoryNotFoundException("No repository above the test output.");
        }
    }
}
