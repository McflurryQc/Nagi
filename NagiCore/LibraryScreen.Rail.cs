using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    // The letter rail shows while Library is sorted by name. R3 enters it (sorting by name first when needed), Up and Down
    // choose a letter, A jumps to its first game, B goes back to the grid.
    public sealed partial class LibraryScreen
    {
        public const string RailName = "NagiLibraryRail";

        private int railIndex;

        private bool InRail => list != null && Keyboard.FocusedElement is DependencyObject focused
            && VisualTree.Named<FrameworkElement>(host, RailName) is FrameworkElement rail && VisualTree.IsInside(rail, focused);

        private bool NameSorted => !hltbSorted && playnite != null && playnite.ReadSort(out var order, out _) && order == SortOrder.Name;

        private void ShowRail()
        {
            var letters = NameSorted ? LetterRail.Letters(list.Items.Cast<object>().Select(NameOf)) : new List<string>();
            if (!model.Letters.Select(l => l.Letter).SequenceEqual(letters))
            {
                model.Letters.Clear();
                foreach (var letter in letters) model.Letters.Add(new RailLetter(letter, Jump));
            }

            MarkLetter(LibraryFocus.Pick(list.Items.Cast<object>(), shownId));
        }

        private void MarkLetter(object entry)
        {
            var letter = entry == null ? null : LetterRail.LetterOf(NameOf(entry));
            foreach (var each in model.Letters) each.IsCurrent = each.Letter == letter;
        }

        private void EnterRail()
        {
            if (!NameSorted) Sort(LibrarySort.NameAscending);
            if (model.Letters.Count == 0) return;
            railIndex = Math.Max(0, model.Letters.ToList().FindIndex(l => l.IsCurrent));
            // After a new sort Playnite focuses its selection again once it settles, so the rail takes focus after that.
            list.Dispatcher.BeginInvoke(new Action(FocusLetter), DispatcherPriority.ContextIdle);
        }

        private bool HandleRail(NagiInput input, bool acts)
        {
            if (!acts) return true;
            switch (input.Action)
            {
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    railIndex = LibraryFilters.Step(railIndex, model.Letters.Count, input.Action == NagiAction.MoveDown ? 1 : -1);
                    FocusLetter();
                    break;
                case NagiAction.Confirm:
                    Jump(model.Letters[railIndex]);
                    break;
                case NagiAction.Back:
                case NagiAction.LetterJump:
                case NagiAction.MoveLeft:
                    FocusGrid();
                    break;
            }

            return true;
        }

        private void FocusLetter()
        {
            var letter = model.Letters.ElementAtOrDefault(railIndex);
            VisualTree.Descendants(host).OfType<ButtonBase>().FirstOrDefault(b => b.DataContext == letter)?.Focus();
        }

        private void Jump(RailLetter letter)
        {
            var items = list.Items.Cast<object>().ToList();
            var at = LetterRail.FirstWith(items.Select(NameOf).ToList(), letter.Letter);
            if (at < 0) return;
            chipsLast = false;
            LibraryFocus.Bring(list, items[at]);
            NagiLog.Info($"Library: jumped to {letter.Letter}, {NameOf(items[at])}");
        }
    }
}
