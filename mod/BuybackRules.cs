using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class BuybackRules
    {
        internal const string SignId = "braindance_buyback_sign";
        internal const string SupplierId = "braindance_expansion_ordinary_supplier";
        internal const string CutClientId = "braindance_expansion.rough_cut_client";
        internal const int WholesaleDiscount = 25;
        internal static int SingleDiscount => Balance.Int("supply.buyback_single_discount_percent", 10, 0, WholesaleDiscount,
            "普通卖家的单件报价折扣（整数百分比）；原版批发按折后报价结算。");
        internal const string SpriteKey = "braindance_sign_b_on";
        internal const int Width = 2;
        internal const int Height = 2;
        // Base value is independent of the showcase invitation.
        internal static int TrialSignBaseValue => Balance.Int("supply.buyback_sign_price", 300, 0, 1000000, "超梦收购灯牌基础价格（信用点）");
        internal static int TrialSupplierChance => Balance.Int("supply.buyback_supplier_chance", 75, 0, 100, "无剪辑委托时灯牌吸引卖家的概率（%），0 禁用卖家");
        internal static int CutClientChance => Balance.Int("supply.cut_client_chance", 50, 0, 100, "灯牌可接剪辑委托时，剪辑委托人占比（%）");
        private static int BaseCutFee(int grade) => grade switch
        {
            0 => Balance.Int("supply.cut_client_fee_1", 100, 1, 1000000, "一档代客粗剪的报酬（信用点）"),
            1 => Balance.Int("supply.cut_client_fee_2", 125, 1, 1000000, "二档代客粗剪的报酬（信用点）"),
            2 => Balance.Int("supply.cut_client_fee_3", 180, 1, 1000000, "三档代客粗剪的报酬（信用点）"),
            3 => Balance.Int("supply.cut_client_fee_4", 250, 1, 1000000, "四档代客粗剪的报酬（信用点）"),
            _ => throw new System.ArgumentOutOfRangeException(nameof(grade))
        };

        internal static int CutFee(int grade, int day = 1) => (int)System.Math.Min(int.MaxValue,
            BaseCutFee(grade) + (long)System.Math.Max(0, day - 1) *
                Balance.Int("supply.cut_client_daily_growth", 2, 0, 1000, "普通粗剪委托自第 2 天起每天增加的报酬（信用点）。"));

        // Cumulative thresholds for the agreed 15/40/75 day tiers.
        internal static int CutGrade(int day, int roll)
        {
            var cut = day < 15 ? (25, 50, 75) : day < 40 ? (10, 45, 80) :
                day < 75 ? (5, 25, 70) : (0, 10, 50);
            return roll < cut.Item1 ? 0 : roll < cut.Item2 ? 1 : roll < cut.Item3 ? 2 : 3;
        }

        internal static bool FactionCutDue(int day, int last, bool serviceUnlocked, out int first)
        {
            first = Balance.Int("supply.cut_faction_first_day", 15, 1, 1000000, "势力代剪最早来访日。");
            return serviceUnlocked && day >= first && (last <= 0 || (long)day - last >= 2);
        }

        internal static int FactionCutChance(double reputation, int day, int last, bool serviceUnlocked)
        {
            if (!FactionCutDue(day, last, serviceUnlocked, out int first) || double.IsNaN(reputation)) return 0;
            int threshold = Balance.Int("supply.cut_faction_min_reputation", 20, 0, 200, "势力代剪开始出现的声望门槛。");
            if (reputation < threshold) return 0;
            int middle = System.Math.Max(first, Balance.Int("supply.cut_faction_middle_day", 30, 1, 1000000, "势力代剪中期档起始日。"));
            int late = System.Math.Max(middle, Balance.Int("supply.cut_faction_late_day", 60, 1, 1000000, "势力代剪后期档起始日。"));
            int cap = day < middle ? Balance.Int("supply.cut_faction_early_cap", 10, 0, 50, "势力代剪前期单方概率上限。") :
                day < late ? Balance.Int("supply.cut_faction_middle_cap", 20, 0, 50, "势力代剪中期单方概率上限。") :
                Balance.Int("supply.cut_faction_late_cap", 30, 0, 50, "势力代剪后期单方概率上限。");
            return (int)System.Math.Min(cap, 5 + System.Math.Floor((reputation - threshold) / 2));
        }

        internal static int PickFactionCut(int black, int upper, int roll) =>
            roll < 0 || roll >= 100 ? 0 : roll < black ? 1 : roll < black + upper ? 2 : 0;

        internal static int FactionCutFee(bool upper, int value) => (int)System.Math.Min(int.MaxValue,
            (upper ? 450L : 300L) + TapeMarketRules.Percent(value, upper ? 15 : 25));

        internal static bool ShouldStock(bool alreadyOwned, bool listedNow) => !alreadyOwned && !listedNow;

        internal static bool IsSignGuest(string id) => id == CutClientId || id == SupplierId;

        // A single available service keeps its configured chance. With both enabled
        // the seller gets the remainder, including self-recording offers.
        internal static (int Cut, int Seller) Chances(bool canCut, bool canSell)
        {
            int cut = canCut ? CutClientChance : 0;
            int seller = canSell ? TrialSupplierChance : 0;
            return (cut, cut > 0 && seller > 0 ? 100 - cut : seller);
        }

        internal static string? PickGuest((int Cut, int Seller) chances, int roll)
        {
            if (roll < 0 || roll >= chances.Cut + chances.Seller) return null;
            return roll < chances.Cut ? CutClientId : SupplierId;
        }

        internal static void AppendForecast(List<(string ClientId, int Chance, string AttractedItemId)> rows,
            (int Cut, int Seller) chances)
        {
            foreach (var row in rows)
                if (IsSignGuest(row.ClientId)) return;

            // The UI uses the client name for a service, and the sign type for sellers.
            if (chances.Cut > 0) rows.Add((CutClientId, chances.Cut, string.Empty));
            if (chances.Seller > 0) rows.Add((SupplierId, chances.Seller, SignId));
        }

        internal static bool ListPair(System.Func<int, bool> listOne) => listOne(0) && listOne(1);

        internal static bool IsOrdinaryFinished(Tape? tape) =>
            tape?.Role == TapeRole.Finished && !tape.Content.IsBlack &&
            !tape.Content.HasSpecialTag && !tape.Content.IsEffectivelyContraband;
    }
}
