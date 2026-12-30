using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal enum MarketBraindanceKind { Lower, Upper, Club, Black }

    internal static class BraindanceMarketRequests
    {
        private const string Prefix = "braindance_expansion.market_request.v1.";
        // A removed mod must never let stock CanThisItemFillRequest match a real item.
        private const string DisabledNativeItem = "braindance_expansion.market_request.not_an_item";
        internal const string ShellSubject = "shell-showcase";
        private const string LastAttemptKey = "market_request_roll_day_v1";
        private static ModLog? log;
        private static bool enabled;
        private static bool committing;
        private delegate void DeliveryCheck(StoreRequest request, GameItem item);
        private static DeliveryCheck? checkDelivered;

        internal static void Enable(ModLog? logger)
        {
            log = logger;
            var check = AccessTools.Method(typeof(StoreRequest), "CheckDeliveredItem", new[] { typeof(GameItem) });
            checkDelivered = check == null ? null : AccessTools.MethodDelegate<DeliveryCheck>(check);
            enabled = checkDelivered != null;
            if (!enabled) log?.Warning("Braindance marketplace requests disabled: native delivery checks are unavailable.");
            ModHook.OnGameLoadedInit += BraindanceMarketSelection.Close;
            ModHook.OnGoingSleepEarly += BraindanceMarketSelection.Close;
            ModHook.OnNewGameStarted += Reset;
        }

        private static void Reset(string _) => BraindanceMarketSelection.Close();

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnGameLoadedInit -= BraindanceMarketSelection.Close;
            ModHook.OnGoingSleepEarly -= BraindanceMarketSelection.Close;
            ModHook.OnNewGameStarted -= Reset;
            BraindanceMarketSelection.Close();
            checkDelivered = null;
            log = null;
        }

        // Only the black market uses a closed set of category IDs. Other
        // kinds refer to the currently loaded theme and shell catalogs.
        private static readonly Dictionary<string, string> BlackRequests = ThemeClassification.Categories
            .ToDictionary(category => Prefix + "black." + category, StringComparer.Ordinal);

        internal static bool IsCustom(StoreRequest? request) =>
            request?.id?.StartsWith(Prefix, StringComparison.Ordinal) == true;

        internal static string Key(MarketBraindanceKind kind) => kind.ToString().ToLowerInvariant();

        internal static bool TryRead(StoreRequest request, out MarketBraindanceKind kind, out string subject)
        {
            kind = default;
            subject = "";
            if (request?.id == null || request.requiredItem != DisabledNativeItem) return false;
            string id = request.id;
            if (BlackRequests.TryGetValue(id, out var category))
            {
                kind = MarketBraindanceKind.Black;
                subject = category;
                return true;
            }

            if (!IsCustom(request)) return false;
            var parts = id.Substring(Prefix.Length).Split('.');
            if (parts.Length != 2 || parts[1].Length == 0 || parts[1].Length > 64) return false;
            switch (parts[0])
            {
                case "lower": kind = MarketBraindanceKind.Lower; break;
                case "upper": kind = MarketBraindanceKind.Upper; break;
                case "club": kind = MarketBraindanceKind.Club; break;
                default: return false;
            }
            subject = parts[1];
            if (kind == MarketBraindanceKind.Club)
                return subject == ShellSubject || ShellCatalog.MarketEntry(subject) != null || ThemeClassification.IsKnown(subject);
            return ConfirmedThemeCatalog.Find(subject) != null;
        }

        internal static string Faction(MarketBraindanceKind kind) => kind switch
        {
            MarketBraindanceKind.Upper => "FACTION_UPPER_LEVEL",
            MarketBraindanceKind.Black => "FACTION_BLACK_MARKET",
            _ => "FACTION_LOWER_LEVEL"
        };

        internal static (int Count, int Days, int Minimum, int Maximum, int Reputation, int Chance) Defaults(
            MarketBraindanceKind kind) => kind switch
        {
            MarketBraindanceKind.Lower => (2, 7, 450, 700, 2, 4),
            MarketBraindanceKind.Upper => (1, 7, 900, 1500, 3, 8),
            MarketBraindanceKind.Club => (3, 9, 1200, 1800, 3, 4),
            _ => (1, 7, 1500, 2500, 4, 4)
        };

        private static int Setting(MarketBraindanceKind kind, string key, int value, int min, int max) =>
            Balance.Int("market_requests." + Key(kind) + "." + key, value, min, max, "Braindance market request tuning.");

        private static int LowerMaximumBase => Balance.Int("market_requests.lower.max_theme_base", 300, 100, 1000000, "Maximum minimum base value for lower market topics.");
        internal static int MinimumExtras => Balance.Int("market_requests.upper.minimum_extras", 2, 0, 16, "Minimum distinct extra traits.");
        internal static int BlackGrade => Balance.Int("market_requests.black.minimum_contraband_level", 3, 1, 3, "Minimum effective contraband grade.");

        internal static int Chance(MarketBraindanceKind kind, int reputation)
        {
            int chance = Setting(kind, "chance_percent", Defaults(kind).Chance, 0, 100);
            return reputation < -25 ? chance / 2 : reputation >= 25 ? Math.Min(100, chance * 3 / 2) : chance;
        }

        private static bool Unlocked(MarketBraindanceKind kind)
        {
#if BRAINDANCE_ACTORS
            if (kind == MarketBraindanceKind.Upper) return ActorAppointments.UpperUnlocked;
            if (kind == MarketBraindanceKind.Black) return ActorAppointments.DarkUnlocked;
            return true;
#else
            return kind != MarketBraindanceKind.Upper && kind != MarketBraindanceKind.Black;
#endif
        }

        internal static string[] SubjectPool(MarketBraindanceKind kind)
        {
            var themes = kind switch
            {
                MarketBraindanceKind.Lower => ConfirmedThemeCatalog.Ordinary()
                    .Where(t => t.SampleBase(0) <= LowerMaximumBase).ToArray(),
                MarketBraindanceKind.Upper => ConfirmedThemeCatalog.UpperExclusive(),
                MarketBraindanceKind.Black => ConfirmedThemeCatalog.Black().Where(t => t.OriginalContrabandLevel >= BlackGrade).ToArray(),
                _ => ConfirmedThemeCatalog.Ordinary()
            };
            return kind == MarketBraindanceKind.Upper || kind == MarketBraindanceKind.Lower ? themes.Select(t => t.Id).ToArray() :
                themes.SelectMany(t => ThemeClassification.ForTheme(t.Id)).Distinct(StringComparer.Ordinal).ToArray();
        }

        internal static StoreRequest Create(MarketBraindanceKind kind, string subject, Func<int, int, int> roll)
        {
            var d = Defaults(kind);
            int min = Setting(kind, "reward_min", d.Minimum, 1, 1000000);
            int max = Math.Max(min, Setting(kind, "reward_max", d.Maximum, 1, 1000000));
            var request = new StoreRequest
            {
                id = Prefix + Key(kind) + "." + subject,
                requiredItem = DisabledNativeItem,
                useCustomItemName = true,
                factionId = Faction(kind),
                requiredItemCount = Setting(kind, "quantity", d.Count, 1, 12),
                duration = Setting(kind, "days", d.Days, 1, 365),
                creditReward = Math.Max(min, Math.Min(max, roll(min, max + 1))),
                reputationReward = Setting(kind, "reputation", d.Reputation, 0, 100)
            };
            Translate(request, kind, subject);
            return request;
        }

        private static void Translate(StoreRequest request, MarketBraindanceKind kind, string subject)
        {
            var reward=kind==MarketBraindanceKind.Club?ShellCatalog.MarketEntry(subject):null;
            if(reward!=null){TranslateShellOrder(request,reward);return;}
            if(kind==MarketBraindanceKind.Club && subject==ShellSubject){TranslateShellOrder(request,null);return;}
            string root = "market_request_" + Key(kind);
            string label = kind == MarketBraindanceKind.Upper || kind == MarketBraindanceKind.Lower ? ExpansionMod.L("primary_theme_" + subject) :
                ThemeClassification.Label(subject);
            request.title = ExpansionMod.L(root + "_title");
            request.requesterName = ExpansionMod.L(root + "_requester");
            request.description = ExpansionMod.L(root + "_desc", label, request.requiredItemCount, MinimumExtras, BlackGrade);
            request.requestedItem = ExpansionMod.L(root + "_item", label, MinimumExtras, BlackGrade);
        }

        // Each cosmetic unlock asks for content and an independently obtainable
        // editing chip. No cosmetic prerequisite or printer ownership is needed.
        internal static (string Theme,EditKind Edit) ShellSampleFor(string rewardId)=>rewardId switch
        {
            "compact" => ("racing",EditKind.Replay),
            "tide" => ("diving",EditKind.Stabilization),
            "cyan" => ("barefoot-snow",EditKind.ColorCorrection),
            "crimson" => ("romance",EditKind.EmotionAmplification),
            "pulse" => ("arena-headliner",EditKind.OriginalScore),
            "ripple" => ("space-exploration",EditKind.DirectionalAudio),
            ShellSubject => ("vacation",EditKind.ColorCorrection),
            _ => ("",EditKind.None)
        };
        internal static bool MatchesShellOrder(string subject,Tape? tape,bool nativeContraband)
        {
            if(!ShellArt.Supports(tape)||tape!.Content.IsRental||tape.Content.HasSpecialTag||
                tape.IsSurplusValueOriginal||tape.Content.IsBlack||tape.Content.IsEffectivelyContraband||nativeContraband)return false;
            var reward=ShellCatalog.MarketEntry(subject);
            var sample=ShellSampleFor(subject==ShellSubject?ShellSubject:reward?.Id??"");
            return sample.Edit!=EditKind.None&&tape.Content.PrimaryTheme==sample.Theme&&tape.Content.HasEdit(sample.Edit);
        }
        private static void TranslateShellOrder(StoreRequest request,ShellCatalog.Entry? reward)
        {
            var sample=ShellSampleFor(reward?.Id??ShellSubject);
            string theme=ExpansionMod.L("primary_theme_"+sample.Theme);
            var product=EditorCommerceRules.Chips.FirstOrDefault(x=>x.Edit==sample.Edit);
            string edit=ExpansionMod.L(product?.TraitLabel??"edit_effect_"+sample.Edit);
            string root=reward==null?"market_request_shell":"market_shell_"+reward.Id;
            request.title=ExpansionMod.L(root+"_title");
            request.requesterName=ExpansionMod.L("market_request_shell_requester");
            request.description=ExpansionMod.L(root+"_desc",theme,request.requiredItemCount,edit);
            if(reward!=null)request.description+="\n"+ExpansionMod.L("market_shell_reward",reward.Name);
            request.requestedItem=ExpansionMod.L("market_shell_sample",theme,edit);
        }
        [HarmonyPatch(typeof(StoreRequest), nameof(StoreRequest.StartDay))]
        private static class Generate
        {
            private static void Postfix()
            {
                if (!enabled || !PlayerStore.HasInstance || !NetworkUpgrade.IsMarketplaceRequestsUnlocked()) return;
                var store = PlayerStore.Instance;
                int day = StoreStation.GetDayCounter();
                if ((!store.skipIntro && day <= 8) || day < 1 ||
                    ModHelper.GetModDataInt(ExpansionMod.Id, LastAttemptKey, -1) == day) return;

                ModHelper.SetModDataInt(ExpansionMod.Id, LastAttemptKey, day);
                var allowed = new List<MarketBraindanceKind>(4);
                foreach (MarketBraindanceKind kind in Enum.GetValues(typeof(MarketBraindanceKind)))
                {
                    if (!Unlocked(kind) || store.storeRequests.Any(r => TryRead(r, out var other, out _) && other == kind))
                        continue;
                    int reputation = kind == MarketBraindanceKind.Upper ? StoreReputation.GetULReputation() :
                        kind == MarketBraindanceKind.Black ? StoreReputation.GetBMReputation() : StoreReputation.GetLLReputation();
                    int chance = Chance(kind, reputation);
                    if (chance > 0 && RNG.Roll(chance)) allowed.Add(kind);
                }

                // At most one new braindance order on a given day; do not replace a native request.
                if (allowed.Count == 0) return;
                var chosen = allowed[UnityEngine.Random.Range(0, allowed.Count)];
                var subjects = SubjectPool(chosen);
                if(chosen==MarketBraindanceKind.Club && CashOnlyEditorService.EditorUnlocked &&
                    ShellCatalog.MarketChance > 0)
                {
                    var pool=ShellCatalog.PendingMarket();
                    if(pool.Length>0 && RNG.Roll(ShellCatalog.MarketChance))
                    {
                        StoreRequest.ActivateRequest(Create(chosen,ShellCatalog.MarketSubject(pool[UnityEngine.Random.Range(0,pool.Length)]),UnityEngine.Random.Range),false);
                        return;
                    }
                }
                if(subjects.Length>0)
                    StoreRequest.ActivateRequest(Create(chosen,subjects[UnityEngine.Random.Range(0,subjects.Length)],UnityEngine.Random.Range),false);
            }
        }

        [HarmonyPatch(typeof(StoreRequestElement), nameof(StoreRequestElement.Init))]
        private static class LocalizeRow
        {
            private static void Prefix(StoreRequest __0)
            {
                if (__0 != null && TryRead(__0, out var kind, out var subject)) Translate(__0, kind, subject);
            }
        }

        // Native CanFillRequest uses this same predicate for its quantity check, but
        // FillRequest is always intercepted: no wildcard request can reach native auto-selection.
        [HarmonyPatch(typeof(StoreRequest), nameof(StoreRequest.CanThisItemFillRequest))]
        private static class Match
        {
            private static bool Prefix(StoreRequest __instance, GameItem __0, ref bool __result)
            {
                if (!IsCustom(__instance)) return true;
                // Removal callbacks may refresh the disc or the order. Resolve
                // the requested subject against the item that is available now.
                __result = enabled && __instance.requiredItem == DisabledNativeItem &&
                    EmporiumEntry.Instance is EmporiumEntry shop && ReadRemovableTape(shop, __0) is Tape tape &&
                    TryRead(__instance, out var kind, out var subject) && MatchesOrder(__0, tape, kind, subject);
                return false;
            }
        }

        [HarmonyPatch(typeof(StoreRequest), nameof(StoreRequest.FillRequest))]
        private static class Fill
        {
            private static bool Prefix(StoreRequest __instance)
            {
                if (!IsCustom(__instance)) return true;
                if (enabled && !committing && TryRead(__instance, out _, out _))
                    BraindanceMarketSelection.Open(__instance);
                return false;
            }
        }

        internal static bool IsActive(PlayerStore store, StoreRequest request) =>
            enabled && PlayerStore.HasInstance && ReferenceEquals(store, PlayerStore.Instance) &&
            request.duration > 0 && request.requiredItemCount > 0 && request.requiredItemCount <= 12 &&
            store.storeRequests.Contains(request);

        internal static bool Matches(Tape? tape, MarketBraindanceKind kind, string subject, bool nativeContraband,
            int legacyNativeGrade = 0)
        {
            if (tape?.Role != TapeRole.Finished || tape.Content.IsRental || tape.IsSurplusValueOriginal ||
                (tape.Content.Release != null && tape.Source == Guid.Empty)) return false;
            var content = tape.Content;
            bool category = kind != MarketBraindanceKind.Upper && kind != MarketBraindanceKind.Lower && ThemeClassification.ForTheme(content.PrimaryTheme).Contains(subject);
            if (kind == MarketBraindanceKind.Black)
            {
                // Suppliers and actors set the premium flag for ordinary heavy-gore stock.
                // Keep unknown special media and story originals protected.
                if (!category || !content.IsBlack || !nativeContraband || content.IsMosaicked ||
                    (content.HasSpecialTag && !content.ExtraContent.Contains("heavy-gore"))) return false;
                int grade = content.RecordedPrimaryBase.HasValue ? content.EffectiveContrabandLevel :
                    Math.Max(content.EffectiveContrabandLevel, legacyNativeGrade);
                return grade >= BlackGrade;
            }
            if (content.HasSpecialTag || content.IsEffectivelyContraband || nativeContraband) return false;
            if (kind == MarketBraindanceKind.Lower) return content.PrimaryTheme == subject;
            return kind == MarketBraindanceKind.Upper ? tape.Source == Guid.Empty && content.PrimaryTheme == subject &&
                content.ExtraContent.Distinct(StringComparer.Ordinal).Count() >= MinimumExtras : category;
        }

        private static bool IsSaleAllowed(GameItem item) =>
            item.contentWindow == null && GeneralHelper.IsItemOwned(item) && !item.IsTag(GeneralHelper.IMPORTANT_TAG) &&
            !item.IsTag("NOT_FOR_RESALE") && !item.IsTag("ITEM_BEHIND_LOCK_TAG") && !GeneralHelper.IsItemLocked(item);

        private static Tape? ReadRemovableTape(EmporiumEntry shop, GameItem? item)
        {
            if (item == null || !ExpansionMod.IsTapeId(item.identifier) || item.unitCount != 1 || !IsSaleAllowed(item))
                return null;

            // Keep protected stock out of other providers' removal callbacks.
            // They can change ownership, locks or the disc itself before returning.
            if (!item.MayRemove() || item.MaxNumRemove() < 1 || !InSelectableStock(shop, item)) return null;
            return ExpansionMod.ReadTape(item);
        }

        internal static bool Eligible(EmporiumEntry shop, GameItem? item, MarketBraindanceKind kind, string subject) =>
            ReadRemovableTape(shop, item) is Tape tape && MatchesOrder(item!, tape, kind, subject);

        private static bool MatchesOrder(GameItem item, Tape tape, MarketBraindanceKind kind, string subject)
        {
            if (!IsSaleAllowed(item) || RentalNativeLabel.ClaimedRental(item, tape)) return false;
            bool contraband = ContrabandHelper.IsContraband(item);
            if (kind == MarketBraindanceKind.Club && (subject == ShellSubject || ShellCatalog.MarketEntry(subject) != null))
                return MatchesShellOrder(subject, tape, contraband);

            // Pre-catalog tapes did not store a grade. Consult the live native tag for those only.
            int legacyGrade = kind == MarketBraindanceKind.Black && contraband && !tape.Content.RecordedPrimaryBase.HasValue &&
                !string.IsNullOrEmpty(item.ReadTagString("CONTRABAND_LEVEL")) ? ContrabandHelper.GetContrabandLevelInInt(item) : 0;
            return Matches(tape, kind, subject, contraband, legacyGrade);
        }

        internal static bool InSelectableStock(EmporiumEntry shop, GameItem item) =>
            InSelectableInventory(shop, item.parentInventory);

        internal static bool InSelectableInventory(EmporiumEntry shop, GameInventory? inventory)
        {
            // Only sale-ready shop grids and their ordinary storage descendants.
            // Exclude locked or unpaid ancestors, shop machines, collections, hidden stock,
            // vending, trash, offsite bags, and transient cursor/swap buffers.
            for (int depth = 0; inventory != null && depth < 64; depth++)
            {
                if (inventory.IsRemoveLocked()) return false;
                if (ReferenceEquals(inventory, shop.invElement) || ReferenceEquals(inventory, shop.showcaseElement) ||
                    ReferenceEquals(inventory, shop.backInvinvElement) || ReferenceEquals(inventory, shop.backInvinvElementCounter) ||
                    ReferenceEquals(inventory, shop.frontInvinvElement)) return true;
                var parent = inventory.GetParentItem();
                if (parent == null || parent.identifier == CinemaCollectionCase.Id || parent.identifier == ShellPrinter.Id ||
                    parent.identifier == ExpansionMod.MachineId || parent.identifier == ExpansionMod.OvernightEditorId ||
                    parent.identifier == EditorServiceRules.RoughCutterId ||
                    !GeneralHelper.IsItemOwned(parent) || GeneralHelper.IsItemLocked(parent) ||
                    parent.IsTag("ITEM_BEHIND_LOCK_TAG")) return false;
                inventory = parent.parentInventory;
            }
            return false;
        }

        internal static bool Deliver(PlayerStore store, StoreRequest request, IReadOnlyList<MarketSelectionEntry> selected)
        {
            if (committing || !IsActive(store, request) || !TryRead(request, out var kind, out var subject) ||
                selected.Count != request.requiredItemCount || checkDelivered == null ||
                !(EmporiumEntry.Instance is EmporiumEntry shop)) return false;
            // An inventory callback can reuse the same request object for a
            // different order. Never detach or pay under changed terms.
            string orderId = request.id;
            int credit = request.creditReward;
            bool SameOrder() => IsActive(store, request) && request.id == orderId &&
                request.requiredItem == DisabledNativeItem && request.requiredItemCount == selected.Count &&
                request.creditReward == credit;

            var owned = shop.GetAllOwnedItems(false, true);
            var ids = new HashSet<Guid>();
            foreach (var row in selected)
                if (!ids.Add(row.Id) || !owned.Any(item => ReferenceEquals(item, row.Item)) ||
                    !row.CanSubmit(shop, kind, subject)) return false;

            if (credit <= 0 || !TapeMarketRules.CreditFits(store.GetCash(), credit))
                return false;
            // Native settlement code can fire inventory callbacks while removing the
            // first disc. Recheck every next disc immediately before its own detach.
            var origins = new Dictionary<Guid, (GameInventory Source, GridShape Shape)>();
            int index = store.storeRequests.IndexOf(request);
            committing = true;
            try
            {
                return MarketDeliveryTransaction.Run(selected,
                    row =>
                    {
                        if (!row.CanSubmit(shop, kind, subject) || !SameOrder() ||
                            !(row.Item.parentInventory is GameInventory source)) return false;
                        origins.Add(row.Id, (source, row.Item.modifiedShape));
                        return source.Expel(row.Item) && row.Item.parentInventory == null;
                    },
                    row =>
                    {
                        if (!origins.TryGetValue(row.Id, out var entry) || row.Item.parentInventory != null) return;
                        row.Item.modifiedShape = entry.Shape;
                        try { entry.Source.UncheckedAccept(row.Item); }
                        catch (Exception e) { Note("original slot", e); }
                        if (row.Item.parentInventory == null) SafeOwnedPlacement.TryPlace(shop, row.Item);
                        if (row.Item.parentInventory == null)
                            log?.Warning("Could not restore a detached braindance request item.");
                    },
                    () =>
                    {
                        // Removing the last disc can change an earlier one. This
                        // is the last reversible point for the whole selection.
                        foreach (var row in selected)
                            if (row.Item.parentInventory != null || !row.SameDisc() ||
                                !MatchesOrder(row.Item, row.Tape, kind, subject)) return false;
                        if (!SameOrder() || !store.storeRequests.Remove(request)) return false;
                        int before = store.GetCash();
                        if (!TapeMarketRules.CreditFits(before, credit))
                        {
                            store.storeRequests.Insert(Math.Min(index, store.storeRequests.Count), request);
                            return false;
                        }
                        try { store.ModCash(credit, false); }
                        catch (Exception e) { Note("reward", e); }
                        if (!TapeMarketRules.CreditAcknowledged(before, store.GetCash(), credit))
                        {
                            if (!store.storeRequests.Contains(request))
                                store.storeRequests.Insert(Math.Min(index, store.storeRequests.Count), request);
                            return false;
                        }
                        return true;
                    },
                    row =>
                    {
                        try { checkDelivered(request, row.Item); }
                        catch (Exception e) { Note("evidence", e); }
                        row.Item.Destroy();
                    },
                    () =>
                    {
                        try { StoreReputation.ModReputation(request.factionId, request.reputationReward, false); }
                        catch (Exception e) { Note("reputation", e); }
                        if(kind==MarketBraindanceKind.Club)
                        {
                            if(ShellCatalog.MarketEntry(subject) is ShellCatalog.Entry reward)ShellCatalog.CompleteMarket(reward);
                            else if(subject==ShellSubject){ShellUnlocks.MarketCompleted();ShellCatalog.CompleteLegacyMarket();}
                        }
                        EmporiumAudioPlayer.Instance?.PlayRegister();
                    },
                    e => Note("delivery", e));
            }
            finally { committing = false; }
        }

        internal static void Note(string operation, Exception error) =>
            log?.Warning("Braindance request " + operation + " callback: " + error.GetType().Name);
    }

    internal readonly struct MarketSelectionEntry
    {
        internal GameItem Item { get; }
        internal Tape Tape { get; }
        internal Guid Id => Tape.Instance;

        private readonly GameInventory? source;
        private readonly ShellAppearance appearance;
        internal MarketSelectionEntry(GameItem item, Tape tape) { Item = item; Tape = tape; source = item.parentInventory; appearance=ShellArt.Read(item); }

        // Check the selected identity after all item and inventory callbacks.
        internal bool CanSubmit(EmporiumEntry shop, MarketBraindanceKind kind, string subject) =>
            BraindanceMarketRequests.Eligible(shop, Item, kind, subject) && StillSame();

        internal bool StillSame() => source != null && ReferenceEquals(source, Item.parentInventory) && SameDisc();

        internal bool SameDisc() => ExpansionMod.ReadTape(Item) is Tape current &&
            current.Instance == Id && current.Revision == Tape.Revision && appearance.Equals(ShellArt.Read(Item)) &&
            string.Equals(current.Encode(), Tape.Encode(), StringComparison.Ordinal);
    }
}
