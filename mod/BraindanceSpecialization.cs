using System;
using System.Collections.Generic;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class BraindanceSpecialization
    {
        internal const string Id = "braindance_expansion.braindance_shop";
        private const string GrantKey = "braindance_shop_kit_v1";
        private const string ApprenticeKey = "apprentice_kit_v1";
        private const int ActiveKit = 1, Cutter = 2, Cell = 4, Chip = 8, Sign = 16, Master = 32;
        private const string StarterValueTag = "braindance_expansion.starter_tape_value_v1";
        private static bool granting;
        private static ModLog? log;
        internal static int TapeCount => Balance.Int("scenario.shop_tapes", 2, 1, 3, "超梦专卖店与剪辑学徒获赠的低复杂度母带张数。");
        private static int BlankCount => Balance.Int("scenario.shop_blank", 3, 0, 3, "仅供旧版专卖店补发未交付的空白盘。");
        private static int Cash => Balance.Int("scenario.shop_cash", 100, 0, 1000000, "超梦专卖店开局实际持有的信用点，不叠加原版起始现金。");
        private static int PowerPercent => Balance.Int("scenario.shop_power_percent", 60, 1, 99, "超梦专卖店赠品电池的充电百分比，按原版电池实际最大容量换算。");

        internal static void Enable(ModLog? logger)
        {
            log = logger;
            ModHelper.AddStartingScenario(ExpansionMod.Id, Id,
                () => ExpansionMod.L("scenario_shop_title"), () => ExpansionMod.L("scenario_shop_desc"),
                new Func<string>[] {
                    () => ExpansionMod.L("scenario_shop_tapes", TapeCount),
                    () => ExpansionMod.L("scenario_shop_tools"),
                    () => ExpansionMod.L("scenario_shop_machine", PowerPercent),
                    () => ExpansionMod.L("scenario_shop_cash", Cash)
                }, StartShop, iconKey: ExpansionMod.Id + ":bd-specialization-shop-b");
            ModHook.OnGameLoadedLate += Resume;
            ModHook.OnShutterOpenedLate += RetryShopHandbook;
        }

        internal static void Disable()
        {
            ModHook.OnGameLoadedLate -= Resume;
            ModHook.OnShutterOpenedLate -= RetryShopHandbook;
            ModHelper.RemoveStartingScenarios(ExpansionMod.Id);
            log = null;
        }

        // Only change the visible presentation list. Registration and stored scenario ID stay the same.
        [HarmonyPatch(typeof(StartingScenario), nameof(StartingScenario.GetVisible))]
        private static class SpecializationOrder
        {
            private static void Postfix(List<StartingScenario> __result)
            {
                int shop = __result.FindIndex(s => s.id == Id);
                int water = __result.FindIndex(s => s.id == "water_merchant" && !s.IsMod);
                if (shop < 0 || water < 0 || shop == water + 1) return;
                var entry = __result[shop];
                __result.RemoveAt(shop);
                __result.Insert(water + (shop < water ? 0 : 1), entry);
            }
        }

        // Keep the previously saved price on legacy starter tapes until edited. New tapes never get this override.
        internal static int Price(GameItem item, Tape tape) =>
            tape.Role == TapeRole.Finished && tape.Source == Guid.Empty && item.ReadTagInt(StarterValueTag) > 0
                ? item.ReadTagInt(StarterValueTag) : TapeMarketRules.Baseline(tape);

        internal static void ClearStarterEstimate(GameItem item) =>
            item.ModifyTag(StarterValueTag, flag => { flag.SetInt(0); flag.SetEnabled(false); }, skipValidate: true);

        // A pending kit stores its tape count at the time of the grant. Reopening the
        // shop or changing the config cannot turn a completed kit into another supply.
        internal static bool KitStarted => (ModHelper.GetModDataInt(ExpansionMod.Id, ApprenticeKey, 0) & ActiveKit) != 0;

        internal static void StartApprenticeKit()
        {
            if (!KitStarted) ModHelper.SetModDataInt(ExpansionMod.Id, ApprenticeKey, ActiveKit | (TapeCount << 8));
        }

        private static void StartShop()
        {
            if (!PlayerStore.HasInstance || !ModHelper.IsStartingScenario(Id) || KitStarted ||
                ModHelper.GetModDataInt(ExpansionMod.Id, GrantKey, 0) != 0) return;
            var store = PlayerStore.Instance;
            store.ModCash(Cash - store.GetCash(), false);
            StartApprenticeKit();
            DeliverApprenticeKit();
        }

        internal static void DeliverApprenticeKit()
        {
            if (granting || !PlayerStore.HasInstance) return;
            var shop = EmporiumEntry.Instance;
            if (shop == null) return;
            int done = ModHelper.GetModDataInt(ExpansionMod.Id, ApprenticeKey, 0);
            if ((done & ActiveKit) == 0) return;
            int quantity = (done >> 8) & 3;
            granting = true;
            try
            {
                void Give(int bit, Func<GameItem?> make)
                {
                    if ((done & bit) != 0 || !EditorStarterGrant.TryPlace(shop, make())) return;
                    done |= bit;
                    ModHelper.SetModDataInt(ExpansionMod.Id, ApprenticeKey, done);
                }
                Give(Cutter, MakeWornCutter);
                Give(Chip, () => ModHelper.SpawnItem(EditorCommerceRules.RoughCutChipId));
                Give(Cell, MakeBattery);
                Give(Sign, () => ModHelper.SpawnItem(BuybackRules.SignId));
                for (int i = 0; i < quantity; i++)
                    Give(Master << i, () => MakeTape(true));
                EditorStarterGrant.TryHandbook(shop);
            }
            catch (Exception e) { log?.Warning("Apprentice supplies pending: " + e.GetType().Name); }
            finally { granting = false; }
        }

        private static GameItem? MakeWornCutter()
        {
            var item = EditorCommerce.SpawnRoughCutter();
            return item == null ? null : ItemFeatureHelper.SetShabby(item);
        }

        private static void Resume()
        {
            // Never infer a cash or equipment entitlement from a missing kit record.
            if (ModHelper.IsStartingScenario(Id) && ModHelper.GetModDataInt(ExpansionMod.Id, GrantKey, 0) != 0)
                ResumeLegacyKit();
            RetryShopHandbook();
        }

        private static void RetryShopHandbook()
        {
            if (granting || !PlayerStore.HasInstance || !ModHelper.IsStartingScenario(Id) || KitStarted) return;
            var shop = EmporiumEntry.Instance;
            if (shop == null) return;
            try { EditorStarterGrant.TryHandbook(shop); }
            catch (Exception e) { log?.Warning("Shop handbook pending: " + e.GetType().Name); }
        }

        private static void ResumeLegacyKit()
        {
            if (granting || !PlayerStore.HasInstance || !ModHelper.IsStartingScenario(Id) || EmporiumEntry.Instance == null) return;
            var shop = EmporiumEntry.Instance;
            int done = ModHelper.GetModDataInt(ExpansionMod.Id, GrantKey, 0);
            granting = true;
            try
            {
                void Mark(int bit)
                {
                    done |= bit;
                    ModHelper.SetModDataInt(ExpansionMod.Id, GrantKey, done);
                }
                void Give(int bit, Func<GameItem?> make)
                {
                    if ((done & bit) != 0) return;
                    GameItem? item = null;
                    try
                    {
                        item = make();
                        if (item != null && SafeOwnedPlacement.TryPlaceStarterGift(shop, item))
                            Mark(bit);
                    }
                    finally { if (item != null && item.parentInventory == null) item.Destroy(); }
                }
                Give(2, MakeWornCopier);
                Give(4, MakeBattery);
                for (int i = 0; i < BlankCount; i++)
                    Give(8 << i, () => ModHelper.SpawnItem(ExpansionMod.CarrierId));
                for (int i = 0; i < TapeCount; i++)
                    Give(64 << i, () => MakeTape(false));
            }
            catch (Exception e) { log?.Warning("Braindance specialization kit is incomplete: " + e.GetType().Name); }
            finally { granting = false; }
        }

        private static GameItem? MakeWornCopier()
        {
            var item = ModHelper.SpawnItem(ExpansionMod.MachineId);
            return item == null ? null : ItemFeatureHelper.SetShabby(item);
        }

        // Set charge exactly as the original partial-battery factory does, including sprite refresh.
        private static GameItem? MakeBattery()
        {
            var item = DirectoryMaster.Item("energy_credit", true);
            if (item == null) return null;
            int capacity = item.ReadTagInt("power_source_item_max_energy");
            if (capacity < 2) { item.Destroy(); return null; }
            int energy = Math.Max(1, Math.Min(capacity - 1, (int)(((long)capacity * PowerPercent + 50) / 100)));
            PowerHelper.SetPowerSourceAt(item, energy);
            return item;
        }

        private static GameItem? MakeTape(bool master)
        {
            var themes = ConfirmedThemeCatalog.Ordinary();
            if (themes.Length == 0)
            {
                ConfirmedThemeCatalog.Load(log);
                themes = ConfirmedThemeCatalog.Ordinary();
            }
            if (themes.Length == 0) return null;
            var item = ModHelper.SpawnItem(ExpansionMod.MasterId);
            var raw = ExpansionMod.ReadTape(item);
            if (item == null || raw == null) { item?.Destroy(); return null; }
            var tape = master
                ? StarterTapeRules.ChooseRaw(themes, raw.Instance, raw.Complexity, n => UnityEngine.Random.Range(0, n))
                : StarterTapeRules.Choose(themes, raw.Instance, Guid.NewGuid(), raw.Complexity,
                    n => UnityEngine.Random.Range(0, n));
            if (tape == null) { item.Destroy(); return null; }
            ExpansionMod.WriteTape(item, tape);
            return item;
        }
    }
}
