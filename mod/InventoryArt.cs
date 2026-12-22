namespace BraindanceExpansion
{
    internal static class InventoryArt
    {
        internal static void SetNewFootprint(GameItem item, int width, int height) =>
            item.SetShape(new GridShapeBuilder(width, height).SetDataFill((byte)1).Build());

        internal static bool HasFullFootprint(GameItem item, int width, int height)
        {
            var shape = item.shape;
            if (shape == null || shape.width != width || shape.height != height) return false;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    if (shape.GetLocal(x, y) != 1) return false;
            return true;
        }
    }
}
