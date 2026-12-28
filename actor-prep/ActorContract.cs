using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;

namespace BraindanceExpansion
{
    internal enum ActorTier { Upper, Dark }
    internal enum ActorContractState { AwaitingChoice, AwaitingDelivery, Declined, Delivered }
    internal enum ActorNightStatus { Locked, Ready, CoolingDown, Pending, Unavailable }

    internal readonly struct ActorNightAvailability
    {
        internal ActorNightStatus Status { get; }
        internal int RemainingDays { get; }
        internal bool Visible => Status != ActorNightStatus.Locked;
        internal bool IsReady => Status == ActorNightStatus.Ready;
        internal bool DisabledWithoutCountdown => Status == ActorNightStatus.Pending || Status == ActorNightStatus.Unavailable;

        private ActorNightAvailability(ActorNightStatus status, int remainingDays = 0)
        { Status = status; RemainingDays = remainingDays; }

        internal static ActorNightAvailability For(ActorTier tier, bool unlocked, bool validRoster,
            bool unreadableContract, ActorContractState? existing, int today, int lastPaid)
        {
            if (!unlocked) return new ActorNightAvailability(ActorNightStatus.Locked);
            if (!validRoster || unreadableContract || today < 0)
                return new ActorNightAvailability(ActorNightStatus.Unavailable);
            int remaining = EditorServiceRules.CooldownRemaining(today, lastPaid, ActorContract.BookingInterval(tier));
            if (remaining > 0) return new ActorNightAvailability(ActorNightStatus.CoolingDown, remaining);
            if (existing == ActorContractState.AwaitingChoice || existing == ActorContractState.AwaitingDelivery)
                return new ActorNightAvailability(ActorNightStatus.Pending);
            return new ActorNightAvailability(ActorNightStatus.Ready);
        }
    }

    internal static class ActorPortrait
    {
        internal const int LegacyVariant = -1;
        internal const int SisterVariant = 5; // Keep the historical slot valid in v2 contracts.

        internal static int ForDisplay(ActorTier tier, int variant, Guid id)
        {
            if (tier != ActorTier.Upper || variant != SisterVariant) return variant;
            return PickForBooking(tier, _ => true, n => (int)((uint)id.GetHashCode() % n));
        }
        internal static int VariantCount(ActorTier tier) => tier == ActorTier.Dark ? 10 : 9;
        internal const int RetiredEditorVariant = 3; // Slot used by the separate retired editor asset.
        internal const string NativeUpper = "femaleUpper1";
        internal const string NativeDark = "maleBM3";

        // Original aliases remain the presentation for v1 contracts and missing assets.
        internal static string ForTier(ActorTier tier, int variant = LegacyVariant) =>
            variant >= 0 && IsValid(tier, variant)
                ? "braindance_expansion.actor." + PoolName(tier) + "." + DisplayIndex(variant)
                : tier == ActorTier.Dark ? NativeDark : NativeUpper;

        internal static string AssetKey(ActorTier tier, int variant) => "bd-" + PoolName(tier) + "-actor-" + DisplayIndex(variant);

        private static string PoolName(ActorTier tier) => tier == ActorTier.Dark ? "dark" : "upper";

        private static string DisplayIndex(int variant) => (variant + 1).ToString(CultureInfo.InvariantCulture);

        internal static bool IsValid(ActorTier tier, int variant) =>
            (tier == ActorTier.Upper || tier == ActorTier.Dark) &&
            (variant == LegacyVariant || variant >= 0 && variant < VariantCount(tier));

        internal static bool IsBookable(ActorTier tier, int variant) =>
            variant >= 0 && IsValid(tier, variant) && (tier != ActorTier.Upper || variant != SisterVariant);

