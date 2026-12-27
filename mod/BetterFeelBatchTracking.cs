using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class BetterFeelBatchTracking
    {
        internal const string DataKey = "betterfeel_first_batch_v1";
        private static ConditionalWeakTable<StoreClient, SupplyVisit> visits = new ConditionalWeakTable<StoreClient, SupplyVisit>();
        private static bool enabled;
        private static ModLog? log;
        private static bool reported;
        [ThreadStatic] private static Incoming? incoming;
        [ThreadStatic] private static Outgoing? outgoing;
#if BRAINDANCE_BETTERFEEL_BATCH_QA
        private static BetterFeelFirstBatch? qaMemory;
        private static PlayerStore? qaStore;
        private static bool IsQaMemory => PlayerStore.HasInstance && PlayerStore.Instance.saveSlotId == 18 &&
            ReferenceEquals(PlayerStore.Instance, qaStore) && qaMemory != null;

        internal static bool ArmQa(int fixture)
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance.saveSlotId != 18 || Day < 5 ||
                PlayerStore.Instance.storeState != PlayerStore.StoreState.MORNING || qaMemory != null ||
                !BetterFeelSupply.HasUsableCard()) return false;
            int day = Day;
            qaStore = PlayerStore.Instance;
            qaMemory = BetterFeelFirstBatch.Empty;
            if (fixture == 0) return true;
            var visit = Guid.NewGuid();
            var tape = Guid.NewGuid();
            int sold = fixture == 1 ? day - 1 : day - 3;
            qaMemory = qaMemory.AddPaidTape(visit, tape, sold, 100).CloseSupplyVisit(visit).RecordCashSale(tape, sold, 100);
            if (fixture == 2)
                qaMemory = qaMemory.ShowIntro(day - 2)
                    .RecordVerifiedNativeChipSale(BetterFeelChips.Explicit, true, day - 2, 0, BetterFeelChips.None)
                    .BookPhone(day - 1);
            return true;
        }

        internal static string InspectQa()
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance.saveSlotId != 18) return "wrong slot";
            var store = PlayerStore.Instance;
            var current = store.currentClientInstance?.GetClientBlueprint();
            var queued = store.storeClientManager?.GetClientStack().FindAll(client =>
                client.identifier.StartsWith("braindance_expansion.betterfeel.", StringComparison.Ordinal))
                .ConvertAll(client => client.identifier);
            var actualSprite = StoreClientMono.Instance?.image?.sprite;
            return $"slot={store.saveSlotId} day={Day} cash={store.GetCash()} ram={IsQaMemory} current={current?.identifier} " +
                $"sprite={actualSprite?.name} queue={string.Join(",", queued ?? new List<string>())} " +
                $"ledger={(TryRead(out var state) ? state.Encode() : "invalid")}";
        }

        internal static bool StageOneOfferQa()
        {
            if (!IsQaMemory || !PlayerStore.Instance.isClientArrived || EmporiumEntry.Instance == null) return false;
            var current = PlayerStore.Instance.currentClientInstance?.GetClientBlueprint();
            var shop = EmporiumEntry.Instance;
            if (current == null || !visits.TryGetValue(current, out var visit) ||
                shop.frontInvinvElement == null || shop.backInvinvElement == null ||
                shop.backInvinvElement.childItems.Count != 0 ||
                !GeneralHelper.MayPlayerInsertInto(shop.backInvinvElement)) return false;
            foreach (var item in shop.frontInvinvElement.childItems.ToArray())
            {
                if (GeneralHelper.IsItemOwned(item) || !visit.Offered.TryGetValue(item, out _) || !item.MayRemove() ||
                    item.MaxNumRemove() < 1 || !shop.backInvinvElement.MayHaveValidInventorySlot(item)) continue;
                var slot = shop.backInvinvElement.TryFindOneValidInventorySlot(item);
                if (slot != null && ReferenceEquals(slot.inventory, shop.backInvinvElement) && slot.targetItem == null &&
                    slot.TryAcceptOnce(1) == 1 && ReferenceEquals(item.parentInventory, shop.backInvinvElement) &&
                    !GeneralHelper.IsItemOwned(item)) return true;
            }
            return false;
        }
