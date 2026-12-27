using System.Linq;
using System.Windows.Media;

namespace Nagi.Core
{
    internal static class CollectionIcons
    {
        // The persisted index follows the icon picker. The fixed Favorites shelf uses -1, the same heart as NagiIconHeart.
        private static readonly Geometry[] Icons = new[]
        {
            "M2 9.5a5.5 5.5 0 0 1 9.591-3.676.56.56 0 0 0 .818 0A5.49 5.49 0 0 1 22 9.5c0 2.29-1.5 4-3 5.5l-5.492 5.313a2 2 0 0 1-3 .019L5 15c-1.5-1.5-3-3.2-3-5.5",
            "M12,2 L15,9 22,10 17,15 18,22 12,18 6,22 7,15 2,10 9,9 Z",
            "M7,6 H17 Q21,6 22,18 Q22,22 16,16 H8 Q2,22 2,18 Q3,6 7,6 Z M6,11 H10 M8,9 V13 M16,12 H17 M18,10 H19",
            "M2,21 Q2,14 9,14 Q16,14 16,21 M5,8 A4,4 0 1 1 13,8 A4,4 0 1 1 5,8 M16,4 Q22,8 16,12 M17,15 Q22,16 22,21",
            "M12,21 L4,13 C-3,5 7,0 12,7 C17,0 27,5 20,13 Z",
            "M6,3 H18 V9 Q18,15 12,15 Q6,15 6,9 Z M6,5 H2 Q2,11 7,11 M18,5 H22 Q22,11 17,11 M12,15 V20 M7,21 H17",
            "M5,14 Q11,2 22,2 Q22,13 10,19 Z M7,10 H3 L2,15 6,14 M14,17 V21 L9,22 10,18 M5,18 L2,21 M14,8 A1,1 0 1 0 16,8 A1,1 0 1 0 14,8",
            "M4,22 V3 Q9,0 13,4 Q17,7 21,4 V15 Q17,18 13,15 Q9,11 4,14",
            "M8,14 L18,3 22,2 21,6 10,17 Z M4,12 L13,21 M8,17 L3,22",
            "M4,21 V11 C4,0 20,0 20,11 V21 L16,18 12,21 8,18 Z M9,10 V13 M15,10 V13",
            "M3,4 H9 C7,-1 17,-1 15,4 H20 V10 C25,8 25,17 20,15 V21 H14 C16,16 7,16 9,21 H3 Z",
            "M11,2 A10,10 0 1 0 22,14 A9,9 0 0 1 11,2 Z",
            "M2,20 L9,6 12,11 16,4 23,20 Z M7,10 L9,12 11,10",
            "M12,6 Q7,3 2,4 V19 Q7,18 12,21 Q17,18 22,19 V4 Q17,3 12,6 V21",
            "M12,2 L22,7 V17 L12,22 2,17 V7 Z M2,7 L12,12 22,7 M12,12 V22 M7,13 V14 M16,14 V15 M19,12 V13",
            "M2,5 H9 L12,8 H22 V20 H2 Z"
        }.Select(path =>
        {
            var icon = Geometry.Parse(path);
            icon.Freeze();
            return icon;
        }).ToArray();

        internal static Geometry At(int index) => Icons[index >= -1 && index < 15 ? index + 1 : 15];
    }
}