        internal static int PickForBooking(ActorTier tier, Func<int,bool> available, Func<int,int> draw,
            int previous = LegacyVariant, int recent = LegacyVariant)
        {
            var pool = new List<int>(VariantCount(tier));
            for (int i = 0; i < VariantCount(tier); i++)
                if (IsBookable(tier, i) && available(i)) pool.Add(i);
            if (pool.Count == 0) return LegacyVariant;
            // The saved contract takes priority if only two portraits survived asset loading.
            if (pool.Count > 1) pool.Remove(previous);
            if (pool.Count > 1) pool.Remove(recent);
            int choice = draw(pool.Count);
            return choice >= 0 && choice < pool.Count ? pool[choice] : LegacyVariant;
        }
    }

    internal sealed class ActorOption
    {
        internal string Theme { get; }
        internal int RolledBase { get; }
        internal int QuoteFor(IReadOnlyList<string> extras) => QuoteFor(extras, null);

        // Cleaning the delivered upper master is a perk: use the same noisy basis
        // as any original contract when calculating the actor's fee.
        internal int QuoteFor(IReadOnlyList<string> extras, int? bookedPercent) =>
            ConfirmedThemeRules.ActorQuoteAtPercent(TapeMarketRules.CommissionValue(RolledBase, extras),
                bookedPercent ?? ConfirmedThemeRules.StandardActorQuotePercent);
        internal ActorOption(string theme, int rolledBase) { Theme = theme; RolledBase = rolledBase; }
    }

    internal sealed class ActorContract
    {
        internal Guid Id { get; }
        internal ActorTier Tier { get; }
        internal int PortraitVariant { get; }
        internal string PortraitKey => ActorPortrait.ForTier(Tier, ActorPortrait.ForDisplay(Tier, PortraitVariant, Id));
        internal int Due { get; }
        internal ActorContractState State { get; }
        internal IReadOnlyList<ActorOption> Options { get; }
        internal int SelectedIndex { get; }
        internal bool Sponsored { get; }
        private int? UpperQuotePercent { get; }
        internal bool CleanMaster => UpperQuotePercent.HasValue;
        internal int Quote(int index, IReadOnlyList<string> extras) =>
            Sponsored ? 0 : Options[index].QuoteFor(extras, UpperQuotePercent);
        internal IReadOnlyList<string> ExtraIds { get; }
        internal ActorOption? Selected => SelectedIndex < 0 ? null : Options[SelectedIndex];

        private ActorContract(Guid id, ActorTier tier, int due, ActorContractState state,
            IReadOnlyList<ActorOption> options, int selected, IReadOnlyList<string> extras, int portraitVariant,
            bool sponsored, int? upperQuotePercent)
        {
            Id = id; Tier = tier; Due = due; State = state; Options = options;
            SelectedIndex = selected; ExtraIds = extras; PortraitVariant = portraitVariant;
            Sponsored = sponsored;
            UpperQuotePercent = upperQuotePercent;
        }

        internal static int EntryCost(ActorTier tier) => tier == ActorTier.Upper ?
            EditorServiceRules.UpperIntroduction : EditorServiceRules.DarkIntroduction;

        internal static int BookingCost(ActorTier tier) => tier == ActorTier.Upper ?
            EditorServiceRules.UpperBooking : EditorServiceRules.DarkBooking;

        internal static int BookingInterval(ActorTier tier) => tier == ActorTier.Upper ?
            EditorServiceRules.UpperInterval : EditorServiceRules.DarkInterval;

        internal static bool MayUnlock(ActorTier tier, bool apprenticeUnlocked, bool upperUnlocked, bool tierUnlocked) =>
            apprenticeUnlocked && !tierUnlocked && (tier == ActorTier.Upper || upperUnlocked);

        internal static ActorContract? Start(Guid id, ActorTier tier, int day, int lastPaidDay, int cash,
            bool unlocked, bool confirmedPayment, bool existing, IReadOnlyList<ActorOption> offered,
            int portraitVariant = ActorPortrait.LegacyVariant, bool sponsored = false) =>
            StartWithTerms(id, tier, day, lastPaidDay, cash, unlocked, confirmedPayment, existing, offered,
                portraitVariant, sponsored, null);

