using BraindanceExpansion;

internal static class MarketChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var food = new PrimaryDefinition("food", "Food", false, 0, 250, 0, 0, 0);
        var sport = new PrimaryDefinition("extreme-sports", "Sport", false, 0, 250, 0, 0, 0);
        var black = new PrimaryDefinition("murder", "Black", true, 3, 1500, 0, 0, 0);
        Tape Fresh(PrimaryDefinition topic, string extras = "") =>
            Tape.FromRecordedSupplier(topic.CreateRaw(Guid.NewGuid(), 2, topic.FixedBase, extras), Guid.NewGuid())!;
        var real = Fresh(food);
        var specific = Fresh(food, "well-known");
        var mismatch = Fresh(sport);
        var originalBlack = Fresh(black, "heavy-gore,well-known");
        var legalBlack = Tape.Edit(originalBlack, EditKind.Mosaic, Guid.NewGuid())!;
        bool NoRoll(int chance) => throw new InvalidOperationException("unexpected visitor RNG call");
        check(!ShowcaseRanking.RollHedonist(13, int.MaxValue, NoRoll) &&
              !ShowcaseRanking.RollHedonist(14, 600, NoRoll) && !ShowcaseRanking.RollHedonist(200, 599, NoRoll),
              "hedonist requires day 14 inclusive and total strictly greater than 600");
        check(Enumerable.Range(0,100).Count(i=>ShowcaseRanking.RollHedonist(14,601,p=>i<p))==30,
              "30 of the 100 native integer rolls pass at 601 on day 14");
        var themes = new[]{food,black,new PrimaryDefinition("test-black","Test",true,1,600,0,0,0)};
        check(ShowcaseRanking.BlackVisitorBudget(themes,14,(min,max)=>min)==1589 &&
              ShowcaseRanking.BlackVisitorBudget(themes,15,(min,max)=>max)==1675 &&
              ShowcaseRanking.BlackVisitorBudget(themes,int.MaxValue,(min,max)=>max)==int.MaxValue/16,
              "black bases only: 1050 mean, 1575 base plus native bonus and day, overflow-safe");
        try
        {
            Balance.Load("buyers.hedonist_chance=0");
            check(!ShowcaseRanking.RollHedonist(14,601,NoRoll),"zero chance disables mod hedonist");
            Balance.Load("buyers.hedonist_chance=100\nbuyers.hedonist_first_day=18\nbuyers.hedonist_threshold=900");
            check(!ShowcaseRanking.RollHedonist(17,901,NoRoll) && !ShowcaseRanking.RollHedonist(18,900,NoRoll) &&
                  ShowcaseRanking.RollHedonist(18,901,NoRoll),"per-visitor threshold, date and guaranteed roll");
            Balance.Load("buyers.hedonist_budget_base=350\nbuyers.hedonist_chance=101");
            check(ShowcaseRanking.BlackVisitorBudget(themes,14,(min,max)=>min)==1589 &&
                  ShowcaseRanking.RollHedonist(14,601,p=>p==30),"old flat budget does not override average and bad chance uses default");
        }
        finally { Balance.Load(null); }
        check(TapeMarketRules.Baseline(real) == 250 && real.Content.Edits == EditKind.None && !real.Content.HasNoise,
            "stock finished tape uses confirmed subject without getting a free denoise premium");
        check(BuyerRequest.Delta(mismatch, false, "", "food", "well-known") == -10 &&
              BuyerRequest.Delta(real, false, "", "food", "well-known") == 15 &&
              BuyerRequest.Delta(specific, false, "", "food", "well-known") == 30 &&
              BuyerRequest.Delta(Fresh(sport, "well-known"), false, "", "food", "well-known") == -10,
            "wrong theme pays 90% even with the requested extra; matching pays 115% or 130%");
        check(BuyerRequest.Delta(mismatch, false, "", "", "well-known") == 0 &&
              BuyerRequest.Delta(Tape.Blank(Guid.NewGuid()), false, "", "food", "") == 0 &&
              BuyerRequest.Delta(sport.CreateRaw(Guid.NewGuid(), 2, 250, ""), false, "", "food", "") == 0,
            "unspecified themes, blanks and raw tapes do not trigger a discount");
        try
        {
            Balance.Load("buyers.ordinary.offThemePricePercent=85");
            check(BuyerRequest.Delta(mismatch, false, "", "food", "") == -15, "custom off-theme rate survives");
            Balance.Load("buyers.ordinary.offThemePricePercent=100");
            check(BuyerRequest.Delta(mismatch, false, "", "food", "") == 0, "full price disables the discount");
            Balance.Load("buyers.ordinary.offThemePricePercent=101");
            check(BuyerRequest.Delta(mismatch, false, "", "food", "") == -10, "invalid rate falls back to 90%");
        }
        finally { Balance.Load(null); }
        check(BuyerRequest.Delta(originalBlack, true, "", "", "well-known") == 15 &&
              BuyerRequest.Delta(legalBlack, true, "", "irrelevant", "heavy-gore") == 15 &&
              BuyerRequest.Delta(originalBlack, true, "", "", "single-pov") == 0 &&
              BuyerRequest.Delta(originalBlack, true, "", "", "") == 0,
            "black buyer gives one tip for the requested extra without imposing any theme");
        check(TapeMarketRules.Percent(250, TapeMarketRules.OffThemePercent) == 225 && TapeMarketRules.Percent(350, 115) == 402 &&
              TapeMarketRules.Percent(250, 75) == 188,
            "native midpoint rounding: 225 discounted, 402 tipped, 188 explicit");
        check(TapeMarketRules.Baseline(originalBlack) == 1900 && TapeMarketRules.Baseline(legalBlack) == 1600 &&
            legalBlack.Content.ExtraContent.Contains("heavy-gore") && legalBlack.Content.IsBlack &&
            !legalBlack.Content.IsEffectivelyContraband && BuyerRequest.Delta(legalBlack, false, "crime", "unrelated", "heavy-gore") == 30,
            "mosaic keeps the underlying theme and extras, removing only special premium and effective contraband");
        check(!TapeMarketRules.MayBuy(originalBlack, false, true) &&
            TapeMarketRules.MayBuy(originalBlack, true, true) &&
            TapeMarketRules.MayBuy(legalBlack, false, false) &&
            TapeMarketRules.MayBuy(legalBlack, true, false) &&
            !TapeMarketRules.MayBuy(legalBlack, true, true) &&
            !TapeMarketRules.MayBuy(real, true, false),
            "buyer legality ignores cosmetic Black for cleared items while denying contradictory native flags");
        var hidden = Tape.Edit(real, EditKind.HiddenAdvertising, Guid.NewGuid())!;
        var explicitAd = Tape.Edit(real, EditKind.ExplicitAdvertising, Guid.NewGuid())!;
        check(TapeMarketRules.Baseline(hidden) == 250 && TapeMarketRules.Baseline(explicitAd) == 188 &&
              hidden.Content.StatusFor(EditKind.ExplicitAdvertising) == EditStatus.ConflictingAdvertising &&
              explicitAd.Content.StatusFor(EditKind.HiddenAdvertising) == EditStatus.ConflictingAdvertising &&
              Tape.Read(hidden.Encode())!.Content.HasHiddenAdvertising,
            "only explicit ads lower price and unresolved dual ads cannot double an individual sales receipt");
        var edited = Tape.Edit(Tape.Edit(Tape.Edit(real, EditKind.Stabilization, Guid.NewGuid()), EditKind.Dolby, Guid.NewGuid()),
            EditKind.PremiumEdit, Guid.NewGuid())!;
        var blank = Tape.Blank(Guid.NewGuid())!;
        var copyJob = CopyJob.Start(Guid.NewGuid(), edited, blank)!;
        var copy = Tape.Finish(copyJob, edited, blank)!;
        check(TapeMarketRules.Baseline(edited) == 750 && TapeMarketRules.Baseline(copy) == 600 &&
              Tape.Read(copy.Encode())!.Content.Edits == edited.Content.Edits,
            "approved +100/+200/+200 are additive and survive a physical copy and reload");
        var cheap = new PrimaryDefinition("shopping", "Shopping", false, 0, 100, 0, 0, 0);
        check(TapeMarketRules.Baseline(Fresh(cheap, "poor-quality")) == 100 && TapeMarketRules.Percent(100, TapeMarketRules.OffThemePercent) == 90,
            "catalog valuation floor does not rewrite the customer's discounted 90% quote");
        check(TapeMarketRules.PrimaryContribution(originalBlack) == 1500 &&
            TapeMarketRules.TraitContribution(originalBlack.Content, "heavy-gore", new HashSet<string>()) == 300 &&
            TapeMarketRules.TraitContribution(legalBlack.Content, "heavy-gore", new HashSet<string>()) == 0 &&
            TapeMarketRules.TraitContribution(legalBlack.Content, "noise", new HashSet<string>()) == -100,
            "tooltip primary/extra/fault credits use pricing inputs; mosaic zeroes the heavy-gore contribution");
        var alreadySeen = new HashSet<string>(StringComparer.Ordinal);
        check(TapeMarketRules.TraitContribution(real.Content, "well-known", alreadySeen) == 100 &&
            TapeMarketRules.TraitContribution(real.Content, "well-known", alreadySeen) == 0 &&
            TapeMarketRules.TraitContribution(real.Content, "unknown", alreadySeen) == 0,
            "tooltip and price count each recognized trait only once");
        var floorAd = Tape.Edit(Fresh(cheap), EditKind.ExplicitAdvertising, Guid.NewGuid())!;
        check(TapeMarketRules.ExplicitDiscountContribution(explicitAd) == -62 &&
            TapeMarketRules.ExplicitDiscountContribution(floorAd) == 0 &&
            TapeMarketRules.ExplicitDiscountContribution(hidden) == 0 &&
            TapeMarketRules.EditContribution(edited.Content, EditKind.Dolby) == 200 &&
            TapeMarketRules.EditContribution(edited.Content, EditKind.Denoise) == 0,
            "tooltip percentages show the actual price change after rounding and the minimum price");
        check(TapeMarketRules.BlackBudget(1500, 1500) == 4500 && TapeMarketRules.BlackBudget(1500, 525) == 3038,
            "black buyer budget ceil is based on full native high markup, not a hard-coded normal difficulty value");
        check(Enumerable.Range(0,100).Count(TapeMarketRules.MayComplain) == 8 &&
            TapeMarketRules.ComplaintChoice(true, 7, 49, 50) == ComplaintRoute.Notice &&
            TapeMarketRules.ComplaintChoice(true, 7, 50, 50) == ComplaintRoute.ReturnVisit &&
            TapeMarketRules.ComplaintChoice(false, 0, 0, 50) == ComplaintRoute.None &&
            TapeMarketRules.ComplaintChoice(true, 8, 0, 50) == ComplaintRoute.None,
            "only hidden ads can complain, exactly at eight rolls out of 100, then mutually exclusive native-style routes");
        check(TapeMarketRules.FirstAdvertisingOpen(5, 4) && !TapeMarketRules.FirstAdvertisingOpen(5, 5) &&
            !TapeMarketRules.FirstAdvertisingOpen(4, 5) &&
            !TapeMarketRules.MayPostAdvertisingCredit(4, 5, false, false) &&
            TapeMarketRules.MayPostAdvertisingCredit(5, 5, false, false) &&
            !TapeMarketRules.MayPostAdvertisingCredit(5, 5, true, false) &&
            !TapeMarketRules.MayPostAdvertisingCredit(6, 5, false, true),
            "shop-open and receipt guards isolate future, settled, same-day and abnormal payments");
        check(TapeMarketRules.CreditFits(int.MaxValue - 56, 56) &&
            !TapeMarketRules.CreditFits(int.MaxValue - 55, 56) &&
            TapeMarketRules.CreditAcknowledged(-15, 41, 56) &&
            !TapeMarketRules.CreditAcknowledged(100, 100, 56) &&
            !TapeMarketRules.CreditAcknowledged(100, 150, 56),
            "opening credit is recognized only when cash rises by the precise amount, including debt balances");
        var rentalReceipt = AdReceiptData.Create(120, 3, isRental: true);
        check(rentalReceipt?.Encode() == "rent1|120|3" &&
            AdReceiptData.Read(rentalReceipt?.Encode()) is AdReceiptData paidRent &&
            paidRent.IsRental && paidRent.Amount == 120 && paidRent.Transactions == 3 &&
            AdReceiptData.Read("1|120|3")?.IsRental == false, "rental receipt reuses the paper but remains distinct from saved ad statements");
        var singleReceipt = AdReceiptData.Create(56, 1);
        var oldReceipt = AdReceiptData.Create(300, 1)?.Encode();
        Balance.Load("advertising.commissionPercent=0");
        try
        {
            check(TapeMarketRules.CommissionPercent == 0 && AdReceiptData.Read(oldReceipt)?.Amount == 300 &&
                AdReceiptData.Read("rent1|2147483647|1")?.Amount == int.MaxValue &&
                AdReceiptData.Read("1|2147483648|1") == null &&
                AdReceiptData.Read(AdReceiptData.Create((long)int.MaxValue * int.MaxValue, int.MaxValue, true)?.Encode())?.Transactions == int.MaxValue,
                "historic statements use fixed per-sale bounds independent of today's commission");
        }
        finally { Balance.Load(null); }
        var multipleReceipt = AdReceiptData.Read(AdReceiptData.Create(2_100_000_000L, 4)?.Encode());
        check(singleReceipt?.Encode() == "1|56|1" && AdReceiptData.Read(singleReceipt?.Encode()) is AdReceiptData saved &&
            saved.Amount == 56 && saved.Transactions == 1 && multipleReceipt?.Amount == 2_100_000_000L &&
            multipleReceipt?.Transactions == 4, "receipt metadata roundtrips whole credits and count independently of the cash ledger");
        check(AdReceiptData.Read("1|1,000|2") == null && AdReceiptData.Read("1|-3|1") == null &&
            AdReceiptData.Read("1|0|1") == null && AdReceiptData.Read("1|1|2") == null &&
            AdReceiptData.Read("1|56|0") == null && AdReceiptData.Read("2|56|1") == null &&
            AdReceiptData.Read("1|56|1|extra") == null && AdReceiptData.Read("1|9223372036854775808|1") == null,
            "invalid, localized, zero and future-version display data cannot create a misleading receipt");
        var oldCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
            check(AdReceiptData.Create(1200, 3)?.Encode() == "1|1200|3" &&
                AdReceiptData.Read("1|1200|3")?.Amount == 1200, "the persistent document stays culture-independent");
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = oldCulture; }
        check(!TapeMarketRules.Due(4, 5) && TapeMarketRules.Due(5, 5) && TapeMarketRules.Due(6, 5) &&
            TapeMarketRules.Percent(188, 30) == 56 &&
            TapeMarketRules.NeedCommissionNote(true, false, 188) &&
            !TapeMarketRules.CanRetireReceipt(true, false, 188, ComplaintRoute.None, false) &&
            !TapeMarketRules.CanRetireReceipt(true, true, 188, ComplaintRoute.ReturnVisit, false) &&
            TapeMarketRules.CanRetireReceipt(true, true, 188, ComplaintRoute.ReturnVisit, true),
            "actual amount next game day, payment/notice/refund persistence each gate receipt cleanup");
    }
}
