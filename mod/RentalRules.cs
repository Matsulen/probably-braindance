using System;

namespace BraindanceExpansion
{
    internal enum RentalVisit { None, Customer, Security, Confiscation }

    // One immutable schedule per checkout. The caller persists the drawn term and roll with the
    // item snapshot; reopening the shop, reloading a save, or retrying a placement never rerolls.
    internal readonly struct RentalPlan
    {
        internal int SoldDay { get; }
        internal int PreRentalValue { get; }
        internal int RiskBaseValue { get; }
        internal bool Tracked { get; }
        internal int TermDays { get; }
        internal int DefaultRoll { get; }
        internal int GuaranteedDays { get; }
        internal int DailyCharge { get; }
        internal int TrackingDelay { get; }
        internal bool Defaults { get; }

        internal RentalPlan(int soldDay, int value, int riskBaseValue, bool tracked, int term, int roll,
            int guaranteed, bool defaults, int dailyCharge, int trackingDelay)
        {
            SoldDay = soldDay; PreRentalValue = value; RiskBaseValue = riskBaseValue; Tracked = tracked;
            TermDays = term; DefaultRoll = roll; GuaranteedDays = guaranteed; Defaults = defaults;
            DailyCharge = dailyCharge; TrackingDelay = trackingDelay;
        }

        // No rent on checkout day. A timely return happens during the day, after its opening
        // payment. A default takes effect before the fourth payment, after exactly three rentals.
        internal int TotalPaidDays(int openingDay)
        {
            if (openingDay <= SoldDay) return 0;
            return Math.Min(openingDay - SoldDay, Defaults ? GuaranteedDays : TermDays);
        }

        // Catch-up can span several opening days. Caller only advances its acknowledged paid-day
        // count once money actually posts. An earlier or repeated event generates no new credit.
        internal int RentOwed(int openingDay, int alreadyPaidDays)
        {
            if (alreadyPaidDays < 0 || alreadyPaidDays > RentalRules.MaximumStoredTerm)
                throw new ArgumentOutOfRangeException(nameof(alreadyPaidDays));
            return checked(Math.Max(0, TotalPaidDays(openingDay) - alreadyPaidDays) * DailyCharge);
        }

        internal bool IsLost(int day) => Defaults && !Tracked && day >= SoldDay + GuaranteedDays + 1;

        // A due delivery stays due until the runtime commits successful placement. No further rent
        // accrues if delivery must be retried. A recovered tracked tape never also goes to its renter.
        internal RentalVisit DueVisit(int day, bool black = false)
        {
            if (!Defaults) return day >= SoldDay + TermDays ? RentalVisit.Customer : RentalVisit.None;
            return Tracked && (long)day >= (long)SoldDay + GuaranteedDays + 1 + TrackingDelay
                ? (black ? RentalVisit.Confiscation : RentalVisit.Security) : RentalVisit.None;
        }
    }

    internal static class RentalRules
    {
        internal const int MaximumStoredTerm = 30, MaximumTrackingDelay = 15;
        internal static int MaximumTerm => Balance.Int("rental.term.maximumDays", 7, 1, 30, "新租约随机归还期限的上限（营业日）；已签租约不受影响。");
        internal static int MinimumTerm => Math.Min(MaximumTerm,
            Balance.Int("rental.term.minimumDays", 1, 1, 30, "新租约随机归还期限的下限（营业日），超过上限时使用上限。"));
        internal static int GuaranteedPaidDays => Balance.Int("rental.default.guaranteedPaidDays", 3, 0, 29, "会违约的新租约在违约前照常付租的天数；租期必须长于该值才可能违约。");
        internal static int DefaultChance => Balance.Int("rental.default.chancePercent", 50, 0, 100, "超过高价值门槛且租期够长的租约发生违约的概率（%）。");
        internal static int HighValueThreshold => Balance.Int("rental.default.valueThreshold", 500, 0, 1000000, "盘的基础售价必须高于此值才可能违约（信用点）。");
        internal static int SalePercent => Balance.Int("rental.pricePercent", 20, 1, 100, "出租标签使售价变为原售价的百分之几（%，20 表示降价 80%）。");
        internal static int RentPercent => Balance.Int("rental.dailyRentPercent", 10, 0, 100, "新租约每日租金占出租折扣前估值的比例（%）。");
        internal static int TrackingDelay => Balance.Int("rental.default.trackingDelayDays", 1, 0, 15, "从拒绝归还到追踪归还或扣押间隔的营业日。");
        internal static int SeizureReputationLoss => Balance.Int("rental.seizure.reputationLoss", 3, 0, 100, "治安部扣押被追踪的黑超梦时扣除的声望点数。");

