using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace BraindanceExpansion
{
    // Stock and the native transaction observations live only while this precise vendor is at the counter.
    internal static class BetterFeelAdMerchant
    {
        private static ConditionalWeakTable<StoreClient, Visit> visits =
            new ConditionalWeakTable<StoreClient, Visit>();
        [ThreadStatic] private static Payment? payment;
        private static bool enabled;
        private static ModLog? log;

        private static int Day => StoreStation.Instance == null ? 0 : StoreStation.GetDayCounter();
        internal static bool HasLiveOffer => PlayerStore.HasInstance && Current(PlayerStore.Instance, out _);

        internal static void Enable(ModLog? logger)
        {
            enabled = true;
            log = logger;
            ModHook.OnGameLoadedInit += Reset;
            ModHook.OnNewGameStarted += NewRun;
        }

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnGameLoadedInit -= Reset;
            ModHook.OnNewGameStarted -= NewRun;
            Reset();
            log = null;
        }

        private static void NewRun(string _) => Reset();
        private static void Reset()
        {
            visits = new ConditionalWeakTable<StoreClient, Visit>();
            payment = null;
        }

        internal static bool IsCurrent(StoreClient client, out PlayerStore store)
        {
            store = null!;
            if (!enabled || !PlayerStore.HasInstance || !BetterFeelSupply.HasUsableCard()) return false;
            store = PlayerStore.Instance;
            return store.isClientArrived && ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), client);
        }

        private static bool Current(PlayerStore store, out Visit visit)
        {
            visit = null!;
            var client = store.currentClientInstance?.GetClientBlueprint();
            if (client == null || !IsCurrent(client, out var actual) || !ReferenceEquals(store, actual) ||
                !visits.TryGetValue(client, out var found) || !found.SameRun(store) || found.Day != Day || found.Closed)
                return false;
            visit = found;
            return true;
        }

        internal static bool OfferStock(StoreClient client, bool introductory, out bool counterFull)
        {
            counterFull = false;
            if (!IsCurrent(client, out var store) || Day <= 0 || visits.TryGetValue(client, out _) ||
                !BetterFeelBatchTracking.TryRead(out var state) ||
                !(introductory ? state.MayQueueIntro(Day) : state.MayQueuePhone(Day))) return false;
            var shop = EmporiumEntry.Instance;
            var front = shop?.frontInvinvElement;
            if (shop == null || front == null || introductory &&
                (shop.GetAllNonOwnedItem().Count != 0 || StockPageHelper.HasHeldStock(client))) return false;

            var visit = new Visit(store, client, introductory, Day, state.PhoneDue);
            bool exposed = false;
            try
            {
                foreach (var product in EditorCommerceRules.AdvertisingChips)
                {
                    var flag = Flag(product);
                    if (flag == BetterFeelChips.None || (state.Missing & flag) == 0) continue;
                    var item = ModHelper.SpawnItem(product.Id);
                    if (item == null) return false;
                    visit.Stock.Add(new StockLine(item, flag));
                    if (item.parentInventory != null || item.unitCount != 1) return false;
                    item.mayStackItemFunc = (first, second) => false;
                    ModHelper.SetItemOwnerShip(item, false);
                    if (GraphUtils.TryAcceptAll(front, item, 1) != 0)
                    {
                        // These chips each need one cell. A lock can also reject placement.
                        counterFull = front.inventoryShape != null && !front.HasFreeCell();
                        return false;
                    }
                    if (!ReferenceEquals(item.parentInventory, front) || GeneralHelper.IsItemOwned(item)) return false;
                }
                if (visit.Stock.Count != (state.Missing == BetterFeelChips.Both ? 2 : 1)) return false;
                if (introductory)
                {
                    var next = state.ShowIntro(visit.Day);
                    if (ReferenceEquals(next, state)) return false;
                    BetterFeelBatchTracking.Change(state, next);
                }
                visits.Add(client, visit);
                client.OnDismiss += () => Close(visit);
                exposed = true;
                return true;
            }
            finally
            {
                if (!exposed)
                    foreach (var line in visit.Stock)
                        if (!GeneralHelper.IsItemOwned(line.Item)) line.Item.Destroy();
            }
        }

        private static BetterFeelChips Flag(EditorStockProduct product) =>
            product.Edit == EditKind.ExplicitAdvertising ? BetterFeelChips.Explicit :
            product.Edit == EditKind.HiddenAdvertising ? BetterFeelChips.Hidden : BetterFeelChips.None;

        private static void Close(Visit visit)
        {
            if (visit.Closed || !enabled || !PlayerStore.HasInstance || !visit.SameRun(PlayerStore.Instance)) return;
            if (payment != null && ReferenceEquals(payment.Visit, visit))
            {
                visit.Closing = true;
                return;
            }
            // The native dismissal removes every non-owned counter item.
            // Only restore recorded purchases, never the remaining seller stock.
            foreach (var line in visit.Stock)
                if (line.PaidPrice > 0) EnsurePaidOwnership(line);
            visit.Closed = true;
            visits.Remove(visit.Client);
            if (!BetterFeelBatchTracking.TryRead(out var state)) return;
            var closed = visit.Intro ? state.EndIntro(Math.Max(Day, visit.Day)) : state.EndPhoneVisit();
            BetterFeelBatchTracking.Change(state, closed);
        }

        private static bool MayPurchase(Visit visit, BetterFeelChips choice) =>
            BetterFeelBatchTracking.TryRead(out var state) &&
            BetterFeelCheckout.ExpectedPrice(state, choice, visit.Intro, visit.Day, visit.PhoneDue, visit.Paid) > 0;

        // Use the actual native quote, including perfume, health, events and other native
        // features. The state machine only authorizes which physical chips may be bought.
        private static int NativeQuote(StockLine line)
        {
            long amount = line.Item.GetNegociatedValue();
            return amount > 0 && amount <= int.MaxValue / 2 ? (int)amount : 0;
        }

        private static bool Bundle(Visit visit)
        {
            if (!visit.Intro || visit.Paid != BetterFeelChips.None || visit.Stock.Count != 2 ||
                !MayPurchase(visit, BetterFeelChips.Both))
                return false;
            var shop = EmporiumEntry.Instance;
            if (shop == null || shop.backInvinvElement == null) return false;
            var nonOwned = shop.GetAllNonOwnedItem();
            BetterFeelChips onScale = BetterFeelChips.None;
            bool other = StockPageHelper.HasHeldStock(visit.Client);
            foreach (var item in nonOwned)
            {
                var line = visit.Find(item);
                if (line == null || !ReferenceEquals(item.parentInventory, shop.backInvinvElement) ||
                    item.unitCount != 1 || (onScale & line.Flag) != 0) other = true;
                else onScale |= line.Flag;
            }
            return BetterFeelCheckout.MayOfferNativeBundle(visit.Intro, visit.Paid, onScale, nonOwned.Count, other);
        }

        [HarmonyPatch(typeof(NegociationUIManager), "BuildSelling")]
        private static class NativeBulkOffer
        {
            private static void Prefix(StoreClient __0)
            {
                if (!enabled || !PlayerStore.HasInstance || !Current(PlayerStore.Instance, out var visit) ||
                    !ReferenceEquals(visit.Client, __0)) return;
                __0.isOfferWholesale = false;
                if (Bundle(visit)) __0.SetWholesale(BetterFeelCheckout.IntroPairDiscount);
            }
        }

        [HarmonyPatch(typeof(NegociationUIManager), nameof(NegociationUIManager.OnBuyAllClick))]
        private static class ExactPairThroughDefaultButton
        {
            private static bool Prefix(NegociationUIManager __instance)
            {
                if (!enabled || !PlayerStore.HasInstance || !Current(PlayerStore.Instance, out var visit) ||
                    !Bundle(visit)) return true;
                if (!NegociationUIManager.IsTradeLocked() && !visit.Client.isBusinessComplete)
                {
                    visit.Client.SetWholesale(BetterFeelCheckout.IntroPairDiscount);
                    __instance.OnWholesaleClick();
                }
                return false;
            }
        }

        [HarmonyPatch(typeof(NegociationUIManager), nameof(NegociationUIManager.OnWholesaleClick))]
        private static class NativeBulkPayment
        {
            private static bool Prefix(out Payment? __state)
            {
                __state = null;
                if (!enabled || !PlayerStore.HasInstance || !Current(PlayerStore.Instance, out var visit)) return true;
                if (payment != null || !Bundle(visit) || !visit.Client.isOfferWholesale) return false;
                var transaction = new Payment(visit, visit.Stock.ToArray(), BetterFeelChips.Both, true);
                if (!transaction.Valid || visit.Store.GetWholesalePrice() != transaction.Amount ||
                    !visit.Store.CanPay(transaction.Amount)) return false;
                __state = payment = transaction;
                return true;
            }

            private static void Postfix(Payment? __state) => Commit(__state);
            private static void Finalizer(Payment? __state) => Clear(__state);
        }

        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.BuyItem), new[] { typeof(GameItem) })]
        private static class NativeSinglePayment
        {
            private static bool Prefix(PlayerStore __instance, GameItem __0, out Payment? __state)
            {
                __state = null;
                if (!enabled || !Current(__instance, out var visit)) return true;
                var item = visit.Find(__0);
                if (item == null) return true;
                var scale = EmporiumEntry.Instance?.backInvinvElement;
                if (payment != null || scale == null || !ReferenceEquals(__0.parentInventory, scale) ||
                    __0.unitCount != 1 || GeneralHelper.IsItemOwned(__0) ||
                    !MayPurchase(visit, item.Flag)) return false;
                var transaction = new Payment(visit, new[] { item }, item.Flag, false);
                if (!transaction.Valid || !__instance.CanPay(transaction.Amount)) return false;
                __state = payment = transaction;
                return true;
            }

            private static void Postfix(Payment? __state) => Commit(__state);
            private static void Finalizer(Payment? __state) => Clear(__state);
        }

        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnItemBought), new[] { typeof(GameItem), typeof(int) })]
        private static class CaptureNativePrice
        {
            private static void Prefix(PlayerStore __instance, GameItem __0, int __1)
            {
                var pending = payment;
                if (pending == null || !ReferenceEquals(pending.Visit.Store, __instance) ||
                    !ReferenceEquals(__instance.currentClientInstance?.GetClientBlueprint(), pending.Visit.Client)) return;
                foreach (var line in pending.Lines)
                    if (ReferenceEquals(line.Item, __0) && !GeneralHelper.IsItemOwned(__0))
                    {
                        if (pending.Observed.ContainsKey(line)) pending.Invalid = true;
                        else pending.Observed.Add(line, __1);
                    }
            }
        }

        private static void Commit(Payment? pending)
        {
            if (pending == null || !ReferenceEquals(payment, pending) || !PlayerStore.HasInstance ||
                !pending.Visit.SameRun(PlayerStore.Instance) || pending.Visit.Day != Day) return;
            var store = pending.Visit.Store;
            // Vanilla may decline a newly locked trade before changing anything.
            if (pending.Observed.Count == 0 && pending.Before == store.GetCash()) return;
            var shop = EmporiumEntry.Instance;
            if (shop == null || !pending.Valid || pending.Invalid || pending.Observed.Count != pending.Lines.Length ||
                !BetterFeelCheckout.ExactPayment(pending.Before, store.GetCash(), pending.Amount))
            { Warn(pending); return; }
            foreach (var line in pending.Lines)
            {
                if (!pending.Observed.TryGetValue(line, out int price) ||
                    price != pending.Expected[line] ||
                    !HasReceipt(line.Item, price) || line.Item.parentInventory == null)
                { Warn(pending); return; }
            }
            // Cash debit, the native purchase event and the receipt must all agree.
            // An owned chip on the outside counter is still a valid purchase.
            foreach (var line in pending.Lines)
            {
                line.PaidPrice = pending.Observed[line];
                EnsurePaidOwnership(line);
            }
            foreach (var line in pending.Lines)
                if (!GeneralHelper.IsItemOwned(line.Item)) { Warn(pending); return; }
            if (!BetterFeelBatchTracking.TryRead(out var state)) { Warn(pending); return; }
            var next = state.RecordVerifiedNativeChipSale(pending.Choice, pending.Visit.Intro, pending.Visit.Day,
                pending.Visit.PhoneDue, pending.Visit.Paid);
            if (ReferenceEquals(next, state)) { Warn(pending); return; }
            BetterFeelBatchTracking.Change(state, next);
            pending.Visit.Paid |= pending.Choice;
        }

        private static bool HasReceipt(GameItem item, int price) =>
            price > 0 && item.IsTag("BOUGHT_PRICE_TAG") && item.GetTagReadonly("BOUGHT_PRICE_TAG").GetInt() == price;

        private static void EnsurePaidOwnership(StockLine line)
        {
            var item = line.Item;
            var shop = EmporiumEntry.Instance;
            if (shop == null || item.unitCount != 1 || GeneralHelper.IsItemOwned(item) ||
                !HasReceipt(item, line.PaidPrice) ||
                !(ReferenceEquals(item.parentInventory, shop.frontInvinvElement) ||
                  ReferenceEquals(item.parentInventory, shop.backInvinvElement))) return;
            GeneralHelper.SetItemOwned(item);
        }

        private static void Warn(Payment pending) =>
            log?.Warning("BetterFeel native chip payment could not be reconciled; no ledger entry was written (" +
                pending.Choice + ", day " + pending.Visit.Day + ").");

        private static void Clear(Payment? pending)
        {
            if (pending == null || !ReferenceEquals(payment, pending)) return;
            payment = null;
            if (pending.Visit.Closing) Close(pending.Visit);
        }

        private sealed class StockLine
        {
            internal readonly GameItem Item;
            internal readonly BetterFeelChips Flag;
            internal int PaidPrice;
            internal StockLine(GameItem item, BetterFeelChips flag) { Item = item; Flag = flag; }
        }

        private sealed class Visit
        {
            internal readonly PlayerStore Store;
            internal readonly StoreClient Client;
            internal readonly string Run;
            internal readonly bool Intro;
            internal readonly int Day;
            internal readonly int PhoneDue;
            internal readonly List<StockLine> Stock = new List<StockLine>(2);
            internal BetterFeelChips Paid;
            internal bool Closing;
            internal bool Closed;
            internal Visit(PlayerStore store, StoreClient client, bool intro, int day, int phoneDue)
            { Store = store; Client = client; Run = store.runID; Intro = intro; Day = day; PhoneDue = phoneDue; }
            internal bool SameRun(PlayerStore store) => ReferenceEquals(Store, store) && Run == store.runID;
            internal StockLine? Find(GameItem item) => Stock.Find(line => ReferenceEquals(line.Item, item));
        }

        private sealed class Payment
        {
            internal readonly Visit Visit;
            internal readonly StockLine[] Lines;
            internal readonly BetterFeelChips Choice;
            internal readonly int Amount;
            internal readonly int Before;
            internal readonly Dictionary<StockLine, int> Expected = new Dictionary<StockLine, int>();
            internal readonly Dictionary<StockLine, int> Observed = new Dictionary<StockLine, int>();
            internal readonly bool Valid;
            internal bool Invalid;
            internal Payment(Visit visit, StockLine[] lines, BetterFeelChips choice, bool wholesale)
            {
                Visit = visit; Lines = lines; Choice = choice; Before = visit.Store.GetCash();
                int total = 0;
                foreach (var line in lines)
                {
                    int price = NativeQuote(line);
                    if (price <= 0) return;
                    total += price;
                    int paid = wholesale ? RNG.CalculatePercentageOff(price, visit.Client.wholesaleDiscount) : price;
                    if (paid <= 0) return;
                    Expected.Add(line, paid);
                }
                Amount = wholesale ? RNG.CalculatePercentageOff(total, visit.Client.wholesaleDiscount) : total;
                Valid = Amount > 0;
            }
        }
    }
}
