using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Windows.Media;
using Playnite.SDK;

namespace Nagi.Core
{
    // Home's trophies item: "38 / 49" and a ring that much full.
    public sealed class TrophyCount
    {
        // The ring is a 26 px circle with a 4 px stroke; a stroke's dashes are measured in stroke widths.
        public const double RingSize = 26;
        public const double RingThickness = 4;

        public TrophyCount(int unlocked, int total)
        {
            Unlocked = unlocked;
            Total = total;
            Text = unlocked + " / " + total;
            Fraction = total > 0 ? Math.Min(1.0, (double)unlocked / total) : 0;
            RingDash = DashFor(Fraction);
        }

        public int Unlocked { get; }

        public int Total { get; }

        public string Text { get; }

        public double Fraction { get; }

        public bool IsComplete => Total > 0 && Unlocked >= Total;

        public DoubleCollection RingDash { get; }

        public static DoubleCollection DashFor(double fraction, double size = RingSize, double thickness = RingThickness)
        {
            var around = Math.PI * (size - thickness) / thickness;
            var dash = new DoubleCollection { fraction * around, around };
            dash.Freeze();
            return dash;
        }
    }

    // Reads Playnite Achievements through its own data service, as its screens do. Its types are not referenced, so a
    // missing or changed add-on only hides the trophies item.
    public sealed class AchievementsReader
    {
        private const string PluginType = "PlayniteAchievements.PlayniteAchievementsPlugin";

        private readonly object service;
        private readonly MethodInfo byGuid;
        private readonly MethodInfo byText;

        private AchievementsReader(object service)
        {
            this.service = service;
            byGuid = service.GetType().GetMethod("GetVisibleGameAchievementData", new[] { typeof(Guid) });
            byText = service.GetType().GetMethod("GetVisibleGameAchievementData", new[] { typeof(string) });
        }

        public static AchievementsReader Find(IPlayniteAPI api)
        {
            try
            {
                var plugin = api.Addons.Plugins.FirstOrDefault(p => p.GetType().FullName == PluginType);
                var service = plugin?.GetType().GetProperty("AchievementDataService")?.GetValue(plugin, null);
                var reader = service == null ? null : new AchievementsReader(service);
                if (reader != null && reader.byGuid == null && reader.byText == null) reader = null;
                NagiLog.Info(reader != null ? "Achievements: reading Playnite Achievements"
                    : plugin == null ? "Achievements: Playnite Achievements is not installed" : "Achievements: this Playnite Achievements has no data service Nagi knows");
                return reader;
            }
            catch (Exception e)
            {
                NagiLog.Error("Achievements: could not reach Playnite Achievements", e);
                return null;
            }
        }

        // Safe off the UI thread; null when the add-on has nothing for the game.
        public TrophyCount Read(Guid gameId)
        {
            try
            {
                var data = byGuid != null ? byGuid.Invoke(service, new object[] { gameId }) : byText.Invoke(service, new object[] { gameId.ToString() });
                if (!(data?.GetType().GetProperty("Achievements")?.GetValue(data, null) is IEnumerable items)) return null;
                int total = 0, unlocked = 0;
                foreach (var item in items)
                {
                    total++;
                    if (Equals(item.GetType().GetProperty("Unlocked")?.GetValue(item, null), true)) unlocked++;
                }

                return total > 0 ? new TrophyCount(unlocked, total) : null;
            }
            catch (Exception e)
            {
                NagiLog.Error("Achievements: reading " + gameId + " failed", e.InnerException ?? e);
                return null;
            }
        }
    }
}
