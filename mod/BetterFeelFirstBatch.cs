using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    [Flags]
    internal enum BetterFeelChips { None = 0, Explicit = 1, Hidden = 2, Both = Explicit | Hidden }

    // One run-scoped advertising unlock, with independent paid cohorts until one sells out.
    internal sealed class BetterFeelFirstBatch
    {
        internal const int MinimumOrderTapes = 4, MaximumRegularTapes = 6, MaximumBudgetTapes = 2;
        internal const int MaximumOrderTapes = MaximumRegularTapes + MaximumBudgetTapes;
        internal static int OrderCount(int distinctThemes, int requested, int minimum = MinimumOrderTapes) => distinctThemes < minimum ? 0 :
            Math.Min(distinctThemes, Math.Min(MaximumRegularTapes, Math.Max(minimum, requested)));

        internal static BetterFeelFirstBatch Empty { get; } = new BetterFeelFirstBatch(Guid.Empty, 0,
            Array.Empty<Guid>(), Array.Empty<Guid>(), 0, false, 0, false, BetterFeelChips.None, 0);

        private BetterFeelFirstBatch(Guid visit, int boughtDay, Guid[] tapes, Guid[] sold,
            int lastSale, bool sealedBatch, int introShown, bool introEnded, BetterFeelChips chips, int phoneDue, BetterFeelFirstBatch[]? additional = null)
        {
            Visit = visit; BoughtDay = boughtDay; Tapes = tapes; Sold = sold; LastSale = lastSale;
            Sealed = sealedBatch; IntroShown = introShown; IntroEnded = introEnded; Chips = chips; PhoneDue = phoneDue;
            Additional = additional ?? Array.Empty<BetterFeelFirstBatch>();
        }

        private BetterFeelFirstBatch[] Additional { get; }
        internal bool TrackingComplete => IntroDue > 0 || IntroShown > 0;
        internal bool HasUnsoldTape(Guid tape) => !TrackingComplete && ((Tapes.Contains(tape) && !Sold.Contains(tape)) || Additional.Any(b => b.Tapes.Contains(tape) && !b.Sold.Contains(tape)));
        private IEnumerable<BetterFeelFirstBatch> Cohorts() => new[] { WithoutAdditional() }.Concat(Additional);
        private BetterFeelFirstBatch WithoutAdditional() => Additional.Length == 0 ? this : With(additional: Array.Empty<BetterFeelFirstBatch>());
        internal Guid Visit { get; }
        internal int BoughtDay { get; }
        internal Guid[] Tapes { get; }
        internal Guid[] Sold { get; }
        internal int LastSale { get; }
        internal bool Sealed { get; }
        internal int IntroShown { get; }
        internal bool IntroEnded { get; }
        internal BetterFeelChips Chips { get; }
        internal int PhoneDue { get; }
        internal BetterFeelChips Missing => BetterFeelChips.Both & ~Chips;
        internal int IntroDue => Sealed && Tapes.Length > 0 && Sold.Length == Tapes.Length && ValidDay(LastSale)
            ? LastSale + Balance.Int("betterfeel.ad_intro_delay_days", 1, 1, 365, "任意一批购买的超梦全部卖出后，广告代表来访延迟（游戏天）") : 0;
        internal bool MayQueueIntro(int day) => ValidDay(day) && IntroDue > 0 && day >= IntroDue && IntroShown == 0;
        internal bool ShowSupplyHint => IntroShown == 0 && !IntroEnded && Chips == BetterFeelChips.None;
        internal bool MayBookPhone => IntroEnded && Missing != BetterFeelChips.None && PhoneDue == 0;
        internal bool MayQueuePhone(int day) => ValidDay(day) && IntroEnded && Missing != BetterFeelChips.None &&
            PhoneDue > 0 && day >= PhoneDue;

        private static bool ValidDay(int day) => day > 0 && day < int.MaxValue - 1;

        private BetterFeelFirstBatch With(Guid? visit = null, int? boughtDay = null, Guid[]? tapes = null,
            Guid[]? sold = null, int? lastSale = null, bool? sealedBatch = null, int? introShown = null,
            bool? introEnded = null, BetterFeelChips? chips = null, int? phoneDue = null, BetterFeelFirstBatch[]? additional = null) =>
            new BetterFeelFirstBatch(visit ?? Visit, boughtDay ?? BoughtDay, tapes ?? Tapes, sold ?? Sold,
                lastSale ?? LastSale, sealedBatch ?? Sealed, introShown ?? IntroShown, introEnded ?? IntroEnded,
                chips ?? Chips, phoneDue ?? PhoneDue, additional ?? Additional);

        // Never merge visits or physical IDs. When one sealed cohort completes,
        // keep its existing v1 unlock record and discard only obsolete tracking.
        private static BetterFeelFirstBatch Combine(BetterFeelFirstBatch[] cohorts)
        {
            var winner = cohorts.Where(b => b.IntroDue > 0).OrderBy(b => b.LastSale).FirstOrDefault();
            return winner ?? cohorts[0].With(additional: cohorts.Skip(1).ToArray());
        }

        internal BetterFeelFirstBatch AddPaidTape(Guid visit, Guid tape, int day, int paid)
        {
            if (!ValidDay(day) || paid <= 0 || visit == Guid.Empty || tape == Guid.Empty || TrackingComplete)
                return this;
            var cohorts = Cohorts().ToArray();
            if (cohorts.Any(b => b.Tapes.Contains(tape))) return this;
            int index = Array.FindIndex(cohorts, b => b.Visit == visit);
            if (index < 0)
            {
                if (cohorts.Any(b => b.Visit != Guid.Empty && !b.Sealed)) return this;
                var next = Empty.With(visit, day, new[] { tape });
                if (Visit == Guid.Empty) return next;
                return With(additional: Additional.Append(next).ToArray());
            }
            var batch = cohorts[index];
            if (batch.Sealed || day != batch.BoughtDay || batch.Tapes.Length >= MaximumOrderTapes) return this;
            cohorts[index] = batch.With(tapes: batch.Tapes.Append(tape).ToArray());
            return Combine(cohorts);
        }

        internal BetterFeelFirstBatch CloseSupplyVisit(Guid visit)
        {
            if (visit == Guid.Empty || TrackingComplete) return this;
            var cohorts = Cohorts().ToArray();
            int index = Array.FindIndex(cohorts, b => b.Visit == visit && !b.Sealed);
            if (index < 0) return this;
            cohorts[index] = cohorts[index].With(sealedBatch: true);
            return Combine(cohorts);
        }

        internal BetterFeelFirstBatch CloseAllSupplyVisits()
        {
            var result = this;
            foreach (var cohort in Cohorts())
                if (!cohort.Sealed) result = result.CloseSupplyVisit(cohort.Visit);
            return result;
        }

        internal BetterFeelFirstBatch RecordCashSale(Guid tape, int day, int amount)
        {
            if (!ValidDay(day) || amount <= 0 || !HasUnsoldTape(tape)) return this;
            var cohorts = Cohorts().ToArray();
            int index = Array.FindIndex(cohorts, b => b.Tapes.Contains(tape));
            if (index < 0 || day < cohorts[index].BoughtDay) return this;
            var batch = cohorts[index];
            cohorts[index] = batch.With(sold: batch.Sold.Append(tape).ToArray(), lastSale: Math.Max(batch.LastSale, day));
            return Combine(cohorts);
        }

        internal BetterFeelFirstBatch ShowIntro(int day) =>
            MayQueueIntro(day) ? With(introShown: day) : this;

        internal BetterFeelFirstBatch EndIntro(int day) =>
            !IntroEnded && IntroShown > 0 && day >= IntroShown ? With(introEnded: true) : this;

        internal BetterFeelFirstBatch BookPhone(int day) =>
            ValidDay(day) && MayBookPhone ? With(phoneDue: checked(day + Balance.Int("betterfeel.ad_phone_delay_days", 1, 1, 365, "电话预约购买广告芯片后，倍感代表到店延迟（游戏天）"))) : this;

        internal BetterFeelFirstBatch EndPhoneVisit() =>
            PhoneDue > 0 ? With(phoneDue: 0) : this;

        internal int Quote(BetterFeelChips choice, bool introductory, int day)
        {
            if (!ValidDay(day) || choice == BetterFeelChips.None || (choice & Missing) != choice ||
                (introductory ? IntroEnded || IntroShown != day : !MayQueuePhone(day))) return 0;
            if (choice == BetterFeelChips.Both) return introductory ? BetterFeelCheckout.IntroPairPrice : BetterFeelCheckout.SinglePrice(BetterFeelChips.Explicit) + BetterFeelCheckout.SinglePrice(BetterFeelChips.Hidden);
            return BetterFeelCheckout.SinglePrice(choice);
        }

        internal BetterFeelFirstBatch BuyChips(BetterFeelChips choice, bool introductory, int day, int amount)
        {
            int quote = Quote(choice, introductory, day);
            if (quote <= 0 || quote != amount) return this;
            return With(chips: Chips | choice, introEnded: introductory || IntroEnded, phoneDue: 0);
        }

        internal BetterFeelFirstBatch RecordNativeChipSale(BetterFeelChips choice, bool introductory, int day,
            int originalPhoneDue, BetterFeelChips alreadyPaidThisVisit, int actualPaid)
        {
            int expected = BetterFeelCheckout.ExpectedPrice(this, choice, introductory, day, originalPhoneDue, alreadyPaidThisVisit);
            if (expected <= 0 || expected != actualPaid) return this;
            return RecordVerifiedNativeChipSale(choice, introductory, day, originalPhoneDue, alreadyPaidThisVisit);
        }

        // Called only after the live merchant has verified the native quote, cash debit,
        // physical purchase receipts and custody; a perfume-adjusted price is legitimate.
        internal BetterFeelFirstBatch RecordVerifiedNativeChipSale(BetterFeelChips choice, bool introductory, int day,
            int originalPhoneDue, BetterFeelChips alreadyPaidThisVisit)
        {
            if (BetterFeelCheckout.ExpectedPrice(this, choice, introductory, day, originalPhoneDue, alreadyPaidThisVisit) <= 0)
                return this;
            return With(chips: Chips | choice, introEnded: introductory || IntroEnded, phoneDue: 0);
        }

        internal string Encode()
        {
            if (Additional.Length > 0) return "2~" + string.Join("~", Cohorts().Select(b => b.Encode()));
            static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
            static string Ids(Guid[] ids) => string.Join(",", ids.Select(id => id.ToString("N")));
            return string.Join("|", "1", Visit.ToString("N"), Number(BoughtDay), Ids(Tapes), Ids(Sold),
                Number(LastSale), Sealed ? "1" : "0", Number(IntroShown), IntroEnded ? "1" : "0", Number((int)Chips), Number(PhoneDue));
        }

        internal static bool TryDecode(string raw, out BetterFeelFirstBatch state)
        {
            state = Empty;
            if (raw.Length == 0) return true;
            if (raw.StartsWith("2~", StringComparison.Ordinal))
            {
                var parts = raw.Split('~');
                if (parts.Length < 3) return false;
                var cohorts = new List<BetterFeelFirstBatch>();
                var visits = new HashSet<Guid>();
                var tapesSeen = new HashSet<Guid>();
                foreach (var part in parts.Skip(1))
                {
                    if (!part.StartsWith("1|", StringComparison.Ordinal) || !TryDecode(part, out var batch) ||
                        batch.Visit == Guid.Empty || batch.TrackingComplete || !visits.Add(batch.Visit) ||
                        batch.Tapes.Any(id => !tapesSeen.Add(id))) return false;
                    cohorts.Add(batch);
                }
                if (cohorts.Count(b => !b.Sealed) > 1) return false;
                state = cohorts[0].With(additional: cohorts.Skip(1).ToArray());
                return true;
            }
            static bool Number(string v, out int n) => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out n);
            static bool Ids(string str, out Guid[] ids)
            {
                ids = Array.Empty<Guid>();
                if (str.Length == 0) return true;
                var split = str.Split(',');
                if (split.Length > MaximumOrderTapes) return false;
                var decoded = new Guid[split.Length];
                for (int index = 0; index < split.Length; index++)
                    if (!Guid.TryParseExact(split[index], "N", out decoded[index]) || decoded[index] == Guid.Empty) return false;
                if (decoded.Distinct().Count() != decoded.Length) return false;
                ids = decoded;
                return true;
            }
            var p = raw.Split('|');
            if (p.Length != 11 || p[0] != "1" || !Guid.TryParseExact(p[1], "N", out var visit) ||
                !Number(p[2], out int boughtDay) || !Ids(p[3], out var tapes) || !Ids(p[4], out var sold) ||
                !Number(p[5], out int lastSale) || p[6] != "0" && p[6] != "1" || !Number(p[7], out int seen) ||
                p[8] != "0" && p[8] != "1" || !Number(p[9], out int chips) || chips > (int)BetterFeelChips.Both ||
                !Number(p[10], out int phoneDue)) return false;
            bool sealedBatch = p[6] == "1", ended = p[8] == "1";
            if ((tapes.Length > 0) != ValidDay(boughtDay) || (tapes.Length > 0) != (visit != Guid.Empty) ||
                tapes.Length == 0 && (boughtDay != 0 || sealedBatch) ||
                sold.Any(id => !tapes.Contains(id)) || (sold.Length == 0) != (lastSale == 0) ||
                lastSale != 0 && (!ValidDay(lastSale) || lastSale < boughtDay) ||
                seen != 0 && (!ValidDay(seen) || !sealedBatch || sold.Length != tapes.Length || lastSale >= seen) ||
                ended && seen == 0 || chips > 0 && !ended ||
                phoneDue > 0 && (!ValidDay(phoneDue) || !ended || chips == (int)BetterFeelChips.Both || phoneDue <= seen))
                return false;
            state = new BetterFeelFirstBatch(visit, boughtDay, tapes, sold, lastSale, sealedBatch, seen, ended,
                (BetterFeelChips)chips, phoneDue);
            return true;
        }
    }
}
