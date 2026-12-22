using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BraindanceExpansion
{
    // Only accepted commissions are saved. An unfinished handover can coexist with
    // the next day's sale, without overwriting either of the overnight contracts.
    internal sealed class StreetOrder
    {
        internal Guid Id { get; }
        internal int Due { get; }
        internal string Theme { get; }
        internal int BasePrice { get; }
        internal string Extra { get; }
        internal string Portrait { get; }

        private StreetOrder(Guid id, int due, string theme, int price, string extra, string portrait)
        {
            Id = id; Due = due; Theme = theme; BasePrice = price; Extra = extra; Portrait = portrait;
        }

        internal static int CommissionChance(int day)
        {
            int early = Balance.Int("supply.buyback_commission_percent", 75, 0, 100, "第1-14天灯牌卖家中自录委托的比例（%）。");
            if (day < 15) return early;
            int mid = Math.Min(early, Balance.Int("supply.buyback_commission_day15_percent", 65, 0, 100, "第15-39天灯牌卖家中自录委托的比例（%）。"));
            if (day < 40) return mid;
            int late = Math.Min(mid, Balance.Int("supply.buyback_commission_day40_percent", 55, 0, 100, "第40-74天灯牌卖家中自录委托的比例（%）。"));
            if (day < 75) return late;
            return Math.Min(late, Balance.Int("supply.buyback_commission_day75_percent", 45, 0, 100, "第75天起灯牌卖家中自录委托的比例（%）。"));
        }

        internal static bool IsCommission(int roll, int day = 1) => roll >= 0 && roll < CommissionChance(day);

        internal static int Fee(int price, string extra)
        {
            int finished = TapeMarketRules.CommissionValue(price, extra.Length == 0 ? Array.Empty<string>() : new[] { extra });
            return checked((int)(((long)finished *
                Balance.Int("supply.buyback_commission_fee_percent", 50, 1, 1000, "自录酬劳占粗剪后成品估值的百分比（%）。") + 50) / 100));
        }

        private static bool ValidPortrait(string name) => !string.IsNullOrEmpty(name) && name.Length <= 128 &&
            name.IndexOf('|') < 0 && name.IndexOf(';') < 0;

        internal static string RollExtra(string[] candidates, Func<int, int> roll)
        {
            if (candidates.Length == 0 || roll(100) >=
                Balance.Int("supply.buyback_commission_extra_percent", 50, 0, 100, "自录母带附带一个额外词条的概率（%）。")) return "";
            int index = roll(candidates.Length);
            return index >= 0 && index < candidates.Length ? candidates[index] : "";
        }

        internal static StreetOrder? Accept(Guid id, int today, PrimaryDefinition theme, string portrait,
            int cash, int quoted, string extra)
        {
            if (id == Guid.Empty || today < 0 || today == int.MaxValue || !ValidPortrait(portrait) ||
                !theme.LegalOrdinary || !theme.Valid() || theme.FixedBase < 100 ||
                (extra.Length != 0 && !TapeMarketRules.IsKnownTrait(extra)) ||
                quoted != Fee(theme.FixedBase, extra) || !EditorServiceRules.CanPay(cash, quoted)) return null;
            return new StreetOrder(id, today + 1, theme.Id, theme.FixedBase, extra, portrait);
        }

        internal Tape? BuildDelivery(int day, PrimaryDefinition? theme, int complexity) =>
            day >= Due && theme != null && theme.Id == Theme && theme.LegalOrdinary
                ? theme.CreateRaw(Id, complexity, BasePrice, Extra, previouslyRecorded: true) : null;

        private string Encode() => string.Join("|", Id.ToString("N"), Due.ToString(CultureInfo.InvariantCulture),
            Theme, BasePrice.ToString(CultureInfo.InvariantCulture), Extra, Portrait);

        internal static string Write(List<StreetOrder> orders) =>
            orders.Count == 0 ? "" : "1;" + string.Join(";", orders.Select(order => order.Encode()));

        internal static bool TryRead(string value, out List<StreetOrder> orders)
        {
            orders = new List<StreetOrder>();
            if (string.IsNullOrEmpty(value)) return true;
            if (!value.StartsWith("1;", StringComparison.Ordinal)) return false;
            var ids = new HashSet<Guid>();
            foreach (var record in value.Substring(2).Split(';'))
            {
                var p = record.Split('|');
                if (p.Length != 6 || !Guid.TryParseExact(p[0], "N", out var id) || id == Guid.Empty || !ids.Add(id) ||
                    !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out int due) || due < 1 ||
                    p[2].Length == 0 || p[2].Length > 48 ||
                    !int.TryParse(p[3], NumberStyles.None, CultureInfo.InvariantCulture, out int price) ||
                    price < 100 || price > 1000000 || (p[4].Length != 0 && !TapeMarketRules.IsKnownTrait(p[4])) ||
                    !ValidPortrait(p[5])) return false;
                orders.Add(new StreetOrder(id, due, p[2], price, p[4], p[5]));
            }
            return true;
        }
    }
}
