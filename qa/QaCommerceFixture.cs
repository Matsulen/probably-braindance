namespace BraindanceExpansion
{
    internal static class QaCommerceFixture
    {
        internal static void Inspect(ModLog? log)
        {
            if (log == null || !PlayerStore.HasInstance) return;
            int day = StoreStation.Instance == null ? -1 : StoreStation.GetDayCounter();
            var cash = PlayerStore.Instance.GetCash();
            var unlocked = CashOnlyEditorService.EditorUnlocked;
            var gifts = ModHelper.GetModDataInt(ExpansionMod.Id, "editor_service_starter_delivered", 0);
            log.Log($"[BD QA] COMMERCE day={day} cash={cash} editorRegistered={CashOnlyEditorService.ReadyForQa} editorUnlocked={unlocked} " +
                $"starterDelivered={gifts} starterPending={EditorServiceRules.PendingGifts(unlocked, gifts, EditorStarterGrant.Plan)}; " +
                BetterFeelSupply.DescribeForQa());
#if BRAINDANCE_ACTORS
            log.Log("[BD QA] ACTORS " + ActorAppointments.DescribeForQa());
#endif
        }

        internal static void PlaceCardOnly(ModLog? log)
        {
            if (log == null || !PlayerStore.HasInstance || EmporiumEntry.Instance == null) return;
            var card = ModHelper.SpawnItem(BetterFeelSupply.CardId);
            bool placed = card != null && SafeOwnedPlacement.TryPlace(EmporiumEntry.Instance, card);
            log.Log($"[BD QA] CARD VISUAL ONLY placed={placed}. This command does not grant the phone contact or advance delivery.");
        }

        internal static void OnPaperOpened(string fullId, PaperUI paper)
        {
            if (fullId == ExpansionMod.Id + ":" + BetterFeelSupply.CardBook && paper != null)
                paperLog?.Log($"[BD QA] D PAPER OPEN nativeId={fullId} design={paper.DesignSize} display={paper.DisplaySize}");
        }

        private static ModLog? paperLog;
        internal static void Enable(ModLog? log)
        {
            paperLog = log;
            ModHook.OnPaperOpened += OnPaperOpened;
        }

        internal static void Disable()
        {
            ModHook.OnPaperOpened -= OnPaperOpened;
            paperLog = null;
        }
    }
}
