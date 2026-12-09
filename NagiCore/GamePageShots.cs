using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;

namespace Nagi.Core
{
    public enum GamePageZone { Actions, Shots, Viewer }

    public sealed class GamePageShots : Observable
    {
        private readonly ObservableCollection<StoreShot> shots = new ObservableCollection<StoreShot>();
        private GamePageZone zone;
        private bool isLoading;
        private ImageSource viewed;
        private int shotIndex;

        public GamePageShots() => Shots = new ReadOnlyObservableCollection<StoreShot>(shots);

        public string Title => Words.Say("Screenshots");
        public ReadOnlyObservableCollection<StoreShot> Shots { get; }
        public bool HasShots => Shots.Count > 0;
        public bool IsLoading { get => isLoading; internal set => Set(ref isLoading, value); }
        public GamePageZone Zone => zone;
        public bool ViewerOpen => Zone == GamePageZone.Viewer;
        public ImageSource Viewed { get => viewed; internal set => Set(ref viewed, value); }
        public string ViewedCount => ViewerOpen ? (shotIndex + 1) + " / " + Shots.Count : null;

        internal int ShotIndex => shotIndex;
        internal StoreShot FocusedShot => Zone == GamePageZone.Actions ? null : Shots[shotIndex];

        internal static async Task<StoreShot[]> Read(StoreClient client, int? appId, string country)
        {
            if (!appId.HasValue) return Array.Empty<StoreShot>();
            var details = await client.Details(appId.Value, country).ConfigureAwait(false);
            return details?.Screenshots.Select(url => new StoreShot(url)).ToArray() ?? Array.Empty<StoreShot>();
        }

        internal void Show(StoreShot[] found)
        {
            foreach (var shot in found) shots.Add(shot);
            Notify(nameof(HasShots));
            IsLoading = false;
        }

        internal void ReturnToActions() => Select(GamePageZone.Actions, 0);

        internal bool Handle(NagiInput input, Action<int> stepTab)
        {
            var press = input.Kind == InputKind.Press;
            var moves = press || input.Kind == InputKind.Repeat;
            switch (input.Action)
            {
                case NagiAction.MoveDown when Zone == GamePageZone.Actions && HasShots && moves:
                    Select(GamePageZone.Shots, 0);
                    return true;
                case NagiAction.MoveUp when Zone == GamePageZone.Shots && moves:
                    ReturnToActions();
                    return true;
                case NagiAction.MoveLeft when Zone != GamePageZone.Actions && moves:
                case NagiAction.MoveRight when Zone != GamePageZone.Actions && moves:
                    var index = shotIndex + (input.Action == NagiAction.MoveRight ? 1 : -1);
                    Select(Zone, Math.Max(0, Math.Min(Shots.Count - 1, index)));
                    return true;
                case NagiAction.Confirm when Zone != GamePageZone.Actions:
                    if (Zone == GamePageZone.Shots && press) Select(GamePageZone.Viewer, shotIndex);
                    return true;
                case NagiAction.Back when ViewerOpen:
                    if (press) Select(GamePageZone.Shots, shotIndex);
                    return true;
                case NagiAction.PreviousTab when Zone != GamePageZone.Actions && press:
                case NagiAction.NextTab when Zone != GamePageZone.Actions && press:
                    ReturnToActions();
                    stepTab(input.Action == NagiAction.NextTab ? 1 : -1);
                    return true;
                default:
                    return false;
            }
        }

        private void Select(GamePageZone next, int index)
        {
            if (next == zone && index == shotIndex) return;
            var before = FocusedShot;
            if (before != null) before.IsFocused = false;
            shotIndex = index;
            Set(ref zone, next, nameof(Zone));
            var focused = FocusedShot;
            if (focused != null) focused.IsFocused = true;
            Viewed = ViewerOpen ? focused.Picture : null;
            Notify(nameof(ViewerOpen));
            Notify(nameof(ViewedCount));
        }
    }
}
