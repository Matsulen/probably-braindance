using System;
using System.Linq;

namespace BraindanceExpansion
{
    internal static class QaMarketFixture
    {
        private const string Tag = "braindance_expansion.qa_market_fixture";
        private static bool TestSlot => PlayerStore.HasInstance && PlayerStore.Instance.saveSlotId == 18;

        internal static void Queue(ModLog? log, int test)
        {
            if (!TestSlot) { log?.Log("[BD QA] MARKET blocked: slot 18 required."); return; }
            var manager = PlayerStore.Instance.storeClientManager;
            bool queued = test == 2 ? BraindanceAdvertising.QueueRepresentative(manager) :
                BraindanceBuyers.QueueForQa(manager, test == 1);
            log?.Log($"[BD QA] MARKET queue fixture={test} success={queued}; 0 regular(food+well-known), 1 black, 2 BetterFeel ad rep.");
        }

        internal static void PrepareExplicitSale(ModLog? log)
        {
            if (!TestSlot || EmporiumEntry.Instance?.backInvinvElement == null)
            { log?.Log("[BD QA] EXPLICIT READY blocked: slot 18 and shop required."); return; }
            if (EmporiumEntry.Instance.backInvinvElement.childItems.Count != 0)
            { log?.Log("[BD QA] EXPLICIT READY blocked: clear the player's weighing table."); return; }
            var manager = PlayerStore.Instance.storeClientManager;
            bool queued = BraindanceBuyers.QueueForQa(manager, false, buyer =>
            {
                if (!TestSlot || EmporiumEntry.Instance?.backInvinvElement == null ||
                    EmporiumEntry.Instance.backInvinvElement.childItems.Count != 0 ||
                    !ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), buyer))
                { log?.Log("[BD QA] EXPLICIT READY skipped: not the bound buyer or weighing table no longer empty."); return; }
                Place(log, 5);
            });
            log?.Log($"[BD QA] EXPLICIT READY queued={queued}; wait for that native buyer. This command never accepts a sale.");
        }

        internal static void Place(ModLog? log, int sample)
        {
            if (!TestSlot || EmporiumEntry.Instance == null)
            { log?.Log("[BD QA] MARKET blocked: slot 18 and live shop required."); return; }
            var store = PlayerStore.Instance;
            var entry = EmporiumEntry.Instance;
            string label = sample switch
            {
                0 => "off-theme", 1 => "matched", 2 => "extra", 3 => "black", 4 => "mosaicked",
                5 => "explicit", 6 => "hidden", 7 => "player", _ => ""
            };
            if (label.Length == 0) return;
            var existing = entry.GetAllOwnedItems(false, true).FirstOrDefault(i => i.IsTag(Tag) && i.ReadTagString(Tag) == label);
            if (existing != null && ReferenceEquals(existing.parentInventory, entry.backInvinvElement))
            { Describe(log, existing, label); return; }
            if (existing == null)
            {
                var item = ModHelper.SpawnItem(sample == 7 ? PlayerCatalog.BasicId : ExpansionMod.MasterId);
                if (item == null) return;
                if (sample != 7)
                {
                    string id = sample == 0 ? "extreme-sports" : sample == 3 || sample == 4 ? "murder" : "food";
                    var topic = ConfirmedThemeCatalog.Find(id);
                    var raw = sample == 2 ? topic?.CreateRaw(Guid.NewGuid(), 2, 250, "well-known") : null;
                    var tape = raw != null ? Tape.FromRecordedSupplier(raw, Guid.NewGuid()) :
                        topic?.CreateFinished(Guid.NewGuid(), Guid.NewGuid(), 2, topic.FixedBase);
                    if (sample == 4) tape = Tape.Edit(tape, EditKind.Mosaic, Guid.NewGuid());
                    if (sample == 5 || sample == 6) tape = Tape.Edit(tape, sample == 5 ?
                        EditKind.ExplicitAdvertising : EditKind.HiddenAdvertising, Guid.NewGuid());
                    if (tape == null) { log?.Warning($"[BD QA] MARKET fixture unavailable theme={id}."); return; }
                    ExpansionMod.WriteTape(item, tape);
                }
                item.ModifyTag(Tag, state => { state.SetEnabled(true); state.SetString(label); });
                if (!SafeOwnedPlacement.TryPlace(entry, item))
                { log?.Log($"[BD QA] MARKET room required for {label}; no sale attempted."); return; }
                existing = item;
            }
            var counter = entry.backInvinvElement;
            bool transfer = false;
            if (counter != null && existing.parentInventory != null && existing.MayRemove() && existing.MaxNumRemove() >= 1 &&
                GeneralHelper.IsItemOwned(existing) && GeneralHelper.MayPlayerInsertInto(counter) && counter.MayHaveValidInventorySlot(existing))
            {
                var marker = counter.TryFindOneValidInventorySlot(existing);
                transfer = marker != null && ReferenceEquals(marker.inventory, counter) && marker.targetItem == null &&
                    marker.numTransfer >= 1 && marker.TryAcceptOnce(1) == 1 && ReferenceEquals(existing.parentInventory, counter);
            }
            log?.Log($"[BD QA] MARKET placement label={label}; nativeScale={transfer}; no sale invoked.");
            Describe(log, existing, label);
        }

        private static void Describe(ModLog? log, GameItem item, string label)
        {
            var tape = ExpansionMod.ReadTape(item);
            log?.Log($"[BD QA] MARKET item {label} base={item.unitBaseValue} quote={item.GetNegociatedValue()} " +
                $"theme={tape?.Content.PrimaryTheme ?? "-"} contraband={ContrabandHelper.IsContraband(item)} " +
                $"buyer={PlayerStore.Instance.currentClientInstance?.GetClientBlueprint()?.identifier ?? "-"}");
        }

        internal static void Inspect(ModLog? log)
        {
            if (!TestSlot || EmporiumEntry.Instance == null) return;
            int day = StoreStation.Instance == null ? -1 : StoreStation.GetDayCounter();
            var store = PlayerStore.Instance;
            foreach (var item in EmporiumEntry.Instance.backInvinvElement.childItems.Where(i => i.IsTag(Tag)))
                Describe(log, item, item.ReadTagString(Tag));
            log?.Log($"[BD QA] MARKET day={day} cash={store.GetCash()} budget={store.currentClientInstance?.GetClientBlueprint()?.GetBudget()}; ledger={AdvertisingLedger.Inspect()}");
        }
    }
}
