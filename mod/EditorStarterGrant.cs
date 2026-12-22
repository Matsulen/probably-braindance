namespace BraindanceExpansion
{
    internal static class EditorStarterGrant
    {
        private const string DeliveredKey = "editor_service_starter_delivered";
        private const string RoughCutPlanKey = "editor_service_starter_rough_cut";
        private const string CutterDeliveredKey = "editor_service_starter_cutter_v1";
        private const string EditorPlanKey = "editor_service_equipment_v2";
        private static bool placing;

        // Only the native purchase callback creates a new plan. Older saves keep the
        // exact previous equipment promises, even if some items are still pending.
        internal static EditorPlan Plan => (EditorPlan)ModHelper.GetModDataInt(ExpansionMod.Id, EditorPlanKey, 0);
        internal static bool LegacyPurchase => Plan == EditorPlan.LegacyCutter;

        internal static void MarkNewUnlock()
        {
            if (PlayerStore.HasInstance && LegacyPurchase)
                ModHelper.SetModDataInt(ExpansionMod.Id, EditorPlanKey, (int)EditorPlan.EditorPending);
        }

        internal static void TryHandbook(EmporiumEntry store)
        {
            if (placing) return;
            int delivered = ModHelper.GetModDataInt(ExpansionMod.Id, DeliveredKey, 0);
            if ((delivered & (int)StarterGift.Handbook) != 0) return;
            placing = true;
            try { DeliverHandbook(store, delivered); }
            finally { placing = false; }
        }

        private static int DeliverHandbook(EmporiumEntry store, int delivered)
        {
            // Some older shop owners already bought the book. Count their copy once,
            // sharing only the handbook bit with the service and leaving equipment alone.
            if (ModHelper.IsStartingScenario(BraindanceSpecialization.Id) &&
                (!EditorHandbook.MissingFrom(store.GetAllOwnedItems(false, true)) ||
                 !EditorHandbook.MissingFrom(HiddenStashHelper.GetParkedItems())))
            {
                int updated = delivered | (int)StarterGift.Handbook;
                ModHelper.SetModDataInt(ExpansionMod.Id, DeliveredKey, updated);
                return updated;
            }
            return TryOne(store, EditorHandbook.Spawn(), delivered, StarterGift.Handbook);
        }

        internal static void TryDeliver(bool editorUnlocked, ModLog? log)
        {
            if (placing || !editorUnlocked || !PlayerStore.HasInstance) return;
            var store = EmporiumEntry.Instance;
            if (store == null) return;

            placing = true;
            try
            {
                int delivered = ModHelper.GetModDataInt(ExpansionMod.Id, DeliveredKey, 0);
                var plan = Plan;
                var pending = EditorServiceRules.PendingGifts(editorUnlocked, delivered, plan);
                bool needsEditor = plan == EditorPlan.EditorPending || plan == EditorPlan.LegacyEditorPending;
                if (needsEditor && TryPlace(store, SpawnEditor()))
                {
                    var done = plan == EditorPlan.EditorPending ? EditorPlan.EditorDelivered : EditorPlan.LegacyEditorDelivered;
                    ModHelper.SetModDataInt(ExpansionMod.Id, EditorPlanKey, (int)done);
                    needsEditor = false;
                }
                if ((pending & StarterGift.Chip) != 0)
                {
                    // Preserve the chip selection for saves with delivery still pending.
                    bool rough = plan == EditorPlan.LegacyCutter && ModHelper.GetModDataInt(ExpansionMod.Id, RoughCutPlanKey, 0) == 1;
                    delivered = TryOne(store, ModHelper.SpawnItem(EditorServiceRules.StarterChipId(rough)), delivered, StarterGift.Chip);
                }
                if ((pending & StarterGift.Handbook) != 0)
                    delivered = DeliverHandbook(store, delivered);

                // A separate entitlement lets old saves keep all prior delivery bits, including the chip choice.
                bool needsCutter = plan == EditorPlan.LegacyCutter && ModHelper.GetModDataInt(ExpansionMod.Id, CutterDeliveredKey, 0) == 0;
                if (needsCutter && TryPlace(store, EditorCommerce.SpawnRoughCutter()))
                {
                    ModHelper.SetModDataInt(ExpansionMod.Id, CutterDeliveredKey, 1);
                    needsCutter = false;
                }
                if (needsCutter || needsEditor || EditorServiceRules.PendingGifts(editorUnlocked, delivered, plan) != StarterGift.None)
                    log?.Log("Braindance starter gift pending: make room on the inside counter or in the backpack for the next delivery opportunity.");
            }
            finally { placing = false; }
        }

        private static int TryOne(EmporiumEntry store, GameItem? item, int delivered, StarterGift gift)
        {
            if (!TryPlace(store, item)) return delivered;
            int updated = EditorServiceRules.MarkDelivered(delivered, gift, true);
            ModHelper.SetModDataInt(ExpansionMod.Id, DeliveredKey, updated);
            return updated;
        }

        private static GameItem? SpawnEditor()
        {
            var item = ModHelper.SpawnItem(ExpansionMod.OvernightEditorId);
            if (item == null || item.parentInventory != null) return null;
            if (item.identifier == ExpansionMod.OvernightEditorId && item.contentWindow != null && item.unitCount == 1)
                return item;
            item.Destroy();
            return null;
        }

        internal static bool TryPlace(EmporiumEntry store, GameItem? item)
        {
            if (item == null || item.parentInventory != null) return false;
            try { return SafeOwnedPlacement.TryPlaceStarterGift(store, item); }
            finally { if (item.parentInventory == null) item.Destroy(); }
        }
    }
}
