using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace Nagi.Core
{
    public sealed partial class DiscordScreen
    {
        private static readonly string[] StatusCodes = { "online", "idle", "dnd", "invisible" };
        private static readonly string[] StatusLabels =
        {
            "NagiCoreTextOnline", "NagiCoreTextDiscordIdle", "NagiCoreTextDiscordDnd", "NagiCoreTextInvisible"
        };
        private bool accountFocused, statusOpen;
        private int statusIndex;
        public bool AccountFocused { get => accountFocused; private set => Set(ref accountFocused, value); }
        public bool StatusOpen { get => statusOpen; private set => Set(ref statusOpen, value); }
        public bool CanSetStatus => Open && session != "" && bridge.Session == session && bridge.Flag("CanSetStatus");
        public ICommand PickAccount { get; }
        public IReadOnlyList<StatusChoice> Statuses { get; private set; }
        public string MyStatus
        {
            get
            {
                if (!Open || session == "") return "";
                var index = Array.IndexOf(StatusCodes, bridge.Text("MyStatus"));
                return index < 0 ? Words.Say("NagiCoreTextDiscordSettingLabel") : Words.Say(StatusLabels[index]);
            }
        }

        private void RefreshStatus()
        {
            Notify(nameof(CanSetStatus));
            Notify(nameof(MyStatus));
            Notify(nameof(Identity));
            if (!CanSetStatus)
            {
                AccountFocused = StatusOpen = false;
                return;
            }
            if (!StatusOpen) return;
            Statuses = StatusCodes.Select((code, i) => new StatusChoice(i, StatusLabels[i], code == bridge.Text("MyStatus"))
            {
                IsFocused = i == statusIndex, Pick = new ActionCommand(() => ChooseStatus(i))
            }).ToArray();
            Notify(nameof(Statuses));
        }

        private void OpenStatus()
        {
            if (pending || editing || !CanSetStatus) return;
            AccountFocused = true;
            StatusOpen = !StatusOpen;
            statusIndex = Math.Max(0, Array.IndexOf(StatusCodes, bridge.Text("MyStatus")));
            RefreshStatus();
            Focus();
        }

        private void ChooseStatus(int index)
        {
            if (!StatusOpen || !CanSetStatus || pending) return;
            StatusOpen = false;
            if (StatusCodes[index] != bridge.Text("MyStatus")) Command("status.set:" + StatusCodes[index]);
            else Focus();
        }

        private void HandleAccount(NagiAction action, bool press)
        {
            if (press && action == NagiAction.Confirm)
            {
                if (StatusOpen) ChooseStatus(statusIndex);
                else OpenStatus();
                return;
            }
            if (press && action == NagiAction.Back)
            {
                if (StatusOpen) StatusOpen = false;
                else AccountFocused = false;
            }
            else if (StatusOpen)
            {
                Statuses[statusIndex].IsFocused = false;
                if (action == NagiAction.MoveUp && statusIndex > 0) statusIndex--;
                if (action == NagiAction.MoveDown && statusIndex < StatusCodes.Length - 1) statusIndex++;
                Statuses[statusIndex].IsFocused = true;
            }
            else if (action == NagiAction.MoveDown || action == NagiAction.MoveLeft) AccountFocused = false;
            Focus();
        }
    }
}