        internal static ActorContract? StartNew(Guid id, ActorTier tier, int day, int lastPaidDay, int cash,
            bool unlocked, bool confirmedPayment, bool existing, IReadOnlyList<ActorOption> offered,
            int portraitVariant = ActorPortrait.LegacyVariant, bool sponsored = false) =>
            StartWithTerms(id, tier, day, lastPaidDay, cash, unlocked, confirmedPayment, existing, offered,
                portraitVariant, sponsored, tier == ActorTier.Upper ? ConfirmedThemeRules.UpperActorQuotePercent : (int?)null);

        private static ActorContract? StartWithTerms(Guid id, ActorTier tier, int day, int lastPaidDay, int cash,
            bool unlocked, bool confirmedPayment, bool existing, IReadOnlyList<ActorOption> offered,
            int portraitVariant, bool sponsored, int? upperQuotePercent) =>
            id != Guid.Empty && ActorPortrait.IsValid(tier, portraitVariant) && unlocked && confirmedPayment &&
            (sponsored || EditorServiceRules.CanPay(cash, BookingCost(tier))) &&
            EditorServiceRules.CanSchedule(day, lastPaidDay, BookingInterval(tier), existing) &&
            offered.Count == 3 && offered.Select(option => option.Theme).Distinct(StringComparer.Ordinal).Count() == 3 &&
            offered.All(option => option.RolledBase >= 100)
                ? new ActorContract(id, tier, checked(day + (sponsored ? 1 : Balance.Int("actors.visit_delay_days", 1, 1, 365, "夜间预约演员后等待上门的游戏天数"))), ActorContractState.AwaitingChoice,
                    Array.AsReadOnly(offered.ToArray()), -1, Array.Empty<string>(), portraitVariant, sponsored, upperQuotePercent) : null;

        // Rebuilding a dialogue or reloading an unpaid contract must yield the same offer.
        internal string[] PlanExtras(int index, bool blackTheme)
        {
            var random = new System.Random(unchecked(Id.GetHashCode() * 397 ^ index));
            bool dark = Tier == ActorTier.Dark;
            int count = dark ? Balance.Int("actors.dark_extra_count", 2, 2, 4, "暗网演员母带的额外词条数量。")
                             : Balance.Int("actors.upper_extra_count", 3, 3, 4, "上层区演员母带的额外词条数量。");
            return SupplyBalance.RollActorExtras(dark, blackTheme, count, random.Next);
        }

        internal ActorContract? Choose(int index, int day, int cash, bool paymentConfirmed, IReadOnlyList<string> extra) =>
            State == ActorContractState.AwaitingChoice && day >= Due && index >= 0 && index < Options.Count &&
            paymentConfirmed && (Sponsored || EditorServiceRules.CanPay(cash, Quote(index, extra))) &&
            extra.Count == extra.Distinct(StringComparer.Ordinal).Count()
                ? new ActorContract(Id, Tier, checked(day + (Sponsored ? 0 : Balance.Int("actors.delivery_delay_days", 1, 1, 365, "演员片酬支付后等待母带交付的游戏天数"))), ActorContractState.AwaitingDelivery,
                    Options, index, Array.AsReadOnly(extra.ToArray()), PortraitVariant, Sponsored, UpperQuotePercent) : null;

        internal ActorContract? Decline(int day) => State == ActorContractState.AwaitingChoice && day >= Due
            ? new ActorContract(Id, Tier, Due, ActorContractState.Declined, Options, -1, Array.Empty<string>(), PortraitVariant, Sponsored, UpperQuotePercent) : null;

        internal Tape? BuildDelivery(int day, PrimaryDefinition theme, int complexity, bool special)
        {
            if (State != ActorContractState.AwaitingDelivery || day < Due || Selected?.Theme != theme.Id)
                return null;
            string extras = string.Join(",", ExtraIds);
            return CleanMaster
                ? theme.CreateCleanActorRaw(Id, complexity, Selected.RolledBase, extras, special)
                : theme.CreateRaw(Id, complexity, Selected.RolledBase, extras, special, previouslyRecorded: true);
        }

