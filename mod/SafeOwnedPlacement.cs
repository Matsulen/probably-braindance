namespace BraindanceExpansion
{
    internal static class SafeOwnedPlacement
    {
        // Never spawn into an overflow path that destroys the item when full.
        internal static bool TryPlace(EmporiumEntry store, GameItem item)
        {
            if (item.unitCount != 1 || item.parentInventory != null) return false;
            ModHelper.SetItemOwnerShip(item, true);
            return TryExact(store.invElement, item) || TryExact(store.backInvinvElement, item);
        }

        internal static bool TryPlaceStarterGift(EmporiumEntry store, GameItem item)
        {
            if (item.unitCount != 1 || item.parentInventory != null) return false;
            ModHelper.SetItemOwnerShip(item, true);
            return TryExact(store.backInvinvElement, item) || TryExact(store.invElement, item);
        }

        internal static bool TryPlaceOutside(EmporiumEntry store, GameItem item)
        {
            if (item.unitCount != 1 || item.parentInventory != null) return false;
            ModHelper.SetItemOwnerShip(item, true);
            var front = store.frontInvinvElement;
            return front != null && GeneralHelper.MayPlayerInsertInto(front) &&
                GraphUtils.TryAcceptAllMid(front, item, 1) == 0 &&
                ReferenceEquals(item.parentInventory, front) && GeneralHelper.IsItemOwned(item);
        }

        // The same delivery surface and centered search used by Lou for a direct reward.
        // Unlike vanilla's AddDirectSellingItemToTableMiddle, leave an unplaced item intact
        // so the caller can choose a safe fallback without losing its one-time reward.
        internal static bool TryPlaceStoryReward(EmporiumEntry store, GameItem item)
        {
            if (item.unitCount != 1 || item.parentInventory != null) return false;
            ModHelper.SetItemOwnerShip(item, true);
            var front = store.frontInvinvElement;
            return (front != null && GraphUtils.TryAcceptAllMid(front, item, 1) == 0 &&
                ReferenceEquals(item.parentInventory, front)) || TryPlaceStarterGift(store, item);
        }

        internal static bool InSavedCustody(EmporiumEntry store, GameItem item)
        {
            if (!GeneralHelper.IsItemOwned(item)) return false;
            var inv = item.parentInventory;
            for (int depth = 0; inv != null && depth < 64; depth++, inv = inv.GetParentItem()?.parentInventory)
            {
                if (ReferenceEquals(inv, store.invElement) || ReferenceEquals(inv, store.backInvinvElement) ||
                    ReferenceEquals(inv, store.showcaseElement) || ReferenceEquals(inv, store.hiddenElement) ||
                    ReferenceEquals(inv, store.vendingMachineElement) || ReferenceEquals(inv, store.vendingFountainElement) ||
                    ReferenceEquals(inv, store.docInvElement) || ReferenceEquals(inv, store.hirelingInv) ||
                    ReferenceEquals(inv, store.cassettePlayerElement) || ReferenceEquals(inv, store.stashHolderElement)) return true;
            }
            return false;
        }

        private static bool TryExact(GameInventory? inventory, GameItem item)
        {
            if (inventory == null || item.parentInventory != null || !GeneralHelper.MayPlayerInsertInto(inventory) ||
                !inventory.MayHaveValidInventorySlot(item)) return false;
            var target = inventory.TryFindOneValidInventorySlot(item);
            return target != null && ReferenceEquals(target.inventory, inventory) && target.targetItem == null &&
                target.numTransfer >= 1 && target.TryAcceptOnce(1) == 1 &&
                ReferenceEquals(item.parentInventory, inventory) && GeneralHelper.IsItemOwned(item);
        }
    }
}
