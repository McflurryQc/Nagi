using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Nagi.Core
{
    internal sealed class GuideRow
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string Detail { get; set; }
        public string Value { get; set; }
        public Geometry Icon { get; set; }
        public ImageSource Picture { get; set; }
        public ImageSource Badge { get; set; }
        public bool Selected { get; set; }
        public bool Primary { get; set; }
        public bool Checked { get; set; }
        public bool? Toggle { get; set; }
        public int Diagram { get; set; }
        public int Level { get; set; } = -1;
        public double Fill => Math.Max(0, Math.Min(100, Level)) / 100.0;
        public PointCollection Graph { get; set; }
        public ICommand Click { get; set; }
        public ICommand Previous { get; set; }
        public ICommand Next { get; set; }
        public bool StackValue { get; set; }
        public bool PreviewArrows { get; set; }
        public Visibility Arrows => Previous == null && !PreviewArrows ? Visibility.Collapsed : Visibility.Visible;
        public Visibility Meter => Level < 0 ? Visibility.Collapsed : Visibility.Visible;
        public Visibility HasDetail => string.IsNullOrEmpty(Detail) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility HasIcon => Icon == null && Badge == null ? Visibility.Collapsed : Visibility.Visible;
        public Visibility HasDiagram => Diagram > 0 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility HasToggle => Toggle.HasValue ? Visibility.Visible : Visibility.Collapsed;
        public IEnumerable<int> Blocks => Enumerable.Range(0, Diagram);
    }

    internal sealed class GuidePanel
    {
        public string Profile { get; }
        public string Initial => string.IsNullOrWhiteSpace(Profile) ? "" : System.Globalization.StringInfo.GetNextTextElement(Profile);
        public ImageSource Avatar { get; set; }
        public ICommand GoBack { get; set; }
        public string Back => Words.Say("NagiCoreTextBack");
        public Visibility BackVisibility => GoBack == null ? Visibility.Collapsed : Visibility.Visible;
        public string Time => Dates.Time(DateTime.Now);
        public double Shade { get; }
        public HorizontalAlignment Side { get; }
        public double Width { get; }
        public double Limit { get; set; } = 812;
        public List<GuideRow> Rows { get; } = new List<GuideRow>();
        public GuideRow Game { get; private set; }
        public GuideRow Resume { get; private set; }
        public GuideRow Home { get; private set; }
        public Visibility SessionVisibility => Game == null ? Visibility.Collapsed : Visibility.Visible;
        public IEnumerable<GuideRow> Sections => Game == null ? Rows : Rows.Skip(3);
        public List<Hint> Hints { get; } = new List<Hint>();
        public Visibility HintVisibility => Hints.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        public GuidePanel(GuideLayout layout, string profile, bool hints, ButtonStyle? style)
        {
            Profile = profile;
            Width = layout.Width * 19.2;
            Shade = layout.Opacity / 100.0;
            Side = layout.Left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            if (hints)
            {
                Hints.Add(new Hint(ButtonLabels.For(PadButton.A, style), "NagiCoreTextSelect"));
                Hints.Add(new Hint(ButtonLabels.For(PadButton.B, style), "NagiCoreTextClose"));
            }
        }

        internal static MediaTrack AvailableTrack(MediaTrack track) =>
            string.IsNullOrWhiteSpace(track?.Title) ? null : track;

        public static readonly string[] Labels = { "NagiCoreTextGuideSession", "NagiCoreTextAudio", "NagiCoreTextAchievements", "NagiCoreTextGuideDiscord",
            "NagiCoreTextGuidePerformance", "NagiCoreTextCaptures", "NagiCoreTextGuideMessages" };
        // The same Lucide icons as the Hub's widgets, never an icon font.
        private static readonly string[] Icons = { "Gamepad2", "Volume2", "Trophy", "Headphones", "ChartColumns", "Film", "MessageCircle" };

        internal static Geometry SectionIcon(GuideSection id) => Glyph(Icons[(int)id]);

        private static Geometry Glyph(string name) => Application.Current?.TryFindResource("NagiIcon" + name) as Geometry;

        public void Session(string title, string status, ImageSource art)
        {
            Game = new GuideRow { Id = "game", Label = title, Detail = status, Picture = art };
            Resume = new GuideRow { Id = "resume", Primary = true, Label = Words.Say("NagiCoreTextGuideResume") };
            Home = new GuideRow { Id = "home", Label = Words.Say("NagiCoreTextHome") };
            Rows.Add(Game);
            Rows.Add(Resume);
            Rows.Add(Home);
        }

        public void Audio(QuickSound sound, MediaTrack track, int choice, bool small)
        {
            if (sound.Available)
            {
                Rows.Add(new GuideRow { Id = "volume", Icon = SectionIcon(GuideSection.Audio), Label = Words.Say("NagiCoreTextVolume"),
                    Level = sound.Volume, Value = sound.VolumeValue });
                if (sound.Outputs.Count > 0)
                    Rows.Add(new GuideRow { Id = "output", Icon = Glyph("Headphones"), Label = sound.OutputName,
                        Detail = small ? null : sound.OutputDetail });
            }
            Rows.Add(new GuideRow { Id = "media", StackValue = Width < 600, Icon = Glyph("Music"),
                Label = string.IsNullOrWhiteSpace(track?.Title) ? Words.Say("NagiCoreTextNothingPlaying") : track.Title, Detail = small ? null : track?.Artist,
                Value = track == null ? "◀   ▷   ▶" : Words.Say(choice == 0 ? "NagiCoreTextGuidePrevious" :
                    choice == 2 ? "NagiCoreTextNext" : track.Playing ? "NagiCoreTextPause" : "NagiCoreTextMediaPlay") });
        }

        public GuideRow Section(GuideCard card, string detail, string value = null)
        {
            var row = new GuideRow { Id = card.Id.ToString(), Label = Words.Say(Labels[(int)card.Id]),
                Icon = SectionIcon(card.Id), StackValue = Width < 600 && value != null, Detail = card.Size == GuideSize.Small && value != null ? null : detail, Value = value };
            Rows.Add(row);
            return row;
        }

        public static GuidePanel Example(GuideLayout layout, string profile, GuideSection? focused, bool hints,
            ButtonStyle? style, ImageSource image)
        {
            var panel = new GuidePanel(layout, profile, hints, style);
            foreach (var card in layout.Cards.Where(c => c.Enabled))
            {
                int first = panel.Rows.Count;
                switch (card.Id)
                {
                    case GuideSection.Session:
                        panel.Session(Words.Say("NagiCoreTextGuideExample"), QuickMenuText.RunningStatus(PauseState.Paused,
                            TimeSpan.FromMinutes(72)), image);
                        break;
                    case GuideSection.Audio:
                        var sound = new QuickSound();
                        sound.Show(new AudioState { Id = "1", Name = Words.Say("NagiCoreTextGuideOutput"), Volume = 68 },
                            new[] { new AudioOutput("1", Words.Say("NagiCoreTextGuideOutput")) });
                        panel.Audio(sound, null, 1, card.Size == GuideSize.Small);
                        break;
                    case GuideSection.Achievements:
                        var goal = panel.Section(card, Words.Say("NagiCoreTextGuideGoal"), "24 / 63");
                        goal.Level = 38;
                        if (card.Size == GuideSize.Large) goal.Picture = image;
                        break;
                    case GuideSection.Discord:
                        panel.Section(card, Words.Say("NagiCoreTextDiscordCallDetail", Words.Say("NagiCoreTextGuideRoom"), 3), Words.Say("NagiCoreTextDiscordMute"));
                        break;
                    case GuideSection.Performance:
                        var stats = panel.Section(card, Words.Say("NagiCoreTextGuideStats", 42, 9), Words.Say("NagiCoreTextGuideFrames", 60));
                        if (card.Size == GuideSize.Large) stats.Graph = new PointCollection
                        { new Point(0, 8), new Point(24, 4), new Point(40, 7), new Point(56, 3), new Point(80, 8), new Point(98, 6) };
                        break;
                    case GuideSection.Captures:
                        var capture = panel.Section(card, "16:12");
                        if (card.Size == GuideSize.Large) capture.Picture = image;
                        else if (card.Size == GuideSize.Medium) capture.Badge = image;
                        break;
                    case GuideSection.Messages:
                        panel.Section(card, Words.Say("NagiCoreTextGuideUnread", "Alex", 2));
                        break;
                }
                for (int i = first; i < panel.Rows.Count; i++)
                {
                    var row = panel.Rows[i];
                    row.PreviewArrows = row.Id == "volume" || row.Id == "output" || row.Id == "Discord";
                }
                if (focused == card.Id || (!focused.HasValue && first == 0))
                    panel.Rows[first == 0 ? 1 : first].Selected = true;
            }
            return panel;
        }
    }
}
