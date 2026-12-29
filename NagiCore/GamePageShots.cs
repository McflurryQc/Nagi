using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Media;

namespace Nagi.Core
{
    public enum GamePageZone { Actions, Shots, Viewer, Dlc, Similar }

    public static class DlcText
    {
        public static string Title(int shown, int total) => total > shown ? Words.Say("NagiCoreTextDlcTotal", total) : Words.Say("NagiCoreTextDlc");
    }

    // Overview's DLC row, under the media row: Store tiles for the game's Steam DLC.
    public sealed class GamePageDlc : Observable
    {
        private IReadOnlyList<StoreTile> tiles = new StoreTile[0];
        private DlcRead shown;
        private int total;
        private bool active;

        public IReadOnlyList<StoreTile> Tiles => tiles;
        public string Title => DlcText.Title(tiles.Count, total);
        public bool HasDlc => tiles.Count > 0;

        // The Store tile's focus ring shows only while its row is the one focused.
        public bool Active { get => active; internal set => Set(ref active, value); }

        // The same answer again (the page rebuilt for a metadata change) keeps its tiles and their pictures.
        internal void Show(DlcRead read)
        {
            if (read == shown) return;
            shown = read;
            tiles = read.Items.Select(game => new StoreTile(game, false)).ToList();
            total = read.Total;
            Notify(nameof(Tiles));
            Notify(nameof(Title));
            Notify(nameof(HasDlc));
        }
    }

    public sealed class GamePageShots : Observable
    {
        private readonly ObservableCollection<StoreShot> shots = new ObservableCollection<StoreShot>();
        private GamePageZone zone;
        private bool isLoading;
        private ImageSource viewed;
        private int shotIndex;
        private int dlcIndex;
        private int returnShot;
        private ImageSource trailerPicture;

        public GamePageShots() => Shots = new ReadOnlyObservableCollection<StoreShot>(shots);

        public GamePageDlc Dlc { get; } = new GamePageDlc();

        public string Title => HasTrailer ? Words.Say("NagiCoreTextMedia") : Words.Say("NagiCoreTextScreenshots");
        public ReadOnlyObservableCollection<StoreShot> Shots { get; }
        public bool HasShots => Shots.Count > 0;
        public bool HasTrailer => TrailerPath != null;
        public bool HasMedia => HasTrailer || HasShots;
        public bool TrailerFocused => Zone == GamePageZone.Shots && shotIndex == -1;
        public ImageSource TrailerPicture { get => trailerPicture; internal set => Set(ref trailerPicture, value); }
        public bool IsLoading { get => isLoading; internal set => Set(ref isLoading, value); }
        public GamePageZone Zone => zone;
        public bool ViewerOpen => Zone == GamePageZone.Viewer;
        public ImageSource Viewed { get => viewed; internal set => Set(ref viewed, value); }
        public string ViewedCount => ViewerOpen ? (shotIndex + 1) + " / " + Shots.Count : null;

        public IReadOnlyList<SimilarGame> Similar { get; private set; } = Array.Empty<SimilarGame>();
        public bool HasSimilar => Similar.Count > 0;
        internal int SimilarIndex { get; private set; }
        internal int ReturnShot => returnShot;

        internal void ShowSimilar(SimilarGame[] games)
        {
            var focused = Zone == GamePageZone.Similar ? Similar[SimilarIndex].Id : (Guid?)null;
            Similar = games;
            Notify(nameof(Similar));
            Notify(nameof(HasSimilar));
            if (focused.HasValue) RestoreSimilar(focused.Value, SimilarIndex, returnShot, dlcIndex);
        }

        internal void RestoreSimilar(Guid id, int index, int media, int dlc)
        {
            returnShot = media;
            dlcIndex = dlc;
            if (!HasSimilar)
            {
                PreviousRow();
                return;
            }

            var at = Similar.ToList().FindIndex(game => game.Id == id);
            Select(GamePageZone.Similar, at >= 0 ? at : Math.Min(index, Similar.Count - 1));
        }