#endif

        internal static void Enable(ModLog? logger)
        {
            enabled = true; log = logger;
            ModHook.OnNewGameStarted += ResetNew;
            ModHook.OnGameLoadedLate += Recover;
        }

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnNewGameStarted -= ResetNew;
            ModHook.OnGameLoadedLate -= Recover;
            ResetVolatile();
            log = null;
        }

        private static void ResetNew(string _) => ResetVolatile();

        private static void ResetVolatile()
        {
            visits = new ConditionalWeakTable<StoreClient, SupplyVisit>();
            incoming = null; outgoing = null; reported = false;
#if BRAINDANCE_BETTERFEEL_BATCH_QA
            qaMemory = null; qaStore = null;
#endif
        }

        private static void Recover()
        {
            ResetVolatile();
            // Visits and their stock tables are not serialized by the game. If a save
            // was written after a paid purchase but before dismissal, freeze the
            // known paid tape set, never add goods from the next supplier instance.
            if (!PlayerStore.HasInstance || !TryRead(out var state)) return;
            Change(state, state.CloseAllSupplyVisits());
        }

        internal static bool TryRead(out BetterFeelFirstBatch state)
        {
            state = BetterFeelFirstBatch.Empty;
            if (!enabled || !PlayerStore.HasInstance) return false;
#if BRAINDANCE_BETTERFEEL_BATCH_QA
            if (IsQaMemory && qaMemory != null) { state = qaMemory; return true; }
#endif
            if (BetterFeelFirstBatch.TryDecode(ModHelper.GetModData(ExpansionMod.Id, DataKey, ""), out state))
                return true;
            if (!reported)
            {
                reported = true;
                log?.Warning("BetterFeel first-batch data is invalid. It will not be overwritten.");
            }
            return false;
        }

        internal static void Change(BetterFeelFirstBatch previous, BetterFeelFirstBatch next)
        {
            if (ReferenceEquals(previous, next)) return;
#if BRAINDANCE_BETTERFEEL_BATCH_QA
            if (IsQaMemory) { qaMemory = next; return; }
#endif
            ModHelper.SetModData(ExpansionMod.Id, DataKey, next.Encode());
        }

        private static int Day => StoreStation.Instance == null ? 0 : StoreStation.GetDayCounter();
        private static bool IsOwnTape(GameItem item) => item.identifier == ExpansionMod.MasterId ||
            item.identifier == ExpansionMod.CarrierId;

        internal static void BeginSupplierVisit(StoreClient client, PlayerStore store)
        {
            if (!enabled || Day <= 0 || !ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), client) ||
                !TryRead(out var started) || started.TrackingComplete || visits.TryGetValue(client, out _)) return;
            var visit = new SupplyVisit(store, Day);
            visits.Add(client, visit);
            client.OnDismiss += () =>
            {
                if (!enabled || !PlayerStore.HasInstance || !ReferenceEquals(visit.Store, PlayerStore.Instance) ||
                    visit.Run != PlayerStore.Instance.runID || !TryRead(out var state)) return;
                Change(state, state.CloseSupplyVisit(visit.Id));
                visits.Remove(client);
            };
        }

        internal static void MarkStock(StoreClient client, GameItem item, Guid physicalId)
        {
            if (physicalId != Guid.Empty && visits.TryGetValue(client, out var visit) &&
                !visit.Offered.TryGetValue(item, out _)) visit.Offered.Add(item, new OfferedTape(physicalId));
        }

        private sealed class OfferedTape
        {
            internal readonly Guid Id;
            internal OfferedTape(Guid id) { Id = id; }
        }

        private sealed class SupplyVisit
        {
            internal readonly Guid Id = Guid.NewGuid();
            internal readonly ConditionalWeakTable<GameItem, OfferedTape> Offered = new ConditionalWeakTable<GameItem, OfferedTape>();
            internal readonly PlayerStore Store;
            internal readonly string Run;
            internal readonly int Day;
            internal SupplyVisit(PlayerStore store, int day) { Store = store; Run = store.runID; Day = day; }
        }

        private sealed class Incoming
        {
            internal readonly Incoming? Parent;
            internal readonly SupplyVisit Visit;
            internal readonly StoreClient Client;
            internal readonly GameItem Item;
            internal readonly Guid PhysicalId;
            internal readonly int Cash;
            internal int NativePrice;
            internal Incoming(Incoming? parent, SupplyVisit visit, StoreClient client, GameItem item, Guid physicalId)
            { Parent = parent; Visit = visit; Client = client; Item = item; PhysicalId = physicalId; Cash = visit.Store.GetCash(); }
        }

        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.BuyItem), new[] { typeof(GameItem) })]
        private static class NativeCashBuy
        {
            private static void Prefix(PlayerStore __instance, GameItem __0, out Incoming? __state)
            {
                __state = null;
                if (!enabled || __0 == null || !IsOwnTape(__0) || GeneralHelper.IsItemOwned(__0) ||
                    !TryRead(out var saved) || saved.TrackingComplete) return;
                var actual = __instance.currentClientInstance?.GetClientBlueprint();
                if (actual == null || !visits.TryGetValue(actual, out var visit) || !ReferenceEquals(visit.Store, __instance) ||
                    visit.Run != __instance.runID || visit.Day != Day || !visit.Offered.TryGetValue(__0, out var physical) ||
                    ExpansionMod.ReadTape(__0)?.Instance != physical.Id) return;
                incoming = __state = new Incoming(incoming, visit, actual, __0, physical.Id);
            }

            private static void Postfix(PlayerStore __instance, Incoming? __state)
            {
                if (__state == null || __state.NativePrice <= 0 || !ReferenceEquals(incoming, __state) ||
                    !ReferenceEquals(__instance.currentClientInstance?.GetClientBlueprint(), __state.Client) ||
                    __state.Cash - __instance.GetCash() != __state.NativePrice || !GeneralHelper.IsItemOwned(__state.Item) ||
                    ExpansionMod.ReadTape(__state.Item)?.Instance != __state.PhysicalId || !TryRead(out var saved)) return;
                Change(saved, saved.AddPaidTape(__state.Visit.Id, __state.PhysicalId, __state.Visit.Day, __state.NativePrice));
            }

            private static void Finalizer(Incoming? __state)
            {
                if (__state != null && ReferenceEquals(incoming, __state)) incoming = __state.Parent;
            }
        }

        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnItemBought), new[] { typeof(GameItem), typeof(int) })]
        private static class CaptureNativeQuote
        {
            private static void Prefix(PlayerStore __instance, GameItem __0, int __1)
            {
                var context = incoming;
                // This native notification precedes collection; record its actual quoted amount
                // only inside BuyItem, then rely on the cash + ownership commit in its postfix.
                if (context != null && ReferenceEquals(context.Visit.Store, __instance) &&
                    ReferenceEquals(context.Item, __0)) context.NativePrice = __1;
            }
        }

        private sealed class Outgoing
        {
            internal readonly Outgoing? Parent;
            internal readonly GameItem Item;
            internal readonly Guid PhysicalId;
            internal readonly PlayerStore Store;
            internal readonly StoreClient Buyer;
            internal readonly int Day;
            internal bool Captured;
            internal Outgoing(Outgoing? parent, GameItem item, Guid physicalId, PlayerStore store, StoreClient buyer, int day)
            { Parent = parent; Item = item; PhysicalId = physicalId; Store = store; Buyer = buyer; Day = day; }
        }

        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.SellItem), new[] { typeof(GameItem) })]
        private static class NativeCashSell
        {
            private static void Prefix(PlayerStore __instance, GameItem __0, out Outgoing? __state)
            {
                __state = null;
                if (!enabled || __0 == null || !IsOwnTape(__0) || !GeneralHelper.IsItemOwned(__0) ||
                    Day <= 0) return;
                var buyer = __instance.currentClientInstance?.GetClientBlueprint();
                var tape = ExpansionMod.ReadTape(__0);
                if (buyer == null || tape == null || !TryRead(out var state) ||
                    !state.HasUnsoldTape(tape.Instance)) return;
                outgoing = __state = new Outgoing(outgoing, __0, tape.Instance, __instance, buyer, Day);
            }

            private static void Finalizer(Outgoing? __state)
            {
                if (__state != null && ReferenceEquals(outgoing, __state)) outgoing = __state.Parent;
            }
        }

        [HarmonyPatch(typeof(SoldItem), nameof(SoldItem.TrackItem), new[] { typeof(GameItem), typeof(StoreClient), typeof(int) })]
        private static class CountThePaidSale
        {
            private static void Postfix(GameItem __0, StoreClient __1, int __2)
            {
                var context = outgoing;
                if (context == null || context.Captured || __2 <= 0 || !ReferenceEquals(context.Item, __0) ||
                    !ReferenceEquals(context.Buyer, __1) || !PlayerStore.HasInstance ||
                    !ReferenceEquals(context.Store, PlayerStore.Instance) || Day != context.Day ||
                    !TryRead(out var saved)) return;
                context.Captured = true;
                Change(saved, saved.RecordCashSale(context.PhysicalId, context.Day, __2));
            }
        }
    }
}
