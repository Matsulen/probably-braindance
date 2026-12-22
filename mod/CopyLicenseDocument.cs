using System;

namespace BraindanceExpansion
{
    internal static class CopyLicenseDocument
    {
        internal const string Id = "braindance_copy_license_document";
        private const string IssuedKey = "copy_license_document_issued_v1";
        private static bool placing;

        internal static GameItem Create()
        {
            var item = ItemDirectory.CreateEmptyItem(Id);
            // Native MiscItemDirectory.BusinessPermit: same sprite, shape, document
            // classification, important tag, paper sheet audio and zero value.
            item.SetSpriteAndShape("Items/items_misc", "deed");
            item.EnableTag(TypeHelper.DOCUMENT);
            item.SetGameItemType(TypeHelper.DOCUMENT);
            item.EnableTag(GeneralHelper.IMPORTANT_TAG);
            BookHelper.InitPaperGuide(item);
            item.SetValue(0);
            item.unitBaseValue = 0;
            ApplyText(item);
            item.onLoaded += ApplyText;
            return item;
        }

        private static void ApplyText(GameItem item)
        {
            item.name = ExpansionMod.L("copy_license_document_name");
            item.shortDescription = ExpansionMod.L("copy_license_document_desc");
        }

        internal static void TryDeliver(bool licensed)
        {
            if (!licensed || placing || !PlayerStore.HasInstance ||
                ModHelper.GetModDataInt(ExpansionMod.Id, IssuedKey, 0) != 0) return;
            var shop = EmporiumEntry.Instance;
            if (shop == null) return;
            placing = true;
            try
            {
                // If a prior save retained the paper but not the delivery marker, count it.
                if (shop.GetAllOwnedItems(false, true).Exists(IsOwnedDocument) ||
                    HiddenStashHelper.GetParkedItems().Exists(IsOwnedDocument))
                {
                    ModHelper.SetModDataInt(ExpansionMod.Id, IssuedKey, 1);
                    return;
                }
                var item = ModHelper.SpawnItem(Id);
                if (item == null || item.parentInventory != null) return;
                try
                {
                    if (item.identifier != Id || !item.IsTag(TypeHelper.DOCUMENT) || item.unitCount != 1) return;
                    var counter = shop.backInvinvElement;
                    if (counter == null) return;
                    ModHelper.SetItemOwnerShip(item, true);
                    // Native permit uses the same centered placement on the outer counter.
                    // This one uses the requested inner counter and retries rather than losing the paper.
                    if (GraphUtils.TryAcceptAllMid(counter, item, 1) == 0 &&
                        ReferenceEquals(item.parentInventory, counter) && GeneralHelper.IsItemOwned(item))
                        ModHelper.SetModDataInt(ExpansionMod.Id, IssuedKey, 1);
                }
                finally { if (item.parentInventory == null) item.Destroy(); }
            }
            finally { placing = false; }
        }

        private static bool IsOwnedDocument(GameItem? item) =>
            item != null && item.identifier == Id && GeneralHelper.IsItemEffectivelyOwned(item);
    }
}
