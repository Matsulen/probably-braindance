using System.Linq;

namespace BraindanceExpansion
{
    internal static class BraindanceStorage
    {
        internal const string Id = "braindance_storage_case";
        internal const string Sprite = "bd-storage-case-4x3";
        internal const int Width = 4, Height = 3, InternalWidth = 16, InternalHeight = 10;
        internal static int Price => Balance.Int("items.storage_case_price", 300, 1, 1000000, "收纳盒在杰克逊与退休编辑师处的基础价（信用点）");
        internal static readonly EditorStockProduct Listing = new EditorStockProduct(Id, "bd_storage_case_name", () => Price);

        internal static bool Accepts(GameItem? item)
        {
            if (item == null || item.contentWindow != null || !GeneralHelper.IsItemOwned(item)) return false;
            if (item.identifier == ExpansionMod.MasterId || item.identifier == ExpansionMod.CarrierId)
                return ExpansionMod.ReadTape(item) != null;
            return item.identifier == EditorCommerceRules.ProgramId || PlayerCatalog.All.Any(p => p.Id == item.identifier) ||
                EditorCommerceRules.RegisteredChips.Any(chip => chip.Id == item.identifier);
        }

        internal static GameItem Create() => CreateWithLayout(BraindanceStorageLoad.LegacyLayout);

        internal static GameItem CreateWithLayout(bool legacy)
        {
            var (window, grid) = DirectoryUtils.CreateInventoryWindow(legacy ? 18 : InternalWidth, legacy ? 18 : InternalHeight, true);
            var item = ItemDirectory.CreateEmptyItem(Id);
            string sprite = legacy ? "bd-storage-case" : Sprite;
            item.SetSpriteAndShapeFromMod(ExpansionMod.Id, sprite);
            InventoryArt.SetNewFootprint(item, legacy ? 3 : Width, legacy ? 2 : Height);
            item.SetContentWindow(window);
            ContainerHelper.InitContainerItemTagOnly(item);
            grid.mayInventoryAddItemFunc = (candidate, _) => Accepts(candidate);
            AudioHelper.InitSmallMachine(item);
            ApplyCopy(item);
            // Native save loading restores serialized name/description after construction.
            item.onLoaded += loaded =>
            {
                // Some saves already paired the 3x2 mask with the newer 4x3 sprite.
                loaded.SetSpriteQuick(ExpansionMod.Id, sprite);
                ApplyCopy(loaded);
            };
            EditorCommerce.ApplyPrice(item, Price);
            return item;
        }

        private static void ApplyCopy(GameItem item)
        {
            item.name = ExpansionMod.L("bd_storage_case_name");
            item.shortDescription = ExpansionMod.L("bd_storage_case_desc");
            item.contentWindow?.SetTitle(item.name);
        }
    }
}
