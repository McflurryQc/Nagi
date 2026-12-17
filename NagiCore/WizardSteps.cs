using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    // The setup wizard's five steps (name, avatar, theme, wallpaper, settings), drawn as one row of dots on each of its
    // screens with the current step long.
    public static class WizardSteps
    {
        public const int Count = 5;
        public const int Name = 1;
        public const int Avatar = 2;
        public const int Theme = 3;
        public const int Wallpaper = 4;
        public const int Settings = 5;

        private static readonly IReadOnlyList<bool> None = new bool[0];

        public static IReadOnlyList<bool> At(int step) =>
            step < 1 || step > Count ? None : Enumerable.Range(1, Count).Select(index => index == step).ToArray();
    }
}
