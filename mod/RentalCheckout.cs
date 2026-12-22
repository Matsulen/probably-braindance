using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class RentalCheckout
    {
        private const string FraudKey = "rental_false_label_fraud_v1";
        [ThreadStatic] private static Sale? active;
        private sealed class Sale
        {
            internal readonly GameItem Item;
            internal readonly Tape Tape;
            internal readonly int Value;
            internal readonly bool FalseLabel;
            // Both SoldItem postfixes run inside this SellItem scope, in either order.
            // Never reuse a disc ID: a later sale of the same disc is a new purchase.
            internal readonly string? ComplaintId;
            internal readonly Sale? Prior;
            internal bool Committed;
            internal Sale(GameItem item, Tape tape, int value, bool fake, Sale? prior)
            {
                Item = item; Tape = tape; Value = value; FalseLabel = fake; Prior = prior;
                if (fake) ComplaintId = Guid.NewGuid().ToString("N");
            }
        }

        internal static string? ComplaintIdFor(GameItem item) =>
            ReferenceEquals(active?.Item, item) ? active?.ComplaintId : null;

        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.SellItem), new[] { typeof(GameItem) })]
        private static class SaleScope
        {
            private static bool Prefix(GameItem __0, out Sale? __state)
            {
                __state = null;
                if (__0 == null || !GeneralHelper.IsItemOwned(__0)) return true;
                var tape = ExpansionMod.ReadTape(__0);
                if (tape?.Role != TapeRole.Finished || !tape.Content.IsRental) return true;
                bool fake = RentalNativeLabel.IsFalseOrdinary(__0);
                if (!fake && !RentalRules.CanStartLease(tape.Content.IsRental, tape.Content.RentalThirdParty)) return true;
                int value = fake ? 0 : Math.Max(0, (int)Math.Min(int.MaxValue, RentalNativeLabel.PriceBeforeRental(__0)));
                active = __state = new Sale(__0, tape, value, fake, active);
                return true;
            }

            private static void Finalizer(Sale? __state)
            {
                if (__state != null && ReferenceEquals(active, __state)) active = __state.Prior;
            }
        }

        [HarmonyPatch(typeof(SoldItem), nameof(SoldItem.TrackItem), new[] { typeof(GameItem), typeof(StoreClient), typeof(int) })]
        private static class Sold
        {
            private static void Postfix(GameItem __0, StoreClient __1, int __2)
            {
                var sale = active;
                if (sale == null || sale.Committed || !ReferenceEquals(__0, sale.Item) || __1 == null ||
                    __2 < 1 || !PlayerStore.HasInstance || StoreStation.Instance == null) return;
                sale.Committed = true;
                if (sale.FalseLabel)
                {
                    // Like vanilla mislabeled goods, judge the actual buyer faction at checkout.
                    // This does not suppress evidence for selling contraband itself.
                    if (TapeMarketRules.ExemptFalseRentalLabel(sale.Tape, __1.IsFaction("FACTION_TOURIST"))) return;
                    int tracked = ModHelper.GetModDataInt(ExpansionMod.Id, FraudKey, 0);
                    ModHelper.SetModDataInt(ExpansionMod.Id, FraudKey, RentalRules.AddFalseLabelSale(tracked, __2));
                    RentalFalseLabelComplaints.Record(__1, __2, sale.ComplaintId!, sale.Tape.Content.HasHiddenAdvertising);
                }
                else
                    RentalLedger.RecordSale(sale.Tape, __1, sale.Value, TapeMarketRules.Baseline(sale.Tape), __0);
            }
        }

        // Keep the native crime check and its chemical sales balance intact, including old saves.
        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.CheckCrime))]
        private static class CheckFraud
        {
            // Only the actual original body marks entry. A prefix can still be skipped or
            // followed by a veto from another mod. Null means our prefix never ran.
            [ThreadStatic] private static bool entered;

            private static void Prefix(out bool? __state)
            {
                __state = entered;
                entered = false;
            }

            private static void MarkEntered() => entered = true;

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                yield return new CodeInstruction(OpCodes.Call, ((Action)MarkEntered).Method);
                foreach (var instruction in instructions) yield return instruction;
            }

            private static void Finalizer(bool? __state)
            {
                if (__state.HasValue) entered = __state.Value;
            }

            private static void Postfix(PlayerStore __instance, bool? __state)
            {
                if (!__state.HasValue || !entered || !PlayerStore.HasInstance || !ReferenceEquals(PlayerStore.Instance, __instance) ||
                    __instance.secData == null) return;
                var due = RentalRules.SplitFalseLabelSales(ModHelper.GetModDataInt(ExpansionMod.Id, FraudKey, 0));
                if (due.Crimes == 0) return;
                __instance.secData.CommitCrime(SecData.FRAUD, due.Crimes);
                ModHelper.SetModDataInt(ExpansionMod.Id, FraudKey, due.Remainder);
            }
        }
    }
}