        private void PreviousRow()
        {
            if (Dlc.HasDlc) Select(GamePageZone.Dlc, Math.Min(dlcIndex, Dlc.Tiles.Count - 1));
            else if (HasMedia) Select(GamePageZone.Shots, Math.Max(FirstMedia, Math.Min(Shots.Count - 1, returnShot)));
            else ReturnToActions();
        }

        internal int ShotIndex => shotIndex;
        internal int DlcIndex => dlcIndex;
        internal string TrailerPath { get; private set; }
        // The autoplay preview's video, which can be a short clip that never shows as the trailer tile.
        internal string PreviewPath { get; set; }
        internal int TrailerRevision { get; private set; }
        internal StoreShot FocusedShot => (Zone == GamePageZone.Shots || Zone == GamePageZone.Viewer) && shotIndex >= 0 ? Shots[shotIndex] : null;
        internal StoreTile FocusedDlc => Zone == GamePageZone.Dlc && dlcIndex < Dlc.Tiles.Count ? Dlc.Tiles[dlcIndex] : null;

        internal bool SetTrailer(string path, bool replaced = false)
        {
            if (TrailerPath == path && !replaced) return false;
            if (TrailerFocused && path == null) ReturnToActions();
            TrailerPath = path;
            TrailerRevision++;
            TrailerPicture = null;
            Notify(nameof(HasTrailer));
            Notify(nameof(HasMedia));
            Notify(nameof(Title));
            return true;
        }

        // Focus on a DLC tile stays put: Up then lands on the media row as it is by then.
        internal bool BeginLookup(bool loading)
        {
            var restoreFocus = Zone == GamePageZone.Viewer || Zone == GamePageZone.Shots && !TrailerFocused;
            if (restoreFocus) ReturnToActions();
            IsLoading = loading;
            shots.Clear();
            Notify(nameof(HasShots));
            Notify(nameof(HasMedia));
            return restoreFocus;
        }

        internal void Show(StoreShot[] found)
        {
            foreach (var shot in found) shots.Add(shot);
            Notify(nameof(HasShots));
            Notify(nameof(HasMedia));
            IsLoading = false;
        }

        // The DLC row's tiles; focus on the row stays on a tile at the same place, or goes back to the actions.
        internal void ShowDlc(DlcRead read)
        {
            var focused = FocusedDlc;
            if (focused != null) focused.IsFocused = false;
            Dlc.Show(read);
            if (Zone != GamePageZone.Dlc) return;
            if (!Dlc.HasDlc)
            {
                ReturnToActions();
                return;
            }

            dlcIndex = Math.Min(dlcIndex, Dlc.Tiles.Count - 1);
            Dlc.Tiles[dlcIndex].IsFocused = true;
        }

        internal void ReturnToActions() => Select(GamePageZone.Actions, 0);

        internal void FocusTrailer() => Select(GamePageZone.Shots, -1);

        // Back from a DLC's Store page, on the tile it was opened from.
        internal void FocusDlc(int index)
        {
            if (!Dlc.HasDlc) return;
            returnShot = FirstMedia;
            Select(GamePageZone.Dlc, Math.Max(0, Math.Min(Dlc.Tiles.Count - 1, index)));
        }

        private int FirstMedia => HasTrailer ? -1 : 0;

