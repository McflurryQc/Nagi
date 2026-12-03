using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Input;

namespace Nagi.Core
{
    public sealed class RailLetter : Observable
    {
        private bool isCurrent;

        public RailLetter(string letter, Action<RailLetter> pick)
        {
            Letter = letter;
            Pick = new ActionCommand(() => pick(this));
        }

        public string Letter { get; }

        public ICommand Pick { get; }

        public bool IsCurrent
        {
            get => isCurrent;
            set => Set(ref isCurrent, value);
        }
    }

    public static class LetterRail
    {
        public const string Other = "#";

        // A name's letter on the rail: its first character without accents, A to Z; digits, symbols and other scripts are #.
        public static string LetterOf(string name)
        {
            var trimmed = (name ?? "").TrimStart();
            if (trimmed.Length == 0) return Other;
            var bare = trimmed.Substring(0, 1).Normalize(NormalizationForm.FormD)
                .FirstOrDefault(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark);
            var upper = char.ToUpperInvariant(bare);
            return upper >= 'A' && upper <= 'Z' ? upper.ToString() : Other;
        }

        // The letters present, in the order the list shows them.
        public static List<string> Letters(IEnumerable<string> namesInOrder) =>
            namesInOrder.Select(LetterOf).Distinct().ToList();

        public static int FirstWith(IList<string> namesInOrder, string letter)
        {
            for (var i = 0; i < namesInOrder.Count; i++)
            {
                if (LetterOf(namesInOrder[i]) == letter) return i;
            }

            return -1;
        }
    }
}
