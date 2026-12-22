using UnityEngine;

namespace BraindanceExpansion
{
    internal static class BetterFeelPaperArt
    {
        internal const string CardAsset = "betterfeel-card-expanded";

        internal static void UseCard(ModLog? log) => UseOwnedPixelTexture(CardAsset, 137, 85, log);
        internal static void UseReceipt(ModLog? log) =>
            UseOwnedPixelTexture(AdCommissionReceipt.Paper, AdCommissionReceipt.PaperWidth, AdCommissionReceipt.PaperHeight, log);

        private static void UseOwnedPixelTexture(string key, int width, int height, ModLog? log)
        {
            // Only the two fixed keys above use this. The explicit namespace cannot fall through to
            // another mod, vanilla's SpriteAtlas, or the common Paper asset catalog.
            if (!PaperAssets.TryResolve(ExpansionMod.Id + ":" + key, ExpansionMod.Id, out var sprite) ||
                sprite == null || sprite.rect.width != width || sprite.rect.height != height ||
                !(sprite.texture is Texture2D texture) || texture.width != width || texture.height != height ||
                texture.filterMode == FilterMode.Point) return;

            var previous = texture.filterMode;
            texture.filterMode = FilterMode.Point;
            log?.Log($"BetterFeel paper {key} {width}x{height}: {previous} -> {texture.filterMode}.");
        }
    }
}
