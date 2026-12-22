using System;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    internal enum ComplaintRoute { None, Notice, ReturnVisit }

    internal static class TapeMarketRules
    {
        internal const string LuxuryTrait = "luxury-item";
        internal static int MinimumPrice => Balance.Int("tape.price.minimum", 100, 0, 1000000, "成品超梦最低售价（信用点），广告折价后同样生效。");
        internal static int OffThemePercent => Balance.Int("buyers.ordinary.offThemePricePercent", 90, 0, 100, "普通买家未命中分类和主要题材时的最终报价比例（%）。");
        internal static int TipPercent => Balance.Int("buyers.match.finalPricePercent", 115, 100, 500, "黑超梦买家命中额外词条时的最终报价比例（%）。");
        internal static int ThemePercent => Balance.Int("buyers.ordinary.themePricePercent", 115, 100, 500, "普通买家命中分类或主要题材时的最终报价比例（%）。");
        internal static int ThemeExtraPercent => Balance.Int("buyers.ordinary.themeExtraPricePercent", 130, 100, 500, "普通买家命中分类或主要题材，且命中额外词条的最终报价比例（%）。");

        internal static int ExplicitAdPercent => Balance.Int("advertising.explicit.pricePercent", 75, 0, 100, "明广超梦的折后售价比例（%，75 表示降价 25%）。");
        internal static int CommissionPercent => Balance.Int("advertising.commissionPercent", 30, 0, 100, "广告成交提成占售价的比例（%）；仅影响新成交。");
        internal static int HiddenComplaintPercent => Balance.Int("advertising.hidden.complaintChancePercent", 8, 0, 100, "暗广成交后触发投诉的概率（%）。");
        internal static int ComplaintReputation => Balance.Int("advertising.complaint.reputationLoss", 3, 0, 100, "暗广投诉扣除购买者势力的声望点数。");

        private static readonly IReadOnlyDictionary<string, Func<int>> ExtraValues = new Dictionary<string, Func<int>>(StringComparer.Ordinal)
        {
            ["single-pov"] = () => Balance.Int("tape.traitValue.single-pov", 100, -10000, 10000, "词条「单人视角」的估值调整（信用点，负数表示减值）。"),
            ["dual-pov"] = () => Balance.Int("tape.traitValue.dual-pov", 200, -10000, 10000, "词条「双人视角」的估值调整（信用点，负数表示减值）。"),
            ["heavy-gore"] = () => Balance.Int("tape.traitValue.heavy-gore", 300, -10000, 10000, "词条「重度血腥」的估值调整（信用点，负数表示减值）。"),
            ["celebrity-recording"] = () => Balance.Int("tape.traitValue.celebrity-recording", 200, -10000, 10000, "词条「名人实录」的估值调整（信用点，负数表示减值）。"),
            ["high-picture-quality"] = () => Balance.Int("tape.traitValue.high-picture-quality", 150, -10000, 10000, "词条「高画质」的估值调整（信用点，负数表示减值）。"),
            ["clear-audio"] = () => Balance.Int("tape.traitValue.clear-audio", 150, -10000, 10000, "词条「清晰音频」的估值调整（信用点，负数表示减值）。"),
            ["well-known"] = () => Balance.Int("tape.traitValue.well-known", 100, -10000, 10000, "词条「知名」的估值调整（信用点，负数表示减值）。"),
            ["olfactory-data"] = () => Balance.Int("tape.traitValue.olfactory-data", 350, -10000, 10000, "词条「嗅觉信息」的估值调整（信用点，负数表示减值）。"),
            ["low-picture-quality"] = () => Balance.Int("tape.traitValue.low-picture-quality", -100, -10000, 10000, "词条「低画质」的估值调整（信用点，负数表示减值）。"),
            ["noise"] = () => Balance.Int("tape.traitValue.noise", -100, -10000, 10000, "词条「噪音」的估值调整（信用点，负数表示减值）。"),
            ["rough-cut"] = () => Balance.Int("tape.traitValue.rough-cut", -150, -10000, 10000, "词条「粗糙剪辑」的估值调整（信用点，负数表示减值）。"),
            ["poor-quality"] = () => Balance.Int("tape.traitValue.poor-quality", -200, -10000, 10000, "词条「劣质」的估值调整（信用点，负数表示减值）。"),
            ["luxury-item"] = () => Balance.Int("tape.traitValue.luxury-item", 0, -10000, 10000, "词条「奢侈品」的估值调整（信用点，负数表示减值）。"),
        };

        internal static bool HasLuxuryType(Tape? tape)
        {
            if (tape?.Role != TapeRole.Finished) return false;
            foreach (var trait in tape.Content.ExtraContent)
                if (trait == LuxuryTrait) return true;
            return false;
        }

        internal static bool IsKnownTrait(string id) => ExtraValues.ContainsKey(id) || ExpandedTraits.IsExtra(id);

        // The tooltip uses the same inputs and contribution functions as the price calculation.
        internal static bool IsCopy(Tape tape) => tape.Role == TapeRole.Finished && tape.Source != Guid.Empty;
        internal static int CopyPercent => Balance.Int("tape.copy_price_percent", 80, 1, 100, "复制品估值占原盘的百分比。");

        internal static int PrimaryContribution(Tape tape) =>
            tape.Content.RecordedPrimaryBase ?? TrialTuning.BaseValue(tape);

        internal static int TraitContribution(RecordingContent content, string id, HashSet<string> seen) =>
            content.RecordedPrimaryBase.HasValue ? TraitContribution(id, seen, content.IsMosaicked) : 0;

        private static int TraitContribution(string id, HashSet<string> seen, bool mosaicked) =>
            !seen.Add(id) || (mosaicked && id == "heavy-gore") ? 0 : TraitValue(id);

        private static int RecordingValue(int primary, IEnumerable<string> extras, IEnumerable<string> faults, bool mosaicked)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in extras) primary += TraitContribution(id, seen, mosaicked);
            foreach (var id in faults) primary += TraitContribution(id, seen, mosaicked);
            return primary;
        }

        // PrimaryDefinition.CreateRaw adds noise. Rough cutting retains it and all rolled extras.
        private static readonly string[] NewRecordingFaults = { RecordingContent.Noise };
        internal static int CommissionValue(int primary, IEnumerable<string> extras) =>
            Math.Max(MinimumPrice, RecordingValue(primary, extras, NewRecordingFaults, false));

        internal static int TraitValue(string id) =>
            ExtraValues.TryGetValue(id, out var value) ? value() : ExpandedTraits.ExtraValue(id);

        internal static int EditContribution(RecordingContent content, EditKind edit)
        {
            if (!content.HasEdit(edit) || (!content.RecordedPrimaryBase.HasValue && edit != EditKind.BiancaStyle && !ExpandedTraits.IsEdit(edit))) return 0;
            return EditValue(edit);
        }

        internal static int EditValue(EditKind edit) => edit switch
            {
                EditKind.Denoise => Balance.Int("tape.editValue.Denoise", 100, -10000, 10000, "剪辑词条「降噪」的估值调整（信用点）。"),
                EditKind.Stabilization => Balance.Int("tape.editValue.Stabilization", 100, -10000, 10000, "剪辑词条「稳像」的估值调整（信用点）。"),
                EditKind.Dolby => Balance.Int("tape.editValue.Dolby", 200, -10000, 10000, "剪辑词条「杜比音频」的估值调整（信用点）。"),
                EditKind.PremiumEdit => Balance.Int("tape.editValue.PremiumEdit", 200, -10000, 10000, "剪辑词条「优质剪辑」的估值调整（信用点）。"),
                EditKind.BiancaStyle => Balance.Int("tape.editValue.BiancaStyle", 300, -10000, 10000, "剪辑词条「比安卡风格」的估值调整（信用点）。"),
                _ => ExpandedTraits.EditValue(edit)
            };

        private static int Subtotal(Tape tape)
        {
            var content = tape.Content;
            int value = PrimaryContribution(tape);
            foreach (var edit in ExpandedTraits.Edits)
                value += EditContribution(content, edit.Kind);
            if (!content.RecordedPrimaryBase.HasValue) return value + EditContribution(content, EditKind.BiancaStyle);
            value = RecordingValue(value, content.ExtraContent, content.Faults, content.IsMosaicked);
            value += EditContribution(content, EditKind.Denoise) + EditContribution(content, EditKind.Stabilization) +
                EditContribution(content, EditKind.Dolby) + EditContribution(content, EditKind.PremiumEdit) +
                EditContribution(content, EditKind.BiancaStyle);
            return value;
        }

        internal static int ExplicitDiscountContribution(Tape tape) => !tape.Content.HasExplicitAdvertising ? 0 :
            FinishedValue(tape) - Math.Max(MinimumPrice, Subtotal(tape));

        internal static int Baseline(Tape tape)
        {
            int value = FinishedValue(tape);
            if (tape.Role == TapeRole.Raw) return Percent(value, 50);
            return IsCopy(tape) ? Percent(value, CopyPercent) : value;
        }

        // Rebuild the value from recorded content. Item features, market changes, the rental
        // sticker and any earlier discount on the physical carrier must not feed back into it.
        internal static int CopyWorkValue(Tape tape) => FinishedValue(tape);

        internal static int CopyContribution(Tape tape)
        {
            if (!IsCopy(tape)) return 0;
            int full = FinishedValue(tape);
            return Percent(full, CopyPercent) - full;
        }

        private static int FinishedValue(Tape tape)
        {
            if (tape.Content.Release == CinemaRelease.Gold) return CinemaRelease.GoldPrice;
            int value = Subtotal(tape);
            if (tape.Content.HasExplicitAdvertising) return Math.Max(MinimumPrice, Percent(value, ExplicitAdPercent));
            return tape.Content.RecordedPrimaryBase.HasValue ? Math.Max(MinimumPrice, value) : value;
        }
        internal static bool MayBuy(Tape? tape, bool blackBuyer, bool nativeContraband)
        {
            if (tape?.Role != TapeRole.Finished) return false;
            if (tape.Content.IsMosaicked) return !tape.Content.IsEffectivelyContraband && !nativeContraband;
            if (blackBuyer) return tape.Content.IsBlack;
            return !tape.Content.IsBlack && !tape.Content.IsEffectivelyContraband && !nativeContraband;
        }

        internal static bool ExemptFalseRentalLabel(Tape tape, bool tourist) =>
            tourist && tape.Role == TapeRole.Finished && tape.Content.IsBlack;

        internal static bool MayVisitForBlackTape(Tape? tape) =>
            tape?.Role == TapeRole.Finished && tape.Content.IsBlack;

        internal static int VisitingBlackBudget(int nativeBudget, int highestDisplayed) =>
            Math.Max(0, Math.Min(int.MaxValue / 16, Math.Max(nativeBudget, highestDisplayed)));

        internal static bool MatchesTheme(Tape? tape, IReadOnlyList<string> requestedThemes) =>
            tape?.Role == TapeRole.Finished && requestedThemes.Contains(tape.Content.PrimaryTheme);

        internal static int BuyerDelta(Tape? tape, bool blackBuyer, IReadOnlyList<string> requestedThemes, string requestedExtra)
        {
            if (tape?.Role != TapeRole.Finished || tape.Content.Release == CinemaRelease.Gold) return 0;
            bool extra = requestedExtra.Length != 0 && tape.Content.ExtraContent.Contains(requestedExtra);
            if (blackBuyer) return extra ? TipPercent - 100 : 0;
            if (requestedThemes.Count == 0) return 0;
            if (!MatchesTheme(tape, requestedThemes)) return OffThemePercent - 100;
            return (extra ? ThemeExtraPercent : ThemePercent) - 100;
        }

        // A premium must not turn an affordable purchase into a refusal. Never cut
        // the underlying price of a disc that already exceeds the client's budget.
        internal static int AffordablePremium(int delta, int budget, Func<int, long> quote)
        {
            if (delta <= 0 || quote(delta) <= budget) return delta;
            int low = 0, high = delta;
            while (high - low > 1)
            {
                int mid = low + (high - low) / 2;
                if (quote(mid) <= budget) low = mid;
                else high = mid;
            }
            return low;
        }

        internal static int Percent(int value, int rate) => checked((int)Math.Round((decimal)Math.Max(0L, value) * rate / 100m, MidpointRounding.ToEven));
        internal static int BlackBudget(int costliestHighTheme, int fullNativeHighMarkup) =>
            (int)Math.Min(int.MaxValue / 4, (((long)Math.Max(0, costliestHighTheme) + Math.Max(0, fullNativeHighMarkup)) *
                Balance.Int("buyers.black.minimumBudgetPercent", 150, 0, 1000, "黑市买家最低预算占最贵高级违禁超梦（含加价）价值的比例（%）。") + 50) / 100);
        internal static bool MayComplain(int roll) => roll >= 0 && roll < HiddenComplaintPercent;
        internal static ComplaintRoute ComplaintChoice(bool hidden, int roll, int noticeRoll, int noticePercent) =>
            !hidden || !MayComplain(roll) || noticeRoll < 0 || noticeRoll > 99 || noticePercent < 0 || noticePercent > 100
                ? ComplaintRoute.None : noticeRoll < noticePercent ? ComplaintRoute.Notice : ComplaintRoute.ReturnVisit;

        internal static bool Due(int now, int scheduled) => scheduled > 0 && now >= scheduled;
        internal static bool FirstAdvertisingOpen(int today, int lastOpen) => today >= 0 && today > lastOpen;
        internal static bool MayPostAdvertisingCredit(int today, int due, bool paid, bool needsReview) =>
            Due(today, due) && !paid && !needsReview;
        internal static bool CreditFits(int currentCash, int credit) =>
            credit >= 0 && (long)currentCash + credit <= int.MaxValue;
        internal static bool CreditAcknowledged(int before, int after, int credit) =>
            credit >= 0 && (long)after - before == credit;
        internal static bool NeedCommissionNote(bool paid, bool noted, int sold) =>
            paid && !noted && Percent(sold, CommissionPercent) > 0;
        internal static bool CanRetireReceipt(bool paid, bool commissionNoted, int sold, ComplaintRoute route, bool resolved) =>
            paid && !NeedCommissionNote(paid, commissionNoted, sold) && (route == ComplaintRoute.None || resolved);
    }
}
