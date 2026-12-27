using UnityEngine;
using UnityEngine.UI;

namespace BraindanceExpansion
{
    // A run of pixels is one UI quad. No texture, mod sprite registration or font glyph.
    internal sealed class ShellFavoriteStar : MaskableGraphic
    {
        private static readonly string[] Pattern =
        {
            "       ###       ",
            "       ###       ",
            "       ###       ",
            "      #####      ",
            "      ##+##      ",
            " ######+++###### ",
            "######+++++######",
            "###+++++++++++###",
            "  ###+++++++###  ",
            "  ####+++++####  ",
            "    ##+++++##    ",
            "    ##++#++##    ",
            "   ##+#####+##   ",
            "   ##### #####   ",
            "   ###     ###   ",
            "   ##       ##   ",
            "                 "
        };
        private bool filled;
        internal bool Filled
        {
            set { if (filled != value) { filled = value; SetVerticesDirty(); } }
        }
        private bool Draw(char c) => c == '#' || (filled && c == '+');
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var bounds = rectTransform.rect;
            float dx = bounds.width / 17, dy = bounds.height / 17;
            Color32 tint = color;
            for (int y = 0; y < Pattern.Length; y++)
            {
                var row = Pattern[y];
                for (int x = 0; x < row.Length;)
                {
                    if (!Draw(row[x])) { x++; continue; }
                    int begin = x++;
                    while (x < row.Length && Draw(row[x])) x++;
                    float left = bounds.xMin + begin * dx, right = bounds.xMin + x * dx;
                    float top = bounds.yMax - y * dy, bottom = top - dy;
                    int v = mesh.currentVertCount;
                    mesh.AddVert(new Vector3(left, top), tint, Vector2.zero);
                    mesh.AddVert(new Vector3(right, top), tint, Vector2.zero);
                    mesh.AddVert(new Vector3(right, bottom), tint, Vector2.zero);
                    mesh.AddVert(new Vector3(left, bottom), tint, Vector2.zero);
                    mesh.AddTriangle(v, v+1, v+2);
                    mesh.AddTriangle(v, v+2, v+3);
                }
            }
        }
    }
}
