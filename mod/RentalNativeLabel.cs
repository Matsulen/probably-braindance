using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace BraindanceExpansion
{
    // A real native condition, not a second custom price or a replacement for the labeler window.
    internal static class RentalNativeLabel
    {
        internal const string Category = "braindance_expansion.rental_status";
        private const string FeatureId = "braindance_expansion.rental_feature";
        private const string RentalId = "braindance_expansion.rental_label";
        private const string OrdinaryId = "braindance_expansion.ordinary_label";
        // The physical label is independent of the tape's encoded content: copying a recording
        // doesn't replicate a fraudulent sticker. Keep it across reload and presentation rebuilds.
        private const string InverseTag = "braindance_expansion.rental_fake_as_rental";
        private const string FalseTag = "braindance_expansion.rental_false_sticker";
        private static readonly ItemCondition Rental = Condition(RentalId, -80);
        private static readonly ItemCondition Ordinary = Condition(OrdinaryId, 0);
        private static readonly List<ItemCondition> Options = new List<ItemCondition> { Rental, Ordinary };
        private static ConditionalWeakTable<ItemFeature, GameItem> owners = new ConditionalWeakTable<ItemFeature, GameItem>();
        [ThreadStatic] private static GameItem? valuing;
        internal static event Action<GameItem>? Changed;

        private static ItemCondition Condition(string id, int percent) =>
            new ItemCondition { identifier = id, category = Category, display = "", modValue = percent,
                modValueDisplay = percent, compareValue = percent };

        private static void Bind()
        {
            Rental.modValue = Rental.modValueDisplay = Rental.compareValue = RentalRules.SalePercent - 100;
            Rental.display = ExpansionMod.L("rental_label_rental");
            Ordinary.display = ExpansionMod.L("rental_label_ordinary");
            var lookup = ItemConditionList.conditionLookup;
            if (lookup != null && ItemFeatureList.CategoryNames != null &&
                (!lookup.TryGetValue(Category, out var existing) || ReferenceEquals(existing, Options)))
            {
                lookup[Category] = Options;
                ItemFeatureList.CategoryNames[Category] = ExpansionMod.L("rental_label_category");
            }
        }

        internal static void Disable()
        {
            var lookup = ItemConditionList.conditionLookup;
            if (lookup != null && lookup.TryGetValue(Category, out var existing) && ReferenceEquals(existing, Options))
            {
                lookup.Remove(Category);
                ItemFeatureList.CategoryNames?.Remove(Category);
            }
            valuing = null;
            owners = new ConditionalWeakTable<ItemFeature, GameItem>();
        }

        private static bool IsOurs(ItemFeature f) => f.identifier == FeatureId && f.category == Category;
        internal static bool IsFalseOrdinary(GameItem item)
        {
            var f = item?.FindItemFeatureByID(FeatureId);
            return f != null && IsOurs(f) && f.useCondition && !f.IsExposed() &&
                f.realCondition?.identifier == RentalId && f.fakeCondition?.identifier == OrdinaryId;
        }

        internal static bool ClaimedRental(GameItem item, Tape tape)
        {
            if (tape.Role != TapeRole.Finished) return false;
            var feature = item.FindItemFeatureByID(FeatureId);
            if (feature == null || !IsOurs(feature) || !feature.useCondition) return tape.Content.IsRental;
            var condition = feature.IsExposed() ? feature.realCondition : feature.fakeCondition;
            return condition?.identifier == RentalId;
        }

        internal static bool SellerMismatch(GameItem item)
        {
            var tape = ExpansionMod.ReadTape(item);
            return tape?.Role == TapeRole.Finished && ClaimedRental(item, tape) != tape.Content.IsRental;
        }

        internal static bool RevealSellerClaim(GameItem item)
        {
            if (!SellerMismatch(item)) return false;
            var feature = item.FindItemFeatureByID(FeatureId);
            if (feature == null || !IsOurs(feature)) return false;
            feature.SetExposed(true);
            return !SellerMismatch(item);
        }

        internal static bool ApplySellerClaim(GameItem item, bool claimedRental)
        {
            var tape = ExpansionMod.ReadTape(item);
            if (tape?.Role != TapeRole.Finished) return false;
            WriteFlag(item, FalseTag, tape.Content.IsRental && !claimedRental);
            WriteFlag(item, InverseTag, !tape.Content.IsRental && claimedRental);
            Apply(item, tape);
            Changed?.Invoke(item);
            return ClaimedRental(item, tape) == claimedRental;
        }

        private static void WriteFlag(GameItem item, string tag, bool next)
        {
            if (next == item.IsTag(tag)) return;
            item.ModifyTag(tag, t => t.SetEnabled(next), skipValidate: false);
        }

        internal static void ClearSupplierSticker(GameItem item)
        {
            WriteFlag(item, InverseTag, false);
            WriteFlag(item, FalseTag, false);
        }

        internal static void Apply(GameItem item, Tape tape)
        {
            if (item == null || item.itemFeatures == null) return;
            bool realRent = tape.Role == TapeRole.Finished && tape.Content.IsRental;
            bool inverse = tape.Role == TapeRole.Finished && !realRent && item.IsTag(InverseTag);
            bool active = realRent || inverse;
            if (!active)
            {
                for (int i = item.itemFeatures.Count - 1; i >= 0; --i)
                {
                    var f = item.itemFeatures[i];
                    if (!IsOurs(f)) continue;
                    owners.Remove(f);
                    item.RemoveItemFeature(f);
                }
                WriteFlag(item, FalseTag, false);
                if (tape.Role != TapeRole.Finished) WriteFlag(item, InverseTag, false);
                return;
            }

            Bind();
            ItemFeature? keep = null;
            for (int i = item.itemFeatures.Count - 1; i >= 0; --i)
            {
                var f = item.itemFeatures[i];
                if (!IsOurs(f)) continue;
                if (keep == null) keep = f;
                else { owners.Remove(f); item.RemoveItemFeature(f); }
            }
            var actual = realRent ? Rental : Ordinary;
            var shown = inverse ? Rental : realRent && item.IsTag(FalseTag) ? Ordinary : actual;

            var feature = keep ?? new ItemFeature(Category) { identifier = FeatureId };
            owners.Remove(feature);
            // Only the dedicated scanner reveals the custom condition. Native buyer scope is
            // protected from automatically exposing an ordinary label during general inspection.
            feature.isExposable = false;
            feature.featureType = ItemFeature.FeatureType.Normale;
            feature.SetValueStage(ItemFeature.ValueStage.Final);
            feature.SetConditions(shown, actual);
            if (feature.IsExposed()) feature.SetExposed(false);
            if (keep == null) item.AddItemFeature(feature);
            owners.Add(feature, item);
        }

        // Frozen at checkout; evaluate the physical item without customer-specific negotiation,
        // or its rental discount. GetRefreshedValue retains real innate/market modifiers including
        // the contraband premium and current events. Never reverse an integer-rounded checkout.
        internal static int PriceBeforeRental(GameItem item)
        {
            var previous = valuing;
            valuing = item;
            try { return (int)Math.Max(0L, Math.Min(int.MaxValue, item.GetRefreshedValue())); }
            finally { valuing = previous; }
        }

        [HarmonyPatch(typeof(ItemFeature), nameof(ItemFeature.GetCurrentValueMod))]
        private static class ValuationPatch
        {
            private static bool Prefix(ItemFeature __instance, ref int __result)
            {
                var target = valuing;
                if (target == null || !target.itemFeatures.Contains(__instance)) return true;
                var type = __instance.featureType;
                if (!IsOurs(__instance) && type != ItemFeature.FeatureType.Temporary &&
                    type != ItemFeature.FeatureType.TemporaryBuying && type != ItemFeature.FeatureType.TemporarySelling &&
                    type != ItemFeature.FeatureType.ClientTemporary) return true;
                __result = 0;
                return false;
            }
        }

        // The item's purple native category is the only rental label in the hover tooltip.
        // Keep the underlying condition for price, the labeler, and the appraiser.
        [HarmonyPatch(typeof(LabelerHelper), nameof(LabelerHelper.HandleLine))]
        private static class TooltipLabel
        {
            private static bool Prefix(ItemFeature __1) => !IsOurs(__1);
        }

        [HarmonyPatch(typeof(ItemFeature), nameof(ItemFeature.GetPublicHidden))]
        private static class HideOrdinaryPriceReason
        {
            private static void Postfix(ItemFeature __instance, ref bool __result)
            {
                if (IsOurs(__instance) && __instance.GetCurrentItemCondition()?.identifier == OrdinaryId)
                    __result = true;
            }
        }

        // Both dropdown changes and the native "repeat previous label" action end here. The weak
        // association avoids lookups of arbitrary game items in the global store on every label.
        [HarmonyPatch(typeof(ItemFeature), nameof(ItemFeature.SetExposed))]
        private static class StickerChanged
        {
            private static void Postfix(ItemFeature __instance)
            {
                if (!IsOurs(__instance) || !owners.TryGetValue(__instance, out var item) ||
                    !item.itemFeatures.Contains(__instance)) return;
                bool apparentOrdinary = IsFalseOrdinary(item);
                bool apparentRental = !__instance.IsExposed() && __instance.realCondition?.identifier == OrdinaryId &&
                    __instance.fakeCondition?.identifier == RentalId;
                WriteFlag(item, FalseTag, apparentOrdinary);
                WriteFlag(item, InverseTag, apparentRental);
                Changed?.Invoke(item);
            }
        }
    }
}
