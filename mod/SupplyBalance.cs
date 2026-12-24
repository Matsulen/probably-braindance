using System;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    internal enum StockChannel { Jackson, Scavenger, Thief, BetterFeel }
    internal enum FinishedSupplier { BuybackSign, BlackLamp, BetterFeel, Cheap }

    internal readonly struct SuppliedTraits
    {
        internal readonly string Extras, Faults;
        internal readonly EditKind Edit;
        internal readonly bool MarkSpecial => Extras.Split(',').Contains("heavy-gore");

        internal SuppliedTraits(string extra, string faults, EditKind edit)
        { Extras = extra; Faults = faults; Edit = edit; }
    }

    internal static class SupplyBalance
    {
        // Initial gameplay tuning; independent from the inventory implementation and the game's native DNA rules.
        internal static int JacksonPlayerChance => Balance.Int("supply.jackson_player_chance", 25, 0, 100, "杰克逊博士上架 BDD-100 的概率（%）");
        internal static int ScavengerPlayerChance => Balance.Int("supply.scavenger_player_chance", 10, 0, 100, "拾荒者上架播放器的概率（%）");
        internal static int ThiefPlayerChance => Balance.Int("supply.thief_player_chance", 12, 0, 100, "小偷上架播放器的概率（%）");
        private static (int basic, int carbon, int limited) TierWeights(string source, string name, int basic, int carbon, int limited) =>
            (Balance.Int("supply." + source + "_player_basic_weight", basic, 0, 1000, name + "：BDD-100 型号出现权重"),
             Balance.Int("supply." + source + "_player_carbon_weight", carbon, 0, 1000, name + "：BDD-3007X 型号出现权重"),
             Balance.Int("supply." + source + "_player_limited_weight", limited, 0, 1000, name + "：BDD-LX 型号出现权重"));
        private static readonly string[] NewExtraIds = ExpandedTraits.Extras.Select(x => x.Id).ToArray();
        private static readonly string[] NormalRequests =
        {
            "single-pov", "dual-pov", "clear-audio", "olfactory-data", "high-picture-quality",
            "well-known", "celebrity-recording", TapeMarketRules.LuxuryTrait
        };
        private static readonly string[] BlackRequests =
        { "single-pov", "dual-pov", "heavy-gore", "clear-audio" };
        private static readonly (string, int)[] BetterFeelExtras =
        { ("single-pov",4), ("well-known",4), ("clear-audio",4), ("high-picture-quality",4), (TapeMarketRules.LuxuryTrait,1) };
        private static readonly (string, int)[] BuybackExtras =
        { ("single-pov",4), ("dual-pov",4), ("clear-audio",4), ("olfactory-data",4), (TapeMarketRules.LuxuryTrait,1) };
        private static readonly (string, int)[] BlackExtras =
        { ("single-pov",35), ("dual-pov",25), ("heavy-gore",20), ("clear-audio",20), (TapeMarketRules.LuxuryTrait,6) };
        private static readonly (string, int)[] BuybackFaults =
        { ("noise",30), ("low-picture-quality",20), ("rough-cut",14), ("screen-tearing",8), ("audio-distortion",8), ("color-shift",8), ("motion-stutter",5), ("sensory-mismatch",2), ("screen-shake",5) };
        private static readonly (string, int)[] BlackFaults =
        { ("noise",20), ("low-picture-quality",15), ("rough-cut",12), ("poor-quality",10), ("screen-tearing",8), ("audio-distortion",8), ("color-shift",6), ("motion-stutter",8), ("sensory-mismatch",7), ("screen-shake",6) };

        internal static int FaultCount(FinishedSupplier source, int day, Func<int,int> roll)
        {
            if (source == FinishedSupplier.BetterFeel) return 0;
            int tier = day < 15 ? 0 : day < 40 ? 1 : 2;
            var weights = source == FinishedSupplier.Cheap ? new[]{0,15,55,30} :
                source == FinishedSupplier.BlackLamp ? (tier==0?new[]{10,35,40,15}:tier==1?new[]{20,40,30,10}:new[]{35,45,15,5}) :
                (tier==0?new[]{20,50,30,0}:tier==1?new[]{40,45,15,0}:new[]{55,35,10,0});
            var profile = source == FinishedSupplier.Cheap ? "cheap" : (source == FinishedSupplier.BlackLamp ? "black" : "buyback") + "_t" + (tier+1);
            var choices=weights.Select((w,i)=>(i, (source==FinishedSupplier.Cheap && i==0 || source==FinishedSupplier.BuybackSign && i==3)
                ? 0 : Balance.Int("supply.fault_count_"+profile+"_"+i,w,0,1000,"各供货档位瑕疵数量权重。"))).ToArray();
            int total=choices.Sum(x=>x.Item2);
            if(total==0) return source==FinishedSupplier.Cheap?1:0;
            int n=roll(total);
            foreach(var pair in choices){if(n<pair.Item2)return pair.Item1;n-=pair.Item2;}
            return source==FinishedSupplier.Cheap?1:0;
        }

        private static readonly (EditKind, int)[] BetterFeelEdits =
        { (EditKind.PremiumEdit,50), (EditKind.Stabilization,30), (EditKind.Dolby,20) };
        private static readonly (EditKind, int)[] BuybackEdits =
        { (EditKind.Stabilization,1), (EditKind.PremiumEdit,1) };
        private static readonly (EditKind, int)[] BlackEdits =
        { (EditKind.Stabilization,1), (EditKind.Dolby,1) };

        internal static int BlankStock(bool extra1, bool extra2, bool jackson1, bool jackson2) =>
            Balance.Int("supply.jackson_blank_base", 1, 0, 20, "杰克逊博士每次保底上架的空白盘数量（张）") +
            (extra1 ? 1 : 0) + (extra2 ? 1 : 0) +
            (jackson1 ? Balance.Int("supply.jackson_blank_upgrade_1", 1, 0, 20, "博士一级人脉额外上架的空白盘数量（张）") : 0) +
            (jackson2 ? Balance.Int("supply.jackson_blank_upgrade_2", 1, 0, 20, "博士二级人脉额外上架的空白盘数量（张）") : 0);

        private static bool Chance(int roll, int percent) => roll >= 0 && roll < percent;

        internal static string? PlayerFor(StockChannel channel, Func<int,int> roll)
        {
            if (channel == StockChannel.Jackson)
                return Chance(roll(100), JacksonPlayerChance) ? PlayerCatalog.BasicId : null;
            if (channel == StockChannel.Scavenger && !Chance(roll(100), ScavengerPlayerChance) ||
                channel == StockChannel.Thief && !Chance(roll(100), ThiefPlayerChance)) return null;
            var weights = channel == StockChannel.BetterFeel ? TierWeights("betterfeel", "倍感配送", 80, 18, 2) :
                channel == StockChannel.Thief ? TierWeights("thief", "小偷库存", 65, 30, 5) :
                TierWeights("scavenger", "拾荒者库存", 82, 16, 2);
            int total = weights.basic + weights.carbon + weights.limited;
            if (total == 0) return channel == StockChannel.BetterFeel ? PlayerCatalog.BasicId : null;
            int n = roll(total);
            if (n < 0 || n >= total)
                return channel == StockChannel.BetterFeel ? PlayerCatalog.BasicId : null;
            return n < weights.basic ? PlayerCatalog.BasicId :
                n < weights.basic + weights.carbon ? PlayerCatalog.CarbonId : PlayerCatalog.LimitedId;
        }

        internal static bool IsPlayerId(string? id) =>
            id == PlayerCatalog.BasicId || id == PlayerCatalog.CarbonId || id == PlayerCatalog.LimitedId;

        internal static bool IsOrdinaryRequestExtra(string id) =>
            NormalRequests.Contains(id) || NewExtraIds.Contains(id);

        internal static string RequestExtra(bool black, Func<int,int> roll)
        {
            var pool = (black ? BlackRequests : NormalRequests).Concat(NewExtraIds).ToArray();
            int i = roll(pool.Length);
            return i >= 0 && i < pool.Length ? pool[i] : pool[0];
        }

        internal static SuppliedTraits RollTraits(FinishedSupplier source, Func<int,int> roll, int day = 1)
        {
            bool company = source == FinishedSupplier.BetterFeel;
            bool black = source == FinishedSupplier.BlackLamp;
            bool cheap = source == FinishedSupplier.Cheap;
            var faults = new List<string>();
            int faultCount = FaultCount(source, day, roll);
            var faultPool = Weighted(black || cheap ? BlackFaults : BuybackFaults,
                cheap ? "cheap_fault" : black ? "black_fault" : "buyback_fault","供货：瑕疵");
            for(int i=0;i<faultCount;i++)
            {
                var f=Choose(faultPool,id=>!faults.Contains(id),roll);
                if(f==null) break;
                faults.Add(f);
            }
            string fault = string.Join(",",faults);

            var extras = company ? Weighted(BetterFeelExtras, "betterfeel_trait", "倍感供货：额外词条") :
                black ? Weighted(BlackExtras, "black_trait", "黑灯供货：额外词条") :
                Weighted(BuybackExtras, "buyback_trait", "普通来客：额外词条");
            var sourceKey = company ? "betterfeel" : black ? "black" : "buyback";
            // Keep the existing weighting scale and make the expanded pool independently tunable.
            var additionalWeight = Balance.Int("supply." + sourceKey + "_expanded_trait_weight", black ? 3 : 1, 0, 1000, "供应来源中新额外词条各自的选择权重，0 禁用。");
            if (additionalWeight > 0) extras = extras.Concat(NewExtraIds.Select(id => (id, additionalWeight))).ToArray();
            int count = company ? (Chance(roll(100), Balance.Int("supply.betterfeel_third_trait_chance", 20, 0, 100, "倍感成品出现第三项额外词条的概率（%）")) ? 3 : 2) :
                black ? 1 : (Chance(roll(100), Balance.Int("supply.buyback_second_trait_chance", 25, 0, 100, "灯牌普通供货出现第二项额外词条的概率（%）")) ? 2 : 1);
            var selected = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                string? next = Choose(extras, id => TraitCompatibleWithFault(id, fault) &&
                    selected.All(old => old != id && CompatiblePair(old, id)), roll);
                if (next == null) break;
                selected.Add(next);
            }

            EditKind edit = EditKind.None;
            int editChance = company
                ? Balance.Int("supply.betterfeel_pre_edit_chance", 25, 0, 100, "倍感供货成品预装剪辑的概率（%）")
                : Balance.Int("supply.visitor_pre_edit_chance", 15, 0, 100, "普通及黑灯来客供货成品预装剪辑的概率（%）");
            if (Chance(roll(100), editChance))
                edit = Choose(company ? Weighted(BetterFeelEdits, "betterfeel_edit", "倍感供货：已有剪辑") :
                    black ? Weighted(BlackEdits, "black_edit", "黑灯供货：已有剪辑") :
                    Weighted(BuybackEdits, "buyback_edit", "普通来客：已有剪辑"),
                    kind => EditCompatibleWithFault(kind, fault), roll);

            var result = new SuppliedTraits(string.Join(",", selected), fault, edit);
            return TraitsValid(result, black) ? result : new SuppliedTraits("", "", EditKind.None);
        }

        internal static string[] RollActorExtras(bool dark, bool blackTheme, int configuredCount, Func<int,int> roll)
        {
            int count = Math.Min(4, Math.Max(dark ? 2 : 3, configuredCount));
            var pool = blackTheme ? NormalRequests.Concat(BlackRequests).Distinct(StringComparer.Ordinal).ToArray() : NormalRequests;
            var choices = pool.Concat(NewExtraIds).Select(id => (id, 1)).ToArray();
            var selected = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                string? next = Choose(choices, id => TraitCompatibleWithFault(id, RecordingContent.Noise) &&
                    selected.All(old => old != id && CompatiblePair(old, id)), roll);
                if (next == null) break;
                selected.Add(next);
            }
            return selected.ToArray();
        }

        // A request replaces one of the booked slots. Keep the hidden rolls unchanged
        // across alternatives, including the original plan if the actor decides.
        internal static string[][] UpperPlans(string[] automatic, Func<int, int> roll)
        {
            if (automatic.Length == 0) return new[] { automatic };
            int slot = automatic.Length - 1;
            var candidates = NormalRequests.Concat(NewExtraIds).Distinct(StringComparer.Ordinal)
                .Where(id => TraitCompatibleWithFault(id, RecordingContent.Noise) && !automatic.Contains(id) &&
                    automatic.Take(slot).All(old => CompatiblePair(old, id))).ToList();
            var plans = new List<string[]>(4);
            while (plans.Count < 3 && candidates.Count > 0)
            {
                int index = roll(candidates.Count);
                var plan = (string[])automatic.Clone();
                plan[slot] = candidates[index];
                plans.Add(plan);
                candidates.RemoveAt(index);
            }
            plans.Add(automatic);
            return plans.ToArray();
        }

        private static (T, int)[] Weighted<T>((T item, int weight)[] choices, string channel, string description)
        {
            var result = new (T, int)[choices.Length];
            for (int i = 0; i < choices.Length; i++)
            {
                var (item, fallback) = choices[i];
                string name = item?.ToString() ?? "-";
                string label = name.Replace('-', '_').ToLowerInvariant();
                result[i] = (item, Balance.Int("supply." + channel + "_" + label + "_weight",
                    fallback, 1, 1000, description + " " + name + " 的选择权重"));
            }
            return result;
        }

        private static T Choose<T>((T item, int weight)[] choices, Func<T,bool> valid, Func<int,int> roll)
        {
            int total = choices.Where(x => valid(x.item)).Sum(x => x.weight);
            if (total <= 0) return default!;
            int n = roll(total);
            if (n < 0 || n >= total) return default!;
            foreach (var (item, weight) in choices)
            {
                if (!valid(item)) continue;
                if (n < weight) return item;
                n -= weight;
            }
            return default!;
        }

        private static bool CompatiblePair(string a, string b) =>
            !(a == "single-pov" && b == "dual-pov") && !(a == "dual-pov" && b == "single-pov");
        private static bool TraitCompatibleWithFault(string trait, string fault) =>
            !(trait == "high-picture-quality" && fault.Split(',').Contains("low-picture-quality")) &&
            !(trait == "clear-audio" && fault.Split(',').Any(f=>f=="noise" || f=="audio-distortion"));
        private static bool EditCompatibleWithFault(EditKind edit, string fault) =>
            !fault.Split(',').Any(f=>FaultCatalog.Repairs(edit,f)) &&
            !(edit == EditKind.Dolby && fault.Split(',').Contains("noise"));

        internal static bool TraitsValid(SuppliedTraits traits, bool black)
        {
            var extras = traits.Extras.Length == 0 ? Array.Empty<string>() : traits.Extras.Split(',');
            if (extras.Length > 3 || extras.Distinct(StringComparer.Ordinal).Count() != extras.Length ||
                extras.Any(id => (!(black ? NormalRequests.Concat(BlackRequests) : NormalRequests).Contains(id) && !ExpandedTraits.IsExtra(id)) ||
                    !TraitCompatibleWithFault(id, traits.Faults))) return false;
            if (extras.Contains("single-pov") && extras.Contains("dual-pov")) return false;
            var faults = traits.Faults.Length==0 ? Array.Empty<string>() : traits.Faults.Split(',');
            if(faults.Length>3 || faults.Distinct(StringComparer.Ordinal).Count()!=faults.Length ||
                faults.Any(id=>!FaultCatalog.IsKnown(id))) return false;
            if (traits.Edit != EditKind.None && traits.Edit != EditKind.Stabilization &&
                traits.Edit != EditKind.Dolby && traits.Edit != EditKind.PremiumEdit) return false;
            return EditCompatibleWithFault(traits.Edit, traits.Faults);
        }
    }
}
