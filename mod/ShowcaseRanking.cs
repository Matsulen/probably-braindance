using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class ShowcaseRanking
    {
        // ClientGenCheck deduplicates by identifier across all showcase categories.
        internal const string OrdinaryId = "braindance_expansion.ordinary_buyer";
        internal const string HobbyistId = "braindance_expansion.showcase_hobbyist";
        internal const string UpperId = "braindance_expansion.showcase_upper";

        internal static string? PickOrdinaryBuyer(int total, int day)
        {
            if (total <= 0) return null;
            int firstDay = Balance.Int("buyers.showcase_tier_first_day", 14, 1, 100000, "超梦展示柜开始使用玩家档和上层档的最早游戏日，含当天。");
            int hobbyist = Balance.Int("buyers.showcase_hobbyist_threshold", 400, 1, 100000000, "超梦展示总值达到该值（含）时进入超梦玩家档。");
            int upper = Balance.Int("buyers.showcase_upper_threshold", 1000, 1, 100000000, "超梦展示总值达到该值（含）时进入上层区纨绔子弟档。");
            if (day < firstDay || total < hobbyist) return OrdinaryId;
            return total >= Math.Max(upper, hobbyist + 1) ? UpperId : HobbyistId;
        }

        internal static int HedonistChance(int day, int displayValue)
        {
            int firstDay = Balance.Int("buyers.hedonist_first_day", 14, 1, 100000, "超梦寻欢客最早来访日，含当天。");
            int threshold = Balance.Int("buyers.hedonist_threshold", 600, 0, 100000000, "展示的成品超梦总价须高于此值。");
            if (day < firstDay || displayValue <= threshold) return 0;
            int chance = Balance.Int("buyers.hedonist_chance", 30, 0, 100, "超梦寻欢客符合条件时的来访概率（%）。");
            return chance;
        }

        internal static bool RollHedonist(int day, int displayValue, Func<int, bool> roll)
        {
            int chance = HedonistChance(day, displayValue);
            return chance == 100 || (chance > 0 && roll(chance));
        }

        internal static int BlackVisitorBudget(PrimaryDefinition[] catalog, int day, Func<int, int, int> inclusiveRoll)
        {
            // Each active black theme contributes once. Round only after applying the percentage.
            long sum = 0;
            int count = 0;
            foreach (var theme in catalog)
            {
                if (!theme.IsBlack) continue;
                sum += theme.FixedBase;
                count++;
            }
            int rate = Balance.Int("buyers.black_visitor_budget_percent", 150, 0, 1000, "黑超梦题材平均底价的百分比。");
            int bonus = Balance.Int("buyers.hedonist_budget_bonus", 85, 0, 1000000, "黑超梦游客和寻欢客随机预算加成上限（信用点）");
            int daily = Balance.Int("buyers.hedonist_budget_growth", 1, 0, 10000, "黑超梦游客和寻欢客每游戏日的预算增长（信用点）");
            long basis = count > 0 ? (long)Math.Round((decimal)sum * rate / (count * 100m), MidpointRounding.ToEven)
                : Balance.Int("buyers.hedonist_budget_base", 350, 0, 1000000, "缺少黑超梦题材时沿用旧版基础预算。");
            return (int)Math.Min(int.MaxValue / 16, basis + inclusiveRoll(0, bonus) + (long)Math.Max(0, day) * daily);
        }

        internal static int OrdinaryBudget(int day, Func<int, int> roll)
        {
            int minimum = Balance.Int("buyers.ordinary.budget_base", 250, 0, 1000000, "普通超梦买家的基础预算（信用点）。");
            int bonus = Balance.Int("buyers.ordinary.budget_bonus", 150, 0, 1000000, "普通超梦买家预算的随机追加上限（含）。");
            // Same day growth as the native citizen used for this buyer.
            return minimum + roll(bonus + 1) + Math.Max(0, day) / 4;
        }

        internal static int NewBuyerBudget(bool upper, int day, Func<int, int> roll)
        {
            int minimum = upper
                ? Balance.Int("buyers.showcase_upper_budget_base", 1200, 0, 1000000, "上层区纨绔子弟的基础预算（信用点）。")
                : Balance.Int("buyers.showcase_hobbyist_budget_base", 600, 0, 1000000, "超梦玩家的基础预算（信用点）。");
            int bonus = upper
                ? Balance.Int("buyers.showcase_upper_budget_bonus", 300, 0, 1000000, "上层区纨绔子弟预算的随机追加上限（含）。")
                : Balance.Int("buyers.showcase_hobbyist_budget_bonus", 150, 0, 1000000, "超梦玩家预算的随机追加上限（含）。");
            int daily = upper
                ? Balance.Int("buyers.showcase_upper_budget_daily", 1, 0, 1000, "上层区纨绔子弟每游戏日的预算成长（信用点）。")
                : Balance.Int("buyers.showcase_hobbyist_budget_per_four_days", 1, 0, 1000, "超梦玩家每四个游戏日的预算成长（信用点）。");
            long growth = daily * (long)(Math.Max(0, day) / (upper ? 1 : 4));
            return (int)Math.Min(int.MaxValue / 16, minimum + (long)roll(bonus + 1) + growth);
        }

        // Let the native caller select the available slots from this ordered list.
        // Update only our category; existing rows retain their order, including ties.
        internal static List<KeyValuePair<string, int>> MergeCategoryScore(
            List<KeyValuePair<string, int>> rows, string category, int score)
        {
            // A price provider may return a shared list. Never remove or insert in it.
            if (score <= 0)
            {
                int i = 0;
                while (i < rows.Count && rows[i].Key != category) i++;
                if (i == rows.Count) return rows;
            }
            var result = new List<KeyValuePair<string, int>>(rows.Count + 1);
            bool pending = score > 0;
            foreach (var row in rows)
            {
                if (row.Key == category) continue;
                if (pending && row.Value < score)
                {
                    result.Add(new KeyValuePair<string, int>(category, score));
                    pending = false;
                }
                result.Add(row);
            }
            if (pending) result.Add(new KeyValuePair<string, int>(category, score));
            return result;
        }
    }
}
