using BraindanceExpansion;

internal static class BetterFeelBatchChecks
{
    internal static void Run(Action<bool, string> check)
    {
        check(BetterFeelIntroRules.DueOnEntry(120, -1, true, false, false) == 120 &&
              BetterFeelIntroRules.DueOnEntry(120, 121, true, false, false) == 120 &&
              BetterFeelIntroRules.DueOnEntry(120, 115, true, false, false) == 115,
            "only the first update of a preexisting save makes a still-pending introduction eligible now");
        check(BetterFeelIntroRules.DueOnEntry(1, -1, false, false, false) == 2 &&
              BetterFeelIntroRules.DueOnEntry(1, 1, false, true, false) == 2 &&
              BetterFeelIntroRules.DueOnEntry(1, 2, true, true, false) == 2,
            "a newly started run retains next-day introduction even after save/load");
        check(BetterFeelIntroRules.DueOnEntry(120, -1, true, false, true) == -1 &&
              !BetterFeelIntroRules.MayEnqueue(120, 12, false, false) &&
              !BetterFeelIntroRules.MayEnqueue(120, 120, true, true),
            "old fulfilled cards and an already queued introduction cannot create another visitor");
        check(!BetterFeelIntroRules.MayEnqueue(120, 121, true, false) &&
              BetterFeelIntroRules.MayEnqueue(120, 120, true, false) &&
              BetterFeelIntroRules.MayEnqueue(121, 120, true, false),
            "priority starts at the due opening and a full counter can still retry the following business day");
        check(BetterFeelFirstBatch.OrderCount(40, 2) == 4 &&
              BetterFeelFirstBatch.OrderCount(40, 0) == 4 &&
              BetterFeelFirstBatch.OrderCount(40, 5) == 5 &&
              BetterFeelFirstBatch.OrderCount(40, 9) == 6 &&
              BetterFeelFirstBatch.OrderCount(4, 6) == 4 &&
              BetterFeelFirstBatch.OrderCount(3, 6) == 0,
            "new company orders floor legacy quantity at four and require enough distinct themes");
        var themes = new[] {
            new PrimaryDefinition("interview", "访谈", false, 0, 100, 0, 0, 0),
            new PrimaryDefinition("vacation", "度假", false, 0, 0, 100, 500, 25),
            new PrimaryDefinition("shopping", "购物", false, 0, 100, 0, 0, 0),
            new PrimaryDefinition("medical", "医疗", false, 0, 200, 0, 0, 0),
            new PrimaryDefinition("black", "黑超梦", true, 3, 100, 0, 0, 0)
        };
        var rng = new Random(85331);
        check(Enumerable.Range(0,1000).All(_ => {
            var cheap = ConfirmedThemeRules.RollBudgetCompanyTapes(themes, 2, 100, 150, rng.Next);
            return cheap.Length == 2 && cheap[0].Theme.Id != cheap[1].Theme.Id && cheap.All(entry => {
                var tape = entry.Theme.CreateLegalFinished(Guid.NewGuid(), Guid.NewGuid(), 1, entry.Base)!;
                var loaded = Tape.Read(tape.Encode())!;
                return !loaded.Content.IsBlack && TapeMarketRules.Baseline(loaded) >= 100 &&
                    TapeMarketRules.Baseline(loaded) <= 150;
            });
        }), "two distinct budget tapes use real legal topics and their normal saved prices");
        check(ConfirmedThemeRules.RollBudgetCompanyTapes(themes, 2, 100, 99, rng.Next).Length == 0,
            "invalid price bands never output overpriced budget stock");
        var maxVisit = Guid.NewGuid();
        var maxBatch = BetterFeelFirstBatch.Empty;
        for (int i = 0; i < 9; i++) maxBatch = maxBatch.AddPaidTape(maxVisit, Guid.NewGuid(), 1, 99);
        check(maxBatch.Tapes.Length == 8 && BetterFeelFirstBatch.TryDecode(maxBatch.Encode(), out var savedBatch)
            && savedBatch.Tapes.Length == 8, "six regular and two budget tapes fit first-batch sale tracking");
        var visit = Guid.NewGuid();
        var secondVisit = Guid.NewGuid();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var copied = Guid.NewGuid();
        check(BetterFeelFirstBatch.TryDecode("", out var noHistory) &&
            noHistory.Tapes.Length == 0 && noHistory.IntroDue == 0, "legacy saves don't pretend any supply batch sold");
        check(ReferenceEquals(noHistory.AddPaidTape(visit, a, 2, 0).CloseSupplyVisit(visit), noHistory),
            "an appointment with no paid tapes is not a first batch");
        var first = noHistory.AddPaidTape(visit, a, 4, 100);
        var both = first.AddPaidTape(visit, b, 4, 250);
        check(both.Tapes.SequenceEqual(new[] { a, b }) && ReferenceEquals(both, both.AddPaidTape(secondVisit, copied, 4, 200)) &&
            ReferenceEquals(both, both.AddPaidTape(visit, a, 4, 100)) && ReferenceEquals(both, both.AddPaidTape(visit, copied, 5, 200)),
            "only distinct paid physical tapes from the exact first visit are included");
        check(BetterFeelFirstBatch.TryDecode(both.Encode(), out var restored) &&
            restored.CloseSupplyVisit(visit).Sealed && restored.Encode() == both.Encode(), "open first batch persists through save/load");
        var sealedBatch = both.CloseSupplyVisit(visit);
                var later = sealedBatch.AddPaidTape(secondVisit, copied, 5, 100).CloseSupplyVisit(secondVisit);
        check(later.Tapes.SequenceEqual(sealedBatch.Tapes) && later.HasUnsoldTape(copied),
            "later paid visit is tracked separately from the original batch");
        check(later.IntroDue == 0 && BetterFeelFirstBatch.TryDecode(later.Encode(), out var loadedLater) &&
            loadedLater.HasUnsoldTape(copied) && loadedLater.Encode() == later.Encode(),
            "multiple independent paid visits survive serialization");
        var laterDone = later.RecordCashSale(copied, 6, 125);
        check(laterDone.IntroDue == 7 && laterDone.Visit == secondVisit && laterDone.Tapes.SequenceEqual(new[]{copied}) &&
            !laterDone.HasUnsoldTape(a) && !laterDone.HasUnsoldTape(b), "later sellout schedules next day despite unsold older batch");
        check(ReferenceEquals(laterDone, laterDone.AddPaidTape(Guid.NewGuid(), Guid.NewGuid(), 7, 100)) &&
            ReferenceEquals(laterDone, laterDone.RecordCashSale(a, 7, 200)), "once unlocked, other purchases and sales cannot retrigger intro");
        var seven = BetterFeelFirstBatch.Empty;
        Guid lastVisit = Guid.Empty, lastA = Guid.Empty, lastB = Guid.Empty;
        for (int i = 0; i < 7; i++)
        {
            lastVisit = Guid.NewGuid(); lastA = Guid.NewGuid(); lastB = Guid.NewGuid();
            seven = seven.AddPaidTape(lastVisit, lastA, 10 + i, 100).AddPaidTape(lastVisit, lastB, 10 + i, 100).CloseSupplyVisit(lastVisit);
        }
        check(BetterFeelFirstBatch.TryDecode(seven.Encode(), out var reloadedSeven) && reloadedSeven.Encode() == seven.Encode(),
            "seven independent paid visits survive reload");
        var half = reloadedSeven.RecordCashSale(lastA, 20, 100);
        check(half.IntroDue == 0 && half.HasUnsoldTape(lastB) && !half.HasUnsoldTape(lastA) &&
            ReferenceEquals(half, half.RecordCashSale(lastA, 20, 100)) && ReferenceEquals(half, half.RecordCashSale(lastB, 20, 0)),
            "seventh batch requires both original paid sales, not duplicate or zero-credit sale");
        var seventhDone = half.RecordCashSale(lastB, 21, 100);
        check(seventhDone.Visit == lastVisit && seventhDone.IntroDue == 22 && !seventhDone.MayQueueIntro(21) && seventhDone.MayQueueIntro(22),
            "selling both originals from seventh batch unlocks the next day even if first six are unsold");
        check(BetterFeelFirstBatch.TryDecode(seventhDone.Encode(), out var reloadWinner) && reloadWinner.MayQueueIntro(22),
            "winning cohort uses legacy-compatible unlock encoding");
        var openVisit = Guid.NewGuid(); var openTape = Guid.NewGuid();
        var unfinished = sealedBatch.AddPaidTape(openVisit, openTape, 5, 100).RecordCashSale(openTape, 5, 120);
        check(unfinished.IntroDue == 0 && unfinished.CloseAllSupplyVisits().IntroDue == 6,
            "loading a save closes a paid open later cohort, but does not trigger prematurely");
        var duplicate = "2~" + sealedBatch.Encode() + "~" + sealedBatch.Encode();
        check(!BetterFeelFirstBatch.TryDecode(duplicate, out _), "duplicate cohort and physical IDs are rejected");
        var soldOne = sealedBatch.RecordCashSale(a, 4, 70);
        check(soldOne.IntroDue == 0 && ReferenceEquals(soldOne, soldOne.RecordCashSale(copied, 5, 100)) &&
            ReferenceEquals(soldOne, soldOne.RecordCashSale(b, 5, 0)) && ReferenceEquals(soldOne, soldOne.RecordCashSale(a, 5, 300)),
            "copies, no-cash disposals and repeat sales do not progress another physical tape");
        var soldOut = soldOne.RecordCashSale(b, 7, 200);
        check(soldOut.IntroDue == 8 && !soldOut.MayQueueIntro(7) && soldOut.MayQueueIntro(8) && soldOut.MayQueueIntro(10),
            "return due next day and remains pending after skipped openings");
        check(!soldOut.MayBookPhone && BetterFeelFirstBatch.TryDecode(soldOut.Encode(), out var parsed) &&
            parsed.MayQueueIntro(8), "pending/queued visit does not open phone orders or consume the introduction");
        var intro = soldOut.ShowIntro(10);
        check(intro.IntroShown == 10 && !intro.MayQueueIntro(10) && !intro.MayQueueIntro(11) && !intro.MayBookPhone,
            "only showing the first actual offer consumes the introductory session");
        check(intro.Quote(BetterFeelChips.Both, true, 10) == 360 &&
            intro.Quote(BetterFeelChips.Explicit, true, 10) == 100 && intro.Quote(BetterFeelChips.Hidden, true, 10) == 300 &&
            ReferenceEquals(intro, intro.PayListPrice(BetterFeelChips.Both, true, 10, 400)),
            "exact single and bundle prices; a mismatched combined price cannot settle the purchase");
        var bundle = intro.PayListPrice(BetterFeelChips.Both, true, 10, 360);
        check(bundle.Chips == BetterFeelChips.Both && bundle.IntroEnded && !bundle.MayBookPhone &&
            ReferenceEquals(bundle, bundle.PayListPrice(BetterFeelChips.Both, true, 10, 360)),
            "buying both settles in one state transition and does not make the phone replenish");
        var single = intro.PayListPrice(BetterFeelChips.Explicit, true, 10, 100);
        check(single.Missing == BetterFeelChips.Hidden && single.MayBookPhone, "first single purchase leaves only the other chip by phone");
        check(noHistory.ShowSupplyHint && soldOne.ShowSupplyHint && soldOut.ShowSupplyHint &&
            !intro.ShowSupplyHint && !intro.EndIntro(10).ShowSupplyHint && !single.ShowSupplyHint &&
            !bundle.ShowSupplyHint && BetterFeelFirstBatch.TryDecode(intro.Encode(), out var shown) &&
            !shown.ShowSupplyHint, "delivery hint repeats until the actual first ad offer, including queued and reloaded visits");
        var phone = single.BookPhone(10);
        check(phone.PhoneDue == 11 && !phone.MayQueuePhone(10) && phone.MayQueuePhone(11) && phone.MayQueuePhone(12) &&
            ReferenceEquals(phone, phone.BookPhone(10)) && phone.Quote(BetterFeelChips.Hidden, false, 11) == 300 &&
            phone.Quote(BetterFeelChips.Explicit, false, 11) == 0 &&
            phone.PayListPrice(BetterFeelChips.Hidden, false, 11, 300).Chips == BetterFeelChips.Both,
            "phone order is one next-day booking, only missing goods, original prices");
        var decline = intro.EndIntro(10).BookPhone(10);
        check(decline.Quote(BetterFeelChips.Both, false, 11) == 400 && decline.EndPhoneVisit().MayBookPhone,
            "an initial pass lets both be bought by phone with no discount, another pass allows rebooking");
        check(BetterFeelFirstBatch.TryDecode(phone.Encode(), out var parsedPhone) &&
            parsedPhone.PhoneDue == phone.PhoneDue && parsedPhone.Missing == BetterFeelChips.Hidden &&
            BetterFeelFirstBatch.TryDecode(bundle.Encode(), out var parsedDone) && !parsedDone.MayBookPhone,
            "persisted partial, booked, and fully paid states retain exact eligibility");
        check(!BetterFeelFirstBatch.TryDecode(bundle.Encode().Replace("|3|0","|4|0"), out _) &&
            !BetterFeelFirstBatch.TryDecode("1|bad", out _), "damaged histories fail closed, not free eligibility");
    }
}
