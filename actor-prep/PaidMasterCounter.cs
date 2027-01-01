using System;
using System.Linq;

namespace BraindanceExpansion
{
    internal static partial class ActorAppointments
    {
        internal enum Delivery { Pending, FrontFull, Ready, Collected }

        internal static void LeaveAfterFinalPage(Dialogue page, StoreClient client)
        {
            page.SetEndAction(() =>
            {
                if (!Active || !ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client)) return;
                PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
            });
        }

        // Issue one physical master per paid ID. A disc on the outside
        // counter hasn't entered a saved player inventory yet.
        internal static Delivery PlacePaidMaster(Guid id, Func<Tape?> build, Action collected,
            bool storyDelivery = false)
        {
            var shop = EmporiumEntry.Instance;
            var front = shop?.frontInvinvElement;
            if (!Active || transacting || shop == null || front == null) return Delivery.Pending;
            transacting = true;
            try
            {
                if (FindPresentMaster(shop, id, out bool awaitingPickup, storyDelivery))
                {
                    if (awaitingPickup) return Delivery.Ready;
                    collected();
                    return Delivery.Collected;
                }
                var made = build();
                if (made == null) return Delivery.Pending;
                var media = ModHelper.SpawnItem(ExpansionMod.MasterId);
                if (media == null) return Delivery.Pending;
                ExpansionMod.WriteTape(media, made);
                var actual = ExpansionMod.ReadTape(media);
                if (actual?.Instance != id || actual.Role != TapeRole.Raw)
                {
                    media.Destroy();
                    return Delivery.Pending;
                }
                var wasCollected = TrackPickup(media, shop, collected, storyDelivery);
                ModHelper.SetItemOwnerShip(media, true);
                // Wilde's card uses the middle of the outside counter. No fallback
                // to player storage: a blocked story handover remains paid and due.
                bool placed = storyDelivery
                    ? GraphUtils.TryAcceptAllMid(front, media, 1) == 0 &&
                        ReferenceEquals(media.parentInventory, front) && GeneralHelper.IsItemOwned(media)
                    : TryPlaceOnFront(front, media);
                // A counter callback can finish pickup before placement returns.
                if (wasCollected()) return Delivery.Collected;
                if (placed) return Delivery.Ready;
                media.Destroy();
                log?.Log("Paid actor master remains pending: no free ordinary slot on the outside counter.");
                return Delivery.FrontFull;
            }
            finally { transacting = false; }
        }

        private static Func<bool> TrackPickup(GameItem media, EmporiumEntry shop, Action collected, bool storyDelivery)
        {
            var playerStore = PlayerStore.Instance;
            var run = playerStore.runID;
            bool claimed = false;
            void OnMoved(GameItem item, GameInventory target, SlotMarker _)
            {
                if (claimed || !ReferenceEquals(item, media) || ReferenceEquals(target, shop.frontInvinvElement) || !Active ||
                    !ReferenceEquals(PlayerStore.Instance, playerStore) || run != playerStore.runID ||
                    !ReferenceEquals(EmporiumEntry.Instance, shop)) return;
                bool received = storyDelivery ? SafeOwnedPlacement.InSavedCustody(shop, item) : IsPlayerCustody(shop, item);
                if (!received) return;
                claimed = true;
                try { collected(); }
                catch { claimed = false; throw; }
                media.onSlotAddItemFunc -= OnMoved;
            }
            media.onSlotAddItemFunc += OnMoved;
            return () => claimed;
        }

        private static bool TryPlaceOnFront(GameInventory front, GameItem item)
        {
            if (item.unitCount != 1 || item.parentInventory != null || !GeneralHelper.MayPlayerInsertInto(front) ||
                !front.MayHaveValidInventorySlot(item)) return false;
            var slot = front.TryFindOneValidInventorySlot(item);
            return slot != null && ReferenceEquals(slot.inventory, front) && slot.targetItem == null && slot.numTransfer >= 1 &&
                slot.TryAcceptOnce(1) == 1 && ReferenceEquals(item.parentInventory, front) && GeneralHelper.IsItemOwned(item);
        }

        internal static bool FindPresentMaster(EmporiumEntry shop, Guid id, out bool awaitingPickup,
            bool storyDelivery = false)
        {
            awaitingPickup = false;
            bool any = false;
            var front = shop.frontInvinvElement;
            foreach (var item in shop.GetAllOwnedItems(false, true))
            {
                if (item == null || (item.identifier != ExpansionMod.MasterId && item.identifier != ExpansionMod.CarrierId) ||
                    !ActorCounterRules.IsContractMaster(ExpansionMod.ReadTape(item), id)) continue;
                awaitingPickup = storyDelivery ? !SafeOwnedPlacement.InSavedCustody(shop, item)
                    : IsUnder(item.parentInventory, front);
                if (!awaitingPickup) return true;
                any = true;
            }
            return any;
        }

        private static bool IsPlayerCustody(EmporiumEntry shop, GameItem item) =>
            ActorCounterRules.PickupEligible(item.parentInventory != null, GeneralHelper.IsItemOwned(item),
                IsUnder(item.parentInventory, shop.frontInvinvElement)) &&
            shop.GetAllOwnedItems(false, true).Any(owned => ReferenceEquals(owned, item));

        private static bool IsUnder(GameInventory? inventory, GameInventory? root)
        {
            if (root == null) return false;
            for (int depth = 0; depth < 64 && inventory != null; depth++)
            {
                if (ReferenceEquals(inventory, root)) return true;
                inventory = inventory.GetParentItem()?.parentInventory;
            }
            return inventory != null;
        }
    }
}
