using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    public static class WizardSteps
    {
        public const int Count = 7;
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
