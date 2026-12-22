using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class BlackLampRules
    {
        internal const string LampId = "black_lamp";
        internal const string SupplierId = "braindance_expansion_black_supplier";
        internal const string NeonTag = "braindance_expansion.black_lamp_neon";
        internal const string MaskKey = "black-lamp-neon-b";
        internal const string NativeAtlas = "Items/items_sign";
        internal const string NativeFirstLitSprite = "black_lamp_on_alt_2";
        internal const int Width = 32;
        internal const int Height = 48;
        internal const int MaskPixels = 340;

        internal static bool IsBlackOffer(Tape? tape) =>
            tape?.Role == TapeRole.Finished && tape.Content.IsBlack && tape.Content.IsEffectivelyContraband &&
            !tape.Content.IsMosaicked;

        // Let vanilla do the write, animation, sound and the actual visit roll.
        // On the stock last->first transition, opt in to neon with the saved vanilla target still first.
        internal static bool IsNeonAfterCycle(bool wasNeon, bool ready, bool wasLast, bool returnsToFirst) =>
            !wasNeon && ready && wasLast && returnsToFirst;

        internal static bool IsInsideMaskBounds(int x, int yFromBottom) =>
            x >= 2 && x <= 29 && yFromBottom >= Height - 1 - 40 && yFromBottom <= Height - 1 - 25;

        internal static bool IsValidMask(byte[] alphas)
        {
            if (alphas.Length != Width * Height) return false;
            int a52 = 0, a103 = 0, a153 = 0, a204 = 0, a255 = 0;
            for (int i = 0; i < alphas.Length; i++)
            {
                if (alphas[i] == 0) continue;
                if (!IsInsideMaskBounds(i % Width, i / Width)) return false;
                switch (alphas[i])
                {
                    case 52: a52++; break;
                    case 103: a103++; break;
                    case 153: a153++; break;
                    case 204: a204++; break;
                    case 255: a255++; break;
                    default: return false;
                }
            }
            // Alpha profile of the 340 changed pixels, not of the full native sprite.
            return a52 == 78 && a103 == 56 && a153 == 74 && a204 == 44 && a255 == 88;
        }
    }
}