        internal string Encode()
        {
            string body = string.Join("|", CleanMaster ? "4" : Sponsored ? "3" : PortraitVariant == ActorPortrait.LegacyVariant ? "1" : "2",
                Id.ToString("N"), Number((int)Tier), Number(Due), Number((int)State), Number(SelectedIndex),
                string.Join(",", Options.Select(o => o.Theme + ":" + Number(o.RolledBase))), string.Join(",", ExtraIds));
            if (UpperQuotePercent is int percent)
                return body + "|" + Number(PortraitVariant) + "|" + (Sponsored ? "1" : "0") + "|" + Number(percent);
            return !Sponsored && PortraitVariant == ActorPortrait.LegacyVariant ? body : body + "|" + Number(PortraitVariant);
        }

        internal static ActorContract? Read(string? value, Func<string, PrimaryDefinition?> lookup)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 1500) return null;
            string[] cut = value.Split('|');
            bool upperTerms = cut.Length == 11 && cut[0] == "4";
            bool sponsored = upperTerms ? cut[9] == "1" : cut.Length == 9 && cut[0] == "3";
            bool hasPortrait = upperTerms || cut.Length == 9 && (cut[0] == "2" || sponsored);
            bool legacy = cut.Length == 8 && cut[0] == "1";
            if ((!hasPortrait && !legacy) || !Guid.TryParseExact(cut[1], "N", out var id) || id == Guid.Empty ||
                !Parse(cut[2], out var tier) || tier < 0 || tier > (int)ActorTier.Dark ||
                !Parse(cut[3], out var due) || due < 0 ||
                !Parse(cut[4], out var state) || state < 0 || state > (int)ActorContractState.Delivered ||
                !Parse(cut[5], out var selected) || selected < -1 || selected > 2) return null;
            int portrait = ActorPortrait.LegacyVariant;
            if (hasPortrait && (!Parse(cut[8], out portrait) ||
                (!upperTerms && !sponsored && portrait == ActorPortrait.LegacyVariant) ||
                !ActorPortrait.IsValid((ActorTier)tier, portrait))) return null;
            int? upperQuotePercent = null;
            if (upperTerms)
            {
                if (tier != (int)ActorTier.Upper || (cut[9] != "0" && !sponsored) ||
                    !Parse(cut[10], out int percent) || percent < 1 || percent > 1000) return null;
                upperQuotePercent = percent;
            }
            bool hasSelection = state == (int)ActorContractState.AwaitingDelivery || state == (int)ActorContractState.Delivered;
            if (hasSelection != (selected >= 0)) return null;
            var options = cut[6].Split(',');
            if (options.Length != 3) return null;
            var rows = new ActorOption[options.Length];
            var distinct = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rows.Length; i++)
            {
                var pair = options[i].Split(':');
                if (pair.Length != 2 || !distinct.Add(pair[0]) || !Parse(pair[1], out var price)) return null;
                var primary = lookup(pair[0]);
                if (primary == null || (price < 100 || price > 1000000)) return null;
                rows[i] = new ActorOption(pair[0], price);
            }
            string[] extra = cut[7].Length == 0 ? Array.Empty<string>() : cut[7].Split(',');
            if ((!hasSelection && extra.Length > 0) || extra.Length > 12 ||
                extra.Distinct(StringComparer.Ordinal).Count() != extra.Length ||
                extra.Any(e => e.Length == 0 || e.Length > 48 || e.Any(ch => !(ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9' || ch == '-'))))
                return null;
            return new ActorContract(id, (ActorTier)tier, due, (ActorContractState)state,
                Array.AsReadOnly(rows), selected, Array.AsReadOnly(extra), portrait, sponsored, upperQuotePercent);
        }

        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
        private static bool Parse(string input, out int value) =>
            int.TryParse(input, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

        internal ActorContract MarkDelivered(bool actualPlacement) =>
            State == ActorContractState.AwaitingDelivery && actualPlacement
                ? new ActorContract(Id, Tier, Due, ActorContractState.Delivered, Options, SelectedIndex, ExtraIds, PortraitVariant, Sponsored, UpperQuotePercent)
                : this;
    }
}
