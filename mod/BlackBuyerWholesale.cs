using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class BlackBuyerWholesale
    {
        private sealed class VisitRate { internal readonly int Percent; internal VisitRate(int percent) => Percent = percent; }
        private static readonly ConditionalWeakTable<StoreClient, VisitRate> Rates = new ConditionalWeakTable<StoreClient, VisitRate>();
        [ThreadStatic] private static Dictionary<GameItem, long>? activeBatch;
        [ThreadStatic] private static GameItem? pricingItem;
        private static ModLog? log;
        private static bool enabled;
        private static bool? tabletReady, confirmationReady, checkoutReady;
        // Harmony may rebuild any one method after another mod changes its patches.
        // Keep the entire discount inactive until all three layouts are recognized.
        private static bool Ready => enabled && tabletReady == true && confirmationReady == true && checkoutReady == true;

        internal static void Enable(ModLog? logger)
        {
            log = logger;
            enabled = true;
            WarnIfIncompatible();
        }

        internal static void Disable()
        {
            enabled = false;
            log = null;
        }

        private static void WarnIfIncompatible()
        {
            if (tabletReady == false || confirmationReady == false || checkoutReady == false)
                log?.Warning("Black Braindance bulk discount disabled. Unexpected negotiation IL in" +
                    (tabletReady == false ? " BuildBuying" : "") +
                    (confirmationReady == false ? " GetMultiSellValue" : "") +
                    (checkoutReady == false ? " SellMultiple" : "") + ". Using native prices.");
        }

        internal static void Configure(StoreClient client)
        {
            // A visual preview can create a blueprint. Roll only when the actual customer arrives.
            client.OnArrival += () =>
            {
                if (Ready) Rates.GetValue(client, _ => new VisitRate(Roll(RNG.GetRandomInt)));
            };
        }

        internal static int Roll(Func<int, int, int> inclusiveRoll)
        {
            int min = Balance.Int("buyers.black_wholesale_min", 10, 0, 99, "黑超梦买家整批报价折扣下限（%）");
            int max = Balance.Int("buyers.black_wholesale_max", 20, 0, 99, "黑超梦买家整批报价折扣上限（%）");
            return inclusiveRoll(min, Math.Max(min, max));
        }

        private static int Percent(List<GameItem> items)
        {
            if (!Ready || items.Count < 2 || !PlayerStore.HasInstance) return 0;
            var buyer = PlayerStore.Instance.currentClientInstance?.GetClientBlueprint();
            return buyer != null && Rates.TryGetValue(buyer, out var rate) ? rate.Percent : 0;
        }

        // Native wholesale subtracts the truncated percentage of the whole sum.
        internal static long Discounted(long sum, int percent) => sum - sum * percent / 100;

        private static int BatchTotal(List<GameItem> items, int original)
        {
            int percent = Percent(items);
            return percent == 0 ? original : (int)Discounted(original, percent);
        }

        private static string TotalLabel(string original, List<GameItem> items)
        {
            int percent = Percent(items);
            return percent > 0 ? ExpansionMod.L("buyer_black_wholesale_total", percent) : original;
        }

        [HarmonyPatch(typeof(NegociationUIManager), "GetMultiSellValue")]
        private static class ConfirmQuote
        {
            [HarmonyPriority(Priority.Last)]
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source) =>
                PatchQuote(source, false);
        }

        [HarmonyPatch(typeof(NegociationUIManager), "BuildBuying")]
        private static class TabletQuote
        {
            [HarmonyPriority(Priority.Last)]
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source) =>
                PatchQuote(source, true);
        }

        private static int Unique(List<CodeInstruction> code, Predicate<CodeInstruction> match)
        {
            int first = code.FindIndex(match);
            return first < 0 || code.FindIndex(first + 1, match) >= 0 ? -1 : first;
        }

        private static int UniqueCall(List<CodeInstruction> code, MethodInfo? method, Type result, bool isStatic)
        {
            if (method == null || method.IsStatic != isStatic || method.ReturnType != result) return -1;
            int index = Unique(code, step => step.Calls(method));
            return index >= 0 && code[index].opcode == (isStatic ? OpCodes.Call : OpCodes.Callvirt) ? index : -1;
        }

        private static int FindCashierDisplayTotal(List<CodeInstruction> code)
        {
            int index = Unique(code, step => step.operand is MethodInfo method && method.Name == "DisplayTotal" &&
                method.DeclaringType?.FullName == "BetterCashier.CashierPricePass" &&
                method.DeclaringType.Assembly.GetName().Name == "BetterCashier");
            return index >= 0 && code[index].operand is MethodInfo call &&
                call.GetParameters() is ParameterInfo[] args && args.Length == 1 &&
                args[0].ParameterType == typeof(List<GameItem>) ? UniqueCall(code, call, typeof(int), true) : -1;
        }

        private static IEnumerable<CodeInstruction> PatchQuote(IEnumerable<CodeInstruction> source, bool tablet)
        {
            var code = source.ToList();
            int list = UniqueCall(code, AccessTools.Method(typeof(NegociationUIManager), "GetSellableBackInvItems",
                new[] { typeof(StoreClient) }), typeof(List<GameItem>), true);
            var nativeSum = AccessTools.Method(typeof(NegociationUIManager), "SumNegociatedValue",
                new[] { typeof(List<GameItem>) });
            int sum = UniqueCall(code, nativeSum, typeof(int), true);
            // Better Cashier redirects the same typed sum to its display cache.
            // Accept only the substitution, not a method with both kinds of sum.
            if (tablet)
            {
                int cashierSum = FindCashierDisplayTotal(code);
                if (cashierSum >= 0)
                    sum = nativeSum != null && !code.Any(step => step.Calls(nativeSum)) ? cashierSum : -1;
            }
            int label = tablet ? Unique(code, step => step.opcode == OpCodes.Ldstr && Equals(step.operand, "ui_nego_total")) : -1;
            bool match = list >= 0 && sum > list && code[sum].blocks.Count == 0 &&
                (tablet ? MatchesTablet(code, list, sum, label) : sum == list + 1);
            if (tablet) tabletReady = match;
            else confirmationReady = match;
            if (!match)
            {
                WarnIfIncompatible();
                return code;
            }
            if (tablet)
                code.InsertRange(label + 3, new[] { code[sum - 1].Clone(),
                    new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(BlackBuyerWholesale), nameof(TotalLabel))) });
            // Keep the native call and its result (including other mods' patches).
            // Duplicate the list on the stack so BatchTotal receives (items, nativeTotal).
            // Branches to the old call must execute dup first.
            var original = code[sum];
            code[sum] = new CodeInstruction(original) { opcode = OpCodes.Dup, operand = null };
            code.InsertRange(sum + 1, new[] { original.Clone(),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(BlackBuyerWholesale), nameof(BatchTotal))) });
            return code;
        }

        private static bool LoadsLocal(OpCode op) => op == OpCodes.Ldloc || op == OpCodes.Ldloc_S ||
            op == OpCodes.Ldloc_0 || op == OpCodes.Ldloc_1 || op == OpCodes.Ldloc_2 || op == OpCodes.Ldloc_3;

        private static bool StoresLocal(OpCode op) => op == OpCodes.Stloc || op == OpCodes.Stloc_S ||
            op == OpCodes.Stloc_0 || op == OpCodes.Stloc_1 || op == OpCodes.Stloc_2 || op == OpCodes.Stloc_3;

        // Some Harmony builds lack CodeInstructionExtensions.LocalIndex. Decode only
        // validated ldloc/stloc instructions, without depending on that extension.
        private static int LocalSlot(CodeInstruction step)
        {
            var op = step.opcode;
            if (op == OpCodes.Ldloc_0 || op == OpCodes.Stloc_0) return 0;
            if (op == OpCodes.Ldloc_1 || op == OpCodes.Stloc_1) return 1;
            if (op == OpCodes.Ldloc_2 || op == OpCodes.Stloc_2) return 2;
            if (op == OpCodes.Ldloc_3 || op == OpCodes.Stloc_3) return 3;

            int index = step.operand switch
            {
                LocalVariableInfo local => local.LocalIndex, // includes LocalBuilder
                byte b => b,
                sbyte b => b,
                ushort s => s,
                short s => s,
                int i => i,
                _ => -1
            };
            int max = op == OpCodes.Ldloc_S || op == OpCodes.Stloc_S ? byte.MaxValue : ushort.MaxValue;
            return index >= 0 && index <= max ? index : -1;
        }

        private static bool MatchesTablet(List<CodeInstruction> code, int list, int sum, int label)
        {
            if (label <= sum || label + 2 >= code.Count || sum <= list + 2) return false;
            var loc = AccessTools.Method(typeof(LocHelper), "GetLocalizedUI", new[] { typeof(string), typeof(object[]) });
            if (loc == null || !loc.IsStatic || loc.ReturnType != typeof(string) ||
                !code[label + 2].Calls(loc) || code[label + 2].blocks.Count != 0) return false;
            // Infer the typed list slot from its unique producer and the original sum argument.
            // Clone only the load opcode and operand. Its branch labels and exception blocks stay put.
            var store = code[list + 1];
            var load = code[sum - 1];
            if (!StoresLocal(store.opcode) || !LoadsLocal(load.opcode)) return false;
            int slot = LocalSlot(load);
            if (slot < 0 || LocalSlot(store) != slot) return false;
            // A second write or an unreadable destination makes the producer ambiguous.
            for (int i = 0; i < code.Count; i++)
            {
                if (i == list + 1 || !StoresLocal(code[i].opcode)) continue;
                int other = LocalSlot(code[i]);
                if (other < 0 || other == slot) return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(NegociationUIManager), "SellMultiple")]
        private static class NativeBatch
        {
            private static void Prefix(List<GameItem> __0, out Dictionary<GameItem, long>? __state)
            {
                __state = activeBatch;
                activeBatch = null;
                int percent = Percent(__0);
                if (percent == 0) return;
                // Native checkout walks backwards. Distribute the rounded basket discount in that order.
                var prices = new Dictionary<GameItem, long>(__0.Count);
                long running = 0;
                for (int i = __0.Count - 1; i >= 0; i--)
                {
                    var item = __0[i];
                    long before = Discounted(running, percent);
                    running += item.GetNegociatedValue();
                    prices.Add(item, Discounted(running, percent) - before);
                }
                activeBatch = prices;
            }

            private static void Finalizer(Dictionary<GameItem, long>? __state) => activeBatch = __state;

            [HarmonyPriority(Priority.Last)]
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source)
            {
                var code = source.ToList();
                int canSell = UniqueCall(code, AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.CanSellThisItem),
                    new[] { typeof(GameItem), typeof(bool) }), typeof(bool), false);
                int sell = UniqueCall(code, AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.SellItem),
                    new[] { typeof(GameItem) }), typeof(void), false);
                checkoutReady = canSell >= 0 && sell > canSell;
                if (checkoutReady != true)
                {
                    WarnIfIncompatible();
                    return code;
                }
                // The copy constructor preserves labels and exception blocks on both call sites.
                code[canSell] = new CodeInstruction(code[canSell]) { opcode = OpCodes.Call,
                    operand = AccessTools.Method(typeof(BlackBuyerWholesale), nameof(CanSell)) };
                code[sell] = new CodeInstruction(code[sell]) { opcode = OpCodes.Call,
                    operand = AccessTools.Method(typeof(BlackBuyerWholesale), nameof(Sell)) };
                return code;
            }
        }

        private static bool CanSell(PlayerStore store, GameItem item, bool force)
        {
            var prior = pricingItem;
            pricingItem = activeBatch == null ? null : item;
            try { return store.CanSellThisItem(item, force); }
            finally { pricingItem = prior; }
        }

        private static void Sell(PlayerStore store, GameItem item)
        {
            var prior = pricingItem;
            pricingItem = activeBatch == null ? null : item;
            try { store.SellItem(item); }
            finally { pricingItem = prior; }
        }

        [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetNegociatedValue))]
        private static class CommittedQuote
        {
            private static void Postfix(GameItem __instance, ref long __result)
            {
                if (ReferenceEquals(__instance, pricingItem) && activeBatch != null &&
                    activeBatch.TryGetValue(__instance, out long price)) __result = price;
            }
        }
    }
}
