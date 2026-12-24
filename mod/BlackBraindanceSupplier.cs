using System;
using System.Collections.Generic;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class BlackBraindanceSupplier
    {
        private static readonly Func<StoreClient> Factory = Create;
        private static bool enabled;
        private static bool reportedConflict;
        private static ModLog? log;

        internal static void Enable(ModLog? modLog)
        {
            enabled = true;
            log = modLog;
            reportedConflict = false;
            ModHook.OnGameLoadedLate += RegisterOnLoad;
            ModHook.OnNewGameStarted += RegisterOnNew;
            EnsureRegistered();
        }

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnGameLoadedLate -= RegisterOnLoad;
            ModHook.OnNewGameStarted -= RegisterOnNew;
            var directory = StoreClientListDict.storeClientDict;
            if (directory != null && directory.TryGetValue(BlackLampRules.SupplierId, out var factory) &&
                ReferenceEquals(factory, Factory)) directory.Remove(BlackLampRules.SupplierId);
            log = null;
        }

        private static void RegisterOnLoad() => EnsureRegistered();
        private static void RegisterOnNew(string scenario) => EnsureRegistered();

        internal static bool EnsureRegistered()
        {
            var directory = StoreClientListDict.storeClientDict;
            if (!enabled || directory == null) return false;
            if (directory.TryGetValue(BlackLampRules.SupplierId, out var found))
            {
                if (ReferenceEquals(found, Factory)) return true;
                if (!reportedConflict)
                {
                    reportedConflict = true;
                    log?.Warning("Black braindance supplier ID already in use; neon invitation unavailable.");
                }
                return false;
            }
            directory.Add(BlackLampRules.SupplierId, Factory);
            return true;
        }

        private static StoreClient Create()
        {
            // The preview can construct a client. Nothing is spawned until the real offer dialogue ends.
            var client = new StoreClient
            {
                identifier = BlackLampRules.SupplierId,
                displayName = ExpansionMod.L("black_supplier_name"),
                spriteName = SpriteDict.GetRandomBMMaleSpriteName(),
                clientFaction = StoreClient.FACTION_LOWER,
                dismissable = true
            };
            StoreClientFactionSetup.InitScav(client);
            client.clientIntent = StoreClient.ClientIntent.SELL;
            ModHelper.SetClientSource(client, ExpansionMod.Id);
            bool offerAttempted = false;
            client.mainDialogue = new Dialogue();
            client.mainDialogue.Append(client.displayName, ExpansionMod.L("black_supplier_greet"))
                .NextDialogue().Append(client.displayName, ExpansionMod.L("black_supplier_offer"))
                .SetEndAction(() =>
                {
                    if (offerAttempted || !enabled || !PlayerStore.HasInstance) return;
                    var store = PlayerStore.Instance;
                    if (!ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), client)) return;
                    offerAttempted = true;
                    int listed = PlaceStock(store);
                    ConfigureWholesale(client, listed, RNG.GetRandomInt);
                    client.OnIntroduced();
                });
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }

        [HarmonyPatch(typeof(StoreClientManager), "HandleNormalClient")]
        private static class NormalCustomerQueue
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(StoreClientManager __instance)
            {
                if (!enabled) return;
                // Vanilla adds both dark-lamp invitees and random customers in this phase.
                // Keep its roll, quota and tracking intact, but move our existing invitee
                // to the end of this group, before any later phases add their customers.
                MoveToEndOfNormalQueue(__instance.GetClientStack());
            }
        }

        internal static void MoveToEndOfNormalQueue(List<StoreClient> queue)
        {
            int index = queue.FindIndex(client => client != null && client.identifier == BlackLampRules.SupplierId);
            if (index < 0 || index == queue.Count - 1) return;
            var client = queue[index];
            queue.RemoveAt(index);
            queue.Add(client);
        }

        internal static int StockCount(Func<int, int, int> inclusiveRoll)
        {
            int min = Balance.Int("supply.black_smuggler_count_min", 2, 1, 3, "暗灯黑超梦走私贩每次带货下限");
            int max = Balance.Int("supply.black_smuggler_count_max", 3, 1, 3, "暗灯黑超梦走私贩每次带货上限");
            return inclusiveRoll(min, Math.Max(min, max));
        }

        // Wholesale belongs to the seller-to-player transaction only. Use the
        // native offer and only enable it after at least two items were actually listed.
        internal static void ConfigureWholesale(StoreClient client, int listed, Func<int, int, int> inclusiveRoll)
        {
            if (listed < 2 || client.clientIntent != StoreClient.ClientIntent.SELL) return;
            int min = Balance.Int("supply.black_smuggler_wholesale_min", 10, 0, 99, "黑超梦走私贩向玩家提供的整批进货折扣下限（%）。");
            int max = Balance.Int("supply.black_smuggler_wholesale_max", 20, 0, 99, "黑超梦走私贩向玩家提供的整批进货折扣上限（%）。");
            int rate = inclusiveRoll(min, Math.Max(min, max));
            if (rate > 0) client.SetWholesale(rate);
        }

        private static long EstimatePriceBand(PlayerStore store, Tape tape)
        {
            int markup = tape.Content.EffectiveContrabandLevel == 1 ? store.contrabandMarkupLow :
                tape.Content.EffectiveContrabandLevel == 2 ? store.contrabandMarkupMid : store.contrabandMarkupHigh;
            int price = TapeMarketRules.Baseline(tape);
            return price + (long)Math.Round((decimal)price * markup / 100m, MidpointRounding.ToEven);
        }

        private static int PlaceStock(PlayerStore store)
        {
            int count = StockCount(RNG.GetRandomInt);
            var prices = new System.Collections.Generic.HashSet<long>();
            int listed = 0;
            for (int i = 0; i < count; i++)
            {
                var item = ModHelper.SpawnItem(ExpansionMod.MasterId);
                if (item == null) break;
                var raw = ExpansionMod.ReadTape(item);
                Tape? selected = null;
                long valueBand = 0;
                if (raw?.Role == TapeRole.Raw)
                {
                    // Prefer different price points. Bound rerolls for custom catalogs with only one band.
                    for (int attempt = 0; attempt < 12; attempt++)
                    {
                        var candidate = ConfirmedThemeCatalog.FreshSupply(raw, black: true, day: StoreStation.GetDayCounter());
                        if (!BlackLampRules.IsBlackOffer(candidate) || candidate == null) break;
                        selected = candidate;
                        valueBand = EstimatePriceBand(store, candidate);
                        if (!prices.Contains(valueBand)) break;
                    }
                }
                if (selected != null)
                {
                    ExpansionMod.WriteTape(item, selected);
                    if (ContrabandHelper.IsContraband(item) &&
                        store.TryAddDirectSellingItemToTable(item, isOwend: false, isStolen: false))
                    {
                        prices.Add(valueBand);
                        listed++;
                        continue;
                    }
                }
                if (item.parentInventory == null) item.Destroy();
                log?.Log("Black braindance supplier could not list the remaining tapes.");
                break;
            }
            return listed;
        }
    }
}