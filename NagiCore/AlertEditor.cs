using System;
using System.Threading.Tasks;
using System.Windows.Input;

namespace Nagi.Core
{
    public sealed class AlertCard
    {
        public StoreTile Tile { get; internal set; }
        public string Offer { get; internal set; }
        public string Target { get; internal set; }
    }

    public sealed class AlertEditor : Observable
    {
        private readonly StoreCurrency region;
        private readonly Func<string, string> type;
        private readonly Func<decimal?, Task<bool>> save;
        private readonly Action close;
        private readonly Action hints;
        private int position;
        private bool busy;
        private string error;

        internal AlertEditor(StoreTile tile, StoreCurrency region, PriceTarget target, bool keys, Func<string, string> type,
            Func<decimal?, Task<bool>> save, Action close, Action hints)
        {
            Tile = tile;
            this.region = region;
            this.type = type;
            this.save = save;
            this.close = close;
            this.hints = hints;
            Editing = target != null;
            Amount = target?.Matches(region) == true ? target.Amount :
                AlertMoney.Valid(tile.Game.PriceCents / 100m, region.Code) ? tile.Game.PriceCents / 100m : AlertMoney.Step(region.Code);
            Shops = Words.Say(keys ? "NagiCoreTextAlertWithKeys" : "NagiCoreTextAlertOfficial", region.Code);
            Less = new ActionCommand(() => Adjust(-1));
            More = new ActionCommand(() => Adjust(1));
            Exact = new ActionCommand(() => Activate(0));
            Primary = new ActionCommand(() => Activate(1));
            Cancel = new ActionCommand(() => Activate(2));
            Remove = new ActionCommand(() => Activate(3));
        }

        public StoreTile Tile { get; }
        private bool typing;
        public bool Typing { get => typing; internal set => Set(ref typing, value); }
        public bool Editing { get; }
        public bool Confirming { get; private set; }
        public string Shops { get; }
        public string Heading => Confirming ? Words.Say("NagiCoreTextAlertConfirm") :
            Words.Say(Editing ? "NagiCoreTextAlertEdit" : "NagiCoreTextAlertSet");
        public string SteamPrice => Tile.Game.IsFree || Tile.Game.PriceCents > 0 && !string.IsNullOrEmpty(Tile.PriceText)
            ? Words.Say("NagiCoreTextAlertOffer", Tile.PriceText, "Steam") : Words.Say("NagiCoreTextAlertUnavailable");
        internal decimal Amount { get; private set; }
        public string Value => AlertMoney.Format(Amount, region.Code);
        public string Error { get => error; private set => Set(ref error, value); }
        public bool OnValue => position == 0;
        public bool OnSave => position == 1;
        public bool OnCancel => position == 2;
        public bool OnRemove => position == 3;
        internal HintPlace Hints => OnValue ? HintPlace.AlertAmount : HintPlace.AlertActions;
        public ICommand Less { get; }
        public ICommand More { get; }
        public ICommand Exact { get; }
        public ICommand Primary { get; }
        public ICommand Cancel { get; }
        public ICommand Remove { get; }

        private void Select(int index)
        {
            position = index;
            Notify(nameof(OnValue));
            Notify(nameof(OnSave));
            Notify(nameof(OnCancel));
            Notify(nameof(OnRemove));
            Notify(nameof(Heading));
            Notify(nameof(Confirming));
            hints();
        }

        private void Adjust(decimal step)
        {
            if (busy || Confirming) return;
            Select(0);
            var value = Math.Max(AlertMoney.Step(region.Code), Amount + step);
            if (AlertMoney.Valid(value, region.Code)) Amount = value;
            Error = null;
            Notify(nameof(Value));
        }

        private async void Activate(int index)
        {
            if (busy) return;
            Error = null;
            if (index == 2)
            {
                if (!Confirming) close();
                else
                {
                    Confirming = false;
                    Select(3);
                }
                return;
            }
            if (index == 3 && !Confirming)
            {
                Confirming = true;
                Select(2);
                return;
            }
            Select(index);
            busy = true;
            try
            {
                if (index == 0)
                {
                    var input = type(Amount.ToString(Words.Culture));
                    if (input == null) return;
                    if (AlertMoney.Read(input, region.Code, out var amount))
                    {
                        Amount = amount;
                        Notify(nameof(Value));
                    }
                    else Error = Words.Say("NagiCoreTextAlertInvalid", region.Code);
                }
                else if (await save(index == 3 ? (decimal?)null : Amount)) close();
                else Error = Words.Say("NagiCoreTextAlertFailed");
            }
            finally { busy = false; }
        }

        internal bool Handle(NagiInput input)
        {
            var press = input.Kind == InputKind.Press;
            if (busy || !press && input.Kind != InputKind.Repeat) return true;
            switch (input.Action)
            {
                case NagiAction.Back: if (press) Activate(2); break;
                case NagiAction.Confirm: if (press) Activate(position); break;
                case NagiAction.MoveDown: if (OnValue) Select(1); break;
                case NagiAction.MoveUp: if (!Confirming) Select(0); break;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    var delta = input.Action == NagiAction.MoveLeft ? -1 : 1;
                    if (OnValue) Adjust(delta);
                    else Select(Math.Max(Confirming ? 2 : 1, Math.Min(Editing ? 3 : 2, position + delta)));
                    break;
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                    if (OnValue) Adjust((input.Action == NagiAction.PreviousTab ? -1 : 1) * AlertMoney.Step(region.Code));
                    break;
            }
            return true;
        }
    }
}
