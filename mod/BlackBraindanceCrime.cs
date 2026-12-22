using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class BlackBraindanceCrime
    {
        internal const string CrimeId = "BRAINDANCE_EXPANSION_BLACK_TRAFFICKING";
        internal const string GeneralCrimeId = "CONTRABAND_TRAFFICKING";
        internal const string LabelKey = "black_braindance_trafficking_crime";

        private static string ClassifySale(string original, GameItem item)
        {
            if (item.identifier != ExpansionMod.MasterId && item.identifier != ExpansionMod.CarrierId)
                return original;
            // Called only after vanilla decides to record generic contraband for this sale.
            return ClassifyTape(original, ExpansionMod.ReadTape(item));
        }

        internal static string ClassifyTape(string original, Tape? tape) =>
            original == GeneralCrimeId && BlackLampRules.IsBlackOffer(tape) ? CrimeId : original;

        private static int AdjustSaleEvidence(int nativeAmount, GameItem item, StoreClient? buyer) =>
            buyer?.clientFaction == "FACTION_BLACK_MARKET"
                ? AdjustEvidence(ClassifySale(GeneralCrimeId, item), buyer.clientFaction, nativeAmount)
                : nativeAmount;

        // Native evidence has already been halved for Black Market clients.
        internal static int AdjustEvidence(string crime, string? faction, int nativeAmount) =>
            crime == CrimeId && faction == "FACTION_BLACK_MARKET" ? nativeAmount / 2 : nativeAmount;


        [HarmonyPatch(typeof(SecData), "CheckSoldContraband", new[] { typeof(GameItem), typeof(StoreClient) })]
        private static class SaleCrimePatch
        {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code = instructions.ToList();
                var commit = AccessTools.Method(typeof(SecData), "CommitCrime", new[] { typeof(string), typeof(int) });
                var classify = AccessTools.Method(typeof(BlackBraindanceCrime), nameof(ClassifySale));
                var adjust = AccessTools.Method(typeof(BlackBraindanceCrime), nameof(AdjustSaleEvidence));
                if (commit == null || classify == null || adjust == null) return code;
                int found = -1;
                for (int i = 0; i + 2 < code.Count; i++)
                {
                    if (code[i].opcode != OpCodes.Ldstr || !Equals(code[i].operand, GeneralCrimeId) ||
                        !code[i + 2].Calls(commit)) continue;
                    if (found >= 0) return code; // Unexpected layout: leave vanilla untouched.
                    found = i;
                }
                if (found >= 0)
                {
                    code.InsertRange(found + 2, new[] {
                        new CodeInstruction(OpCodes.Ldarg_1), new CodeInstruction(OpCodes.Ldarg_2),
                        new CodeInstruction(OpCodes.Call, adjust)
                    });
                    code.InsertRange(found + 1, new[] {
                        new CodeInstruction(OpCodes.Ldarg_1), new CodeInstruction(OpCodes.Call, classify)
                    });
                }
                return code;
            }
        }

        [HarmonyPatch(typeof(SecData), "GetCrimeString", new[] { typeof(string) })]
        private static class CrimeNamePatch
        {
            private static bool Prefix(string __0, ref string __result)
            {
                if (__0 != CrimeId) return true;
                __result = ExpansionMod.L(LabelKey);
                return false;
            }
        }

        [HarmonyPatch(typeof(SecData), "IsContrabandCrime", new[] { typeof(string) })]
        private static class ContrabandTotalPatch
        {
            private static bool Prefix(string __0, ref bool __result)
            {
                if (__0 != CrimeId) return true;
                __result = true;
                return false;
            }
        }
    }
}
