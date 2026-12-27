using BraindanceExpansion;

internal static class BetterFeelCheckoutChecks
{
    // These fixtures pay the listed price. The live merchant checks the game's
    // actual negotiated amount and receipts before using this same transition.
    internal static BetterFeelFirstBatch PayListPrice(this BetterFeelFirstBatch state,
        BetterFeelChips choice, bool introductory, int day, int amount) =>
        state.PayListPrice(choice, introductory, day, state.PhoneDue, BetterFeelChips.None, amount);

    private static BetterFeelFirstBatch PayListPrice(this BetterFeelFirstBatch state,
        BetterFeelChips choice, bool introductory, int day, int originalPhoneDue,
        BetterFeelChips alreadyPaid, int amount)
    {
        int expected = BetterFeelCheckout.ExpectedPrice(state, choice, introductory, day, originalPhoneDue, alreadyPaid);
        if (expected <= 0 || expected != amount) return state;
        return state.RecordVerifiedNativeChipSale(choice, introductory, day, originalPhoneDue, alreadyPaid);
    }

    internal static void Run(Action<bool,string> check)
    {
        const int introDay = 8;
        var visit = Guid.NewGuid();
        var tape = Guid.NewGuid();
        var intro = BetterFeelFirstBatch.Empty.AddPaidTape(visit, tape, 4, 100)
            .CloseSupplyVisit(visit).RecordCashSale(tape, 7, 100).ShowIntro(introDay);
        check(BetterFeelCheckout.SinglePrice(BetterFeelChips.Explicit) == 100 &&
              BetterFeelCheckout.SinglePrice(BetterFeelChips.Hidden) == 300 &&
              BetterFeelCheckout.NativeLinePrice(BetterFeelChips.Explicit, true) == 90 &&
              BetterFeelCheckout.NativeLinePrice(BetterFeelChips.Hidden, true) == 270 &&
              BetterFeelCheckout.IntroPairPrice == 360, "native single and wholesale quotes use 100/300 and 90/270");
        check(BetterFeelCheckout.MayOfferNativeBundle(true, BetterFeelChips.None, BetterFeelChips.Both, 2, false),
            "exact two matched items on the native scale permit a first-visit bulk offer");
        check(!BetterFeelCheckout.MayOfferNativeBundle(true, BetterFeelChips.None, BetterFeelChips.Explicit, 2, false) &&
              !BetterFeelCheckout.MayOfferNativeBundle(true, BetterFeelChips.None, BetterFeelChips.Both, 3, true) &&
              !BetterFeelCheckout.MayOfferNativeBundle(true, BetterFeelChips.None, BetterFeelChips.Both, 2, true) &&
              !BetterFeelCheckout.MayOfferNativeBundle(false, BetterFeelChips.None, BetterFeelChips.Both, 2, false) &&
              !BetterFeelCheckout.MayOfferNativeBundle(true, BetterFeelChips.Explicit, BetterFeelChips.Both, 2, false),
            "one item, collateral stock or hold, repeat visit, and a previous single cannot unlock discounted checkout");
        check(BetterFeelCheckout.ExactPayment(400, 40, 360) &&
              BetterFeelCheckout.ExactPayment(150, 50, 100) &&
              !BetterFeelCheckout.ExactPayment(400, 40, 400) &&
              !BetterFeelCheckout.ExactPayment(400, 400, 360) &&
              !BetterFeelCheckout.ExactPayment(0, 0, 0),
            "only exact actual cash debits qualify for native receipt tracking");
        var bulk = intro.PayListPrice(BetterFeelChips.Both, true, introDay, 0, BetterFeelChips.None, 360);
        check(bulk.Chips == BetterFeelChips.Both && bulk.IntroEnded && !bulk.MayBookPhone &&
              ReferenceEquals(bulk, bulk.PayListPrice(BetterFeelChips.Both, true, introDay, 0, BetterFeelChips.None, 360)) &&
              ReferenceEquals(intro, intro.PayListPrice(BetterFeelChips.Both, true, introDay, 0, BetterFeelChips.None, 400)),
            "exact wholesale persists both purchases once and wrong payment cannot close the bookmark");
        var one = intro.PayListPrice(BetterFeelChips.Explicit, true, introDay, 0, BetterFeelChips.None, 100);
        check(one.Chips == BetterFeelChips.Explicit && one.MayBookPhone &&
              ReferenceEquals(intro, intro.PayListPrice(BetterFeelChips.Explicit, true, introDay, 0, BetterFeelChips.None, 90)) &&
              ReferenceEquals(one, one.PayListPrice(BetterFeelChips.Hidden, true, introDay + 1, 0, BetterFeelChips.Explicit, 300)),
            "one native purchase closes the discount and leaves the other chip for a future appointment unless still at desk");
        var secondAtDesk = one.PayListPrice(BetterFeelChips.Hidden, true, introDay, 0, BetterFeelChips.Explicit, 300);
        check(secondAtDesk.Chips == BetterFeelChips.Both && !secondAtDesk.MayBookPhone,
            "taking a second item through separate native checkout on the same live visit pays its regular price");
        int phoneDay = introDay + 1;
        var phone = intro.EndIntro(introDay).BookPhone(introDay);
        var phoneSingle = phone.PayListPrice(BetterFeelChips.Hidden, false, phoneDay, phoneDay, BetterFeelChips.None, 300);
        var phoneBoth = phoneSingle.PayListPrice(BetterFeelChips.Explicit, false, phoneDay, phoneDay, BetterFeelChips.Hidden, 100);
        check(phoneSingle.PhoneDue == 0 && phoneSingle.Missing == BetterFeelChips.Explicit &&
              phoneBoth.Chips == BetterFeelChips.Both && !phoneBoth.MayBookPhone &&
              ReferenceEquals(phoneSingle, phoneSingle.PayListPrice(BetterFeelChips.Explicit, false, phoneDay, 0, BetterFeelChips.Hidden, 100)),
            "phone deliveries keep regular prices, can place both real goods, and cannot continue without exact live appointment");
        var bookedRemainder = one.BookPhone(introDay);
        var paidRemainder = bookedRemainder.PayListPrice(BetterFeelChips.Hidden, false, phoneDay, phoneDay,
            BetterFeelChips.None, 300);
        check(paidRemainder.Chips == BetterFeelChips.Both &&
              BetterFeelFirstBatch.TryDecode(paidRemainder.Encode(), out var persisted) && persisted.Chips == BetterFeelChips.Both,
            "the purchased remaining item round trips without changing the old ledger schema");

        try
        {
            Balance.Load(null);
            check(BetterFeelCheckout.DeliveryDiscount(finishedTape: true) == 10 &&
                  BetterFeelCheckout.DeliveryDiscount(finishedTape: false) == 5,
                "BetterFeel gives finished discs 10% off and keeps the 5% player discount");
            Balance.Load("betterfeel.delivery_discount_percent=7");
            check(BetterFeelCheckout.DeliveryDiscount(finishedTape: true) == 10 &&
                  BetterFeelCheckout.DeliveryDiscount(finishedTape: false) == 7,
                "a pre-update config keeps its player discount and uses the disc default");
            Balance.Load("betterfeel.delivery_discount_percent=7\nbetterfeel.delivery_tape_discount_percent=0");
            check(BetterFeelCheckout.DeliveryDiscount(finishedTape: true) == 0 &&
                  BetterFeelCheckout.DeliveryDiscount(finishedTape: false) == 7,
                "a zero disc discount never inherits or stacks the player discount");
            Balance.Load("betterfeel.delivery_discount_percent=0\nbetterfeel.delivery_tape_discount_percent=14");
            check(BetterFeelCheckout.DeliveryDiscount(finishedTape: true) == 14 &&
                  BetterFeelCheckout.DeliveryDiscount(finishedTape: false) == 0,
                "custom disc and player discounts are independent");
            Balance.Load("items.chip_explicit_ad_price=101");
            check(BetterFeelCheckout.NativeLinePrice(BetterFeelChips.Explicit, true) == 91 &&
                  BetterFeelCheckout.IntroPairPrice == 361,
                "native wholesale truncates the discount on a 101-credit chip");
            Balance.Load("items.chip_explicit_ad_price=109\nitems.chip_hidden_ad_price=309");
            check(BetterFeelCheckout.NativeLinePrice(BetterFeelChips.Explicit, true) == 99 &&
                  BetterFeelCheckout.NativeLinePrice(BetterFeelChips.Hidden, true) == 279 &&
                  BetterFeelCheckout.IntroPairPrice == 377 &&
                  intro.PayListPrice(BetterFeelChips.Both, true, introDay, 0, BetterFeelChips.None, 377).Chips ==
                      BetterFeelChips.Both &&
                  ReferenceEquals(intro, intro.PayListPrice(BetterFeelChips.Both, true, introDay, 0, BetterFeelChips.None, 378)),
                "cash debit uses the discounted basket even when the two native notifications sum to one credit more");
            Balance.Load("items.chip_explicit_ad_price=1000000\nitems.chip_hidden_ad_price=1000000\nbetterfeel.first_pair_discount=95");
            check(BetterFeelCheckout.IntroPairPrice == 100000 &&
                  BetterFeelCheckout.NativeLinePrice(BetterFeelChips.Hidden, false) == 1000000,
                "maximum configured prices and discount leave regular checkout unchanged");
        }
        finally { Balance.Load(null); }
    }
}
