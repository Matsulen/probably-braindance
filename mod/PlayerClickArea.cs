
using UnityEngine.UI;

namespace BraindanceExpansion
{
    // Attach to the real raycast Image rather than filling transparent artwork or changing its renderer.
    internal sealed class PlayerClickArea
    {
        private Image? surface;
        private float nativeThreshold;
        private bool applied;

        internal void Refresh(GameItem item)
        {
            if (item.identifier != PlayerCatalog.BasicId && item.identifier != PlayerCatalog.CarbonId &&
                item.identifier != PlayerCatalog.LimitedId) return;
            var image = (item as GameItemElement)?.background?.image;
            if (image == null) return;
            if (!ReferenceEquals(surface, image))
            {
                surface = image;
                nativeThreshold = image.alphaHitTestMinimumThreshold;
                applied = false;
            }

            // Save loading can replace the factory's 3x2 mask with an old 2x2 item.
            // Only a full, exact cell footprint may gain the rectangle, never its legacy shape.
            var sprite = image.sprite;
            if (!InventoryArt.HasFullFootprint(item, PlayerCatalog.Width, PlayerCatalog.Height) ||
                sprite == null || sprite.rect.width != 48f || sprite.rect.height != 32f)
            {
                if (applied && image.alphaHitTestMinimumThreshold == 0f)
                    image.alphaHitTestMinimumThreshold = nativeThreshold;
                applied = false;
                return;
            }

            if (image.alphaHitTestMinimumThreshold != 0f)
            {
                nativeThreshold = image.alphaHitTestMinimumThreshold;
                image.alphaHitTestMinimumThreshold = 0f;
                applied = true;
            }
        }
    }
}
