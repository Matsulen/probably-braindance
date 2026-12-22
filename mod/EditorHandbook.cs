using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class EditorHandbook
    {
        internal const string BookId = "editor_handbook";

        internal static GameItem? Spawn()
        {
            var item = ModHelper.SpawnPaperItem(ExpansionMod.Id, BookId);
            if (item == null || item.parentInventory != null) return null;
            // DirectoryMaster can substitute an empty item with the same ID for a missing factory.
            if (item.identifier == EditorServiceRules.HandbookId && item.IsTag("GUIDE_PAPER_TAG") &&
                item.onActivateSlotItemFunc != null) return item;
            item.Destroy();
            return null;
        }

        internal static bool MissingFrom(List<GameItem> items) =>
            !items.Exists(item => item != null && item.identifier == EditorServiceRules.HandbookId);

        internal static void Offer(PlayerStore store, ModLog? log)
        {
            var book = Spawn();
            if (book == null)
                log?.Warning("Braindance editing handbook unavailable in the paper registry or item directory.");
            else if (!store.TryAddDirectSellingItemToTable(book))
                log?.Log("Braindance editing handbook could not be placed in the vendor's stock.");
        }
    }
}
