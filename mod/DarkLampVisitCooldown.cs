using System;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class DarkLampVisitCooldown
    {
        private const string SavePrefix = "dark_lamp_last_visit_";
        private static bool enabled;

        internal static void Enable() => enabled = true;
        internal static void Disable() => enabled = false;

        internal static int MinimumGap(string target)
        {
            if (target == BlackLampRules.SupplierId)
                return Balance.Int("supply.black_smuggler_visit_gap_days", 4, 4, 365,
                    "黑超梦走私贩两次来访的最小日期差（游戏日）");
            if (target == "foodThief" || target == "pettyThief" || target == "thief")
            {
                int skip = Balance.Int("supply.dark_lamp_native_skip_days", 0, 0, 364,
                    "原版暗灯额外冷却天数。0 沿用原版，1 恢复早期版本的额外冷却。");
                return skip == 0 ? 0 : 1 + skip;
            }
            return 0;
        }

        internal static int LastVisit(string target) => ModHelper.GetModDataInt(ExpansionMod.Id, SavePrefix + target, 0);

        internal static bool IsCoolingDown(int lastDay, int day, int minimumGap) =>
            lastDay > 0 && day >= lastDay && (long)day - lastDay < minimumGap;

        [HarmonyPatch(typeof(StoreClientManager), "TrackClientVisit", new[] { typeof(StoreClient) })]
        private static class RecordActualArrival
        {
            private static void Postfix(StoreClient __0)
            {
                if (!enabled || __0 == null || StoreStation.Instance == null ||
                    MinimumGap(__0.identifier) == 0) return;
                int day = StoreStation.GetDayCounter();
                if (day > 0)
                    ModHelper.SetModDataInt(ExpansionMod.Id, SavePrefix + __0.identifier, day);
            }
        }

        [HarmonyPatch(typeof(BlackLampHelper), nameof(BlackLampHelper.GetChanceForTarget))]
        private static class SuppressInvitation
        {
            private static bool Prefix(string __0, ref int __result)
            {
                if (!enabled || !PlayerStore.HasInstance || StoreStation.Instance == null) return true;
                int gap = MinimumGap(__0);
                if (gap == 0) return true;
                int lastDay = ModHelper.GetModDataInt(ExpansionMod.Id, SavePrefix + __0, 0);
                if (!IsCoolingDown(lastDay, StoreStation.GetDayCounter(), gap)) return true;
                __result = 0;
                return false;
            }
        }
    }
}