        // Native inspection normally charges one quarter (100 / 25) of item value.
        internal static int SeizureFine(int value, int percent) => value < 1 ? 0 :
            Math.Max(1, value / (100 / Math.Max(1, Math.Min(100, percent))));

        internal static bool IsReturnVisit(RentalVisit visit) => visit == RentalVisit.Customer || visit == RentalVisit.Security;

        // Provenance is checked only when starting a lease. Existing contracts stay in force.
        internal static bool CanStartLease(bool isRental, bool thirdParty) => isRental && !thirdParty;

        // PlayerStore.CheckCrime converts each 300 credits to one FRAUD charge.
        internal static int AddFalseLabelSale(int tracked, int price) =>
            (int)Math.Min(int.MaxValue, (long)Math.Max(0, tracked) + Math.Max(0, price));

        internal static (int Crimes, int Remainder) SplitFalseLabelSales(int tracked) =>
            tracked <= 0 ? (0, 0) : (tracked / 300, tracked % 300);

        // Match TapeMarketRules.Percent: bankers' rounding once, in whole credits. The source value
        // includes non-rental tape modifiers, not the checkout quote, tip, or an already-discounted amount.
        private static int ApplyRate(int preRentalValue, int percent)
        {
            if (preRentalValue < 0) throw new ArgumentOutOfRangeException(nameof(preRentalValue));
            return (int)decimal.Round((decimal)preRentalValue * percent / 100m, 0, MidpointRounding.ToEven);
        }

        internal static int SaleValue(int preRentalValue) => ApplyRate(preRentalValue, SalePercent);
        internal static int DailyRent(int preRentalValue) => ApplyRate(preRentalValue, RentPercent);

        internal static RentalPlan Create(int soldDay, int preRentalValue, int riskBaseValue, bool tracked, int termDays, int defaultRoll,
            bool? lockedDefault = null, int? lockedGuaranteedDays = null, int? lockedDailyCharge = null, int? lockedTrackingDelay = null)
        {
            if (soldDay < 0 || soldDay > int.MaxValue - termDays) throw new ArgumentOutOfRangeException(nameof(soldDay));
            if (preRentalValue < 0) throw new ArgumentOutOfRangeException(nameof(preRentalValue));
            if (riskBaseValue < 0) throw new ArgumentOutOfRangeException(nameof(riskBaseValue));
            if (termDays < 1 || termDays > MaximumStoredTerm) throw new ArgumentOutOfRangeException(nameof(termDays));
            if (defaultRoll < 0 || defaultRoll >= 100) throw new ArgumentOutOfRangeException(nameof(defaultRoll));
            int paid = lockedGuaranteedDays ?? GuaranteedPaidDays;
            bool defaults = lockedDefault ?? (termDays > paid && riskBaseValue > HighValueThreshold &&
                defaultRoll < DefaultChance);
            int delay = lockedTrackingDelay ?? TrackingDelay;
            int daily = lockedDailyCharge ?? Math.Min(DailyRent(preRentalValue), int.MaxValue / termDays);
            if (paid < 0 || paid >= MaximumStoredTerm || (defaults && paid >= termDays) ||
                delay < 0 || delay > MaximumTrackingDelay || daily < 0 || daily > int.MaxValue / termDays)
                throw new ArgumentOutOfRangeException(nameof(lockedDailyCharge));
            return new RentalPlan(soldDay, preRentalValue, riskBaseValue, tracked, termDays, defaultRoll,
                paid, defaults, daily, delay);
        }
    }
}
