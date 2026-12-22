using System;
using System.Collections.Generic;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class CinemaCollectionScanner
    {
        // Native toggle state is serialized with the item and displays the standard active indicator.
        // Never set PlayerStore.isGeneScannerScanning: it controls unrelated plant and animal tooltips.
        private const string ToggleTag = "IS_ITEM_TOGGLE_ON_TAG";
        private static readonly List<WeakReference<GameItem>> Active = new List<WeakReference<GameItem>>();
        private static bool enabled;

        internal static void Enable()
        {
            if (enabled) return;
            enabled = true;
            ModHook.OnGameLoadedInit += Clear;
            ModHook.OnNewGameStarted += NewGame;
        }

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnGameLoadedInit -= Clear;
            ModHook.OnNewGameStarted -= NewGame;
            Clear();
        }

        private static void NewGame(string _) => Clear();
        private static void Clear() => Active.Clear();

        internal static void Bind(GameItem item)
        {
            item.mayActivateSlotItemFunc = CanActivate;
            item.canActivateSlotItemFunc = CanActivate;
            item.onActivateSlotItemFunc = Activate;
            item.soundActivate = "click_vintage"; // Played once by GameItem.ActivateSlotItem.
            item.onLoaded += Sync;
        }

        // With matching mouse shortcuts the game requests both actions in one click.
        // Opening or closing a case should leave the scanner as the player set it.
        [HarmonyPatch(typeof(ItemMouseDoubleClickHandler), "ClickAction")]
        private static class SeparateOpen
        {
            private static void Prefix(GameItem __0, bool __2, ref bool __3)
            {
                if (enabled && __2 && __3 && __0?.identifier == CinemaCollectionCase.Id) __3 = false;
            }
        }

        private static bool CanActivate(GameItem item, GameInventory _, SlotMarker __) =>
            enabled && item.identifier == CinemaCollectionCase.Id && GeneralHelper.IsItemOwned(item);

        private static void Activate(GameItem item, GameInventory inventory, SlotMarker slot)
        {
            if (!CanActivate(item, inventory, slot)) return;
            item.SetEnableDisableTag(ToggleTag, !item.IsTag(ToggleTag));
            Sync(item);
        }

        private static void Sync(GameItem item)
        {
            for (int i = Active.Count - 1; i >= 0; --i)
                if (!Active[i].TryGetTarget(out var prior) || ReferenceEquals(prior, item)) Active.RemoveAt(i);
            if (enabled && item.IsTag(ToggleTag)) Active.Add(new WeakReference<GameItem>(item));
        }

        private static bool Available(EmporiumEntry shop, GameItem item)
        {
            var parent = item.parentInventory;
            if (parent == null) return false;
            // Skip the native ancestor search (which allocates a traversal queue) for common placements.
            if (ReferenceEquals(parent, shop.invElement) || ReferenceEquals(parent, shop.backInvinvElement) ||
                ReferenceEquals(parent, shop.frontInvinvElement) || ReferenceEquals(parent, shop.showcaseElement))
                return GeneralHelper.IsItemOwned(item);
            return SafeOwnedPlacement.InSavedCustody(shop, item) && GeneralHelper.IsItemEffectivelyOwned(item);
        }

        // Only inspect switched-on cases. Recheck custody on hover because the case may have
        // been sold, moved to another container or returned between two tooltip requests.
        private static bool TryGetStatus(string filmId, out bool collected)
        {
            collected = false;
            if (!enabled || Active.Count == 0) return false;
            var shop = EmporiumEntry.Instance;
            if (shop == null) return false;
            bool scanning = false;
            for (int i = Active.Count - 1; i >= 0; --i)
            {
                if (!Active[i].TryGetTarget(out var item) || !item.IsTag(ToggleTag))
                {
                    Active.RemoveAt(i);
                    continue;
                }
                if (!Available(shop, item)) continue;

                scanning = true;
                if (!CinemaCollectionCase.Contains(item, filmId)) continue;
                collected = true;
                break;
            }
            return scanning;
        }

        internal static void AddHint(RichTextBuilder builder, CinemaRelease film)
        {
            if (!TryGetStatus(film.Id, out bool collected)) return;
            const RenderHandler.ColorPalette gold = (RenderHandler.ColorPalette)0xFFD477;
            const RenderHandler.ColorPalette red = (RenderHandler.ColorPalette)0xE77575;
            string label = ExpansionMod.L(collected ? "cinema_collection_owned" : "cinema_collection_missing");
            builder.AddLine("[" + label + "]", true, collected ? gold : red);
        }
    }
}
