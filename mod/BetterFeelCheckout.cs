using System;

namespace BraindanceExpansion
{
    // Pricing rules and postpayment proof for the physical native merchant.
    internal static class BetterFeelCheckout
    {
        // Exactly one native temporary discount per item, after market adjustments.
        internal static int DeliveryDiscount(bool finishedTape) => finishedTape
            ? Balance.Int("betterfeel.delivery_tape_discount_percent", 10, 0, 100, "倍感送货中成品超梦盘的供应商折扣（%），在市价修正后计算")
            : Balance.Int("betterfeel.delivery_discount_percent", 5, 0, 100, "倍感送货中播放器等非超梦盘商品的供应商折扣（%），在市价修正后计算");

        // GetWholesalePrice discounts the whole basket. OnWholesaleClick separately
        // discounts each OnItemBought notification, so the two sums can differ.
        internal static int IntroPairPrice =>
            WholesalePrice(SinglePrice(BetterFeelChips.Explicit) + SinglePrice(BetterFeelChips.Hidden));
        internal static int IntroPairDiscount => Balance.Int("betterfeel.first_pair_discount", 10, 0, 95, "倍感首次成对购买明暗广芯片的原版批发折扣（减免%，非折后比例）");

        internal static int SinglePrice(BetterFeelChips chip) =>
            chip == BetterFeelChips.Explicit ? Balance.Int("items.chip_explicit_ad_price", 100, 1, 1000000, "显式广告芯片基础价（信用点）") : chip == BetterFeelChips.Hidden ? Balance.Int("items.chip_hidden_ad_price", 300, 1, 1000000, "隐蔽植入芯片基础价（信用点）") : 0;

        // Mirrors RNG.CalculatePercentageOff(value, -discount) for our bounded prices.
        private static int WholesalePrice(int value) => value - value * IntroPairDiscount / 100;

        internal static int NativeLinePrice(BetterFeelChips chip, bool wholesale) =>
            wholesale ? WholesalePrice(SinglePrice(chip)) : SinglePrice(chip);

        internal static bool ExactPayment(int before, int after, int amount) =>
            amount > 0 && (long)before - after == amount;

        internal static bool MayOfferNativeBundle(bool introductory, BetterFeelChips alreadyPaid,
            BetterFeelChips scale, int nonOwnedCount, bool hasOtherOrHeldStock) =>
            introductory && alreadyPaid == BetterFeelChips.None && scale == BetterFeelChips.Both &&
            nonOwnedCount == 2 && !hasOtherOrHeldStock;

        internal static int ExpectedPrice(BetterFeelFirstBatch state, BetterFeelChips choice,
            bool introductory, int day, int originalPhoneDue, BetterFeelChips alreadyPaid)
        {
            if (alreadyPaid == BetterFeelChips.None) return state.Quote(choice, introductory, day);
            // Individual native purchases may continue during this same live visitor. The persisted
            // historical transition still exposes only the missing chips after the visitor is gone.
            if (day <= 0 || !state.IntroEnded || SinglePrice(alreadyPaid) == 0 ||
                (state.Chips & alreadyPaid) != alreadyPaid || SinglePrice(choice) == 0 ||
                (state.Missing & choice) != choice) return 0;
            if (introductory ? state.IntroShown != day :
                originalPhoneDue <= 0 || originalPhoneDue > day || state.PhoneDue != 0) return 0;
            return SinglePrice(choice);
        }
    }
}