        internal bool Handle(NagiInput input, Action<int> stepTab, Action playTrailer = null, Action<StoreTile> openDlc = null,
            Action<SimilarGame> openSimilar = null, bool oneTab = false)
        {
            var press = input.Kind == InputKind.Press;
            var moves = press || input.Kind == InputKind.Repeat;
            switch (input.Action)
            {
                case NagiAction.MoveDown when Zone == GamePageZone.Actions && HasMedia && moves:
                    Select(GamePageZone.Shots, FirstMedia);
                    return true;
                case NagiAction.MoveDown when (Zone == GamePageZone.Actions && !HasMedia || Zone == GamePageZone.Shots) && Dlc.HasDlc && moves:
                    returnShot = Zone == GamePageZone.Shots ? shotIndex : FirstMedia;
                    Select(GamePageZone.Dlc, 0);
                    return true;
                case NagiAction.MoveDown when HasSimilar && !ViewerOpen && moves:
                    if (Zone == GamePageZone.Similar) return true;
                    if (Zone != GamePageZone.Dlc) returnShot = Zone == GamePageZone.Shots ? shotIndex : FirstMedia;
                    Select(GamePageZone.Similar, 0);
                    return true;
                case NagiAction.MoveUp when Zone == GamePageZone.Similar && moves:
                    PreviousRow();
                    return true;
                case NagiAction.MoveLeft when Zone == GamePageZone.Similar && moves:
                case NagiAction.MoveRight when Zone == GamePageZone.Similar && moves:
                    var next = SimilarIndex + (input.Action == NagiAction.MoveRight ? 1 : -1);
                    Select(Zone, Math.Max(0, Math.Min(Similar.Count - 1, next)));
                    return true;
                case NagiAction.Confirm when Zone == GamePageZone.Similar:
                    if (press) openSimilar?.Invoke(Similar[SimilarIndex]);
                    return true;
                case NagiAction.MoveUp when Zone == GamePageZone.Shots && moves:
                    ReturnToActions();
                    return true;
                case NagiAction.MoveUp when Zone == GamePageZone.Dlc && moves:
                    if (HasMedia) Select(GamePageZone.Shots, Math.Max(FirstMedia, Math.Min(Shots.Count - 1, returnShot)));
                    else ReturnToActions();
                    return true;
                case NagiAction.MoveLeft when Zone == GamePageZone.Dlc && moves:
                case NagiAction.MoveRight when Zone == GamePageZone.Dlc && moves:
                    var tile = dlcIndex + (input.Action == NagiAction.MoveRight ? 1 : -1);
                    Select(Zone, Math.Max(0, Math.Min(Dlc.Tiles.Count - 1, tile)));
                    return true;
                case NagiAction.Confirm when Zone == GamePageZone.Dlc:
                    if (press) openDlc?.Invoke(FocusedDlc);
                    return true;
                case NagiAction.MoveLeft when Zone != GamePageZone.Actions && moves:
                case NagiAction.MoveRight when Zone != GamePageZone.Actions && moves:
                    var index = shotIndex + (input.Action == NagiAction.MoveRight ? 1 : -1);
                    var first = Zone == GamePageZone.Shots ? FirstMedia : 0;
                    Select(Zone, Math.Max(first, Math.Min(Shots.Count - 1, index)));
                    return true;
                case NagiAction.Confirm when Zone != GamePageZone.Actions:
                    if (Zone == GamePageZone.Shots && press)
                    {
                        if (TrailerFocused) playTrailer?.Invoke();
                        else Select(GamePageZone.Viewer, shotIndex);
                    }
                    return true;
                case NagiAction.Back when ViewerOpen:
                    if (press) Select(GamePageZone.Shots, shotIndex);
                    return true;
                case NagiAction.PreviousTab when Zone != GamePageZone.Actions && press:
                case NagiAction.NextTab when Zone != GamePageZone.Actions && press:
                    if (oneTab) return true;
                    ReturnToActions();
                    stepTab(input.Action == NagiAction.NextTab ? 1 : -1);
                    return true;
                default:
                    return false;
            }
        }

        private void Select(GamePageZone next, int index)
        {
            if (next == zone && index == (zone == GamePageZone.Similar ? SimilarIndex : zone == GamePageZone.Dlc ? dlcIndex : shotIndex)) return;
            var before = FocusedShot;
            if (before != null) before.IsFocused = false;
            var beforeTile = FocusedDlc;
            if (beforeTile != null) beforeTile.IsFocused = false;
            if (next == GamePageZone.Dlc) dlcIndex = index;
            else if (next == GamePageZone.Similar) SimilarIndex = index;
            else shotIndex = index;
            Set(ref zone, next, nameof(Zone));
            var focused = FocusedShot;
            if (focused != null) focused.IsFocused = true;
            var tile = FocusedDlc;
            if (tile != null) tile.IsFocused = true;
            Dlc.Active = next == GamePageZone.Dlc;
            Viewed = ViewerOpen ? focused.Picture : null;
            Notify(nameof(ViewerOpen));
            Notify(nameof(ViewedCount));
            Notify(nameof(TrailerFocused));
        }
    }
}
