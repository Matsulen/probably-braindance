using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Newtonsoft.Json;

namespace BraindanceExpansion
{
    // A contract belongs to the physical tape, not to all copies of the same recording.
    // Neither rendering a receipt nor loading a saved game posts money.
    internal static class RentalLedger
    {
        private const string Key = "tape_rentals_v1";
        private const string SettlementKey = "tape_rental_settlement_v1";

        private static readonly HashSet<string> queued = new HashSet<string>();
        private static int queuedDay = -1;
        private static ModLog? log;
        private static bool enabled, busy, warned;
        private static ConditionalWeakTable<StoreClientInstance, RentalParty> parties =
            new ConditionalWeakTable<StoreClientInstance, RentalParty>();

        private sealed class RentalParty
        {
            internal string Id { get; } = Guid.NewGuid().ToString("N");
            internal int Day { get; }
            internal int Term { get; }
            internal StoreClient Buyer { get; }

            internal RentalParty(StoreClient buyer, int day, int term)
            { Buyer = buyer; Day = day; Term = term; }
        }

        private static RentalParty? PartyFor(StoreClientInstance? visit, StoreClient buyer, int day, int term)
        {
            if (visit == null || !ReferenceEquals(visit.GetClientBlueprint(), buyer)) return null;
            if (parties.TryGetValue(visit, out var party))
            {
                if (ReferenceEquals(party.Buyer, buyer) && party.Day == day) return party;
                parties.Remove(visit);
            }
            party = new RentalParty(buyer, day, term);
            parties.Add(visit, party);
            return party;
        }

        private sealed class Lease
        {
            public string Id { get; set; } = "";
            // Legacy leases have no reliable renter identity and keep their original due date.
            public string? ReturnGroup { get; set; }
            public string TapeState { get; set; } = "";
            public string NativeItem { get; set; } = "";
            public string NativeFeatures { get; set; } = "";
            public int NativeId { get; set; }
            public string Name { get; set; } = "";
            public string Sprite { get; set; } = "";
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
            public string? Shell { get; set; }
            public string Faction { get; set; } = "";
            public int Sold { get; set; }
            public int Value { get; set; }
            public int Risk { get; set; }
            public bool Tracked { get; set; }
            public int Term { get; set; }
            public int Roll { get; set; }
            public int PaidDays { get; set; }
            public int NotedDays { get; set; }
            public bool ReviewCredit { get; set; }
            public bool Placed { get; set; }       // Front counter is NOT part of a native save.
            public bool Collected { get; set; }    // Persisted once moved into player's custody.
            [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool Dismissed { get; set; }
            public bool? LockedDefault { get; set; }
            public int? LockedGuaranteedDays { get; set; }
            public int? LockedDailyCharge { get; set; }
            public int? LockedTrackingDelay { get; set; }
            // Old saves were made with hardcoded values. Do not reinterpret a rent already paid.
            [JsonIgnore] public RentalPlan Plan => RentalRules.Create(Sold, Value, Risk, Tracked, Term, Roll,
                LockedDefault ?? (Term > 3 && Risk > 500 && Roll < 50), LockedGuaranteedDays ?? 3,
                LockedDailyCharge ?? (int)Math.Round((decimal)Value / 10), LockedTrackingDelay ?? 1);
            public int SeizureFine { get; set; }
            public bool SeizurePosted { get; set; }
            public bool SeizureNoted { get; set; }
            public int SeizureReputationDue { get; set; }
            public int? SeizureReputationLoss { get; set; }
            internal RentalVisit DueVisit(int day)
            {
                // A posted legacy seizure still owns the tape and any outstanding reputation/receipt.
                var visit = Plan.DueVisit(day, SeizurePosted);
                if (visit != RentalVisit.Security) return visit;
                var content = Tape.Read(TapeState)?.Content;
                if (content == null || !content.IsBlack) return visit;
                if (content.IsEffectivelyContraband) return RentalVisit.Confiscation;
                // A prior version could have debited a masked tape. Resolve that journal before returning it.
                return string.IsNullOrEmpty(ModHelper.GetModData(ExpansionMod.Id, SettlementKey, ""))
                    ? visit : RentalVisit.None;
            }
            [JsonIgnore] public int LastPaidDayCount => Plan.TotalPaidDays(Sold + Term);

            internal bool Valid()
            {
                var t = Tape.Read(TapeState);
                return Guid.TryParseExact(Id, "N", out var id) && id != Guid.Empty &&
                    t != null && t.Role == TapeRole.Finished && t.Content.IsRental &&
                    Tracked == (t.Content.Rental == RentalMode.Tracked) &&
                    Sold >= 0 && Sold <= int.MaxValue - Term && Value > 0 && Risk >= 0 &&
                    Term >= 1 && Term <= RentalRules.MaximumStoredTerm && Roll >= 0 && Roll < 100 &&
                    Name != null && Sprite != null && Faction != null && NativeItem != null && NativeFeatures != null &&
                    NativeFeatures.Length <= RentalItemFeatures.MaxSnapshotLength &&
                    PaidDays >= 0 && PaidDays <= LastPaidDayCount && NotedDays >= 0 && NotedDays <= PaidDays &&
                    (!Collected || Placed) && SeizureFine >= 0 &&
                    (!SeizurePosted || (Tracked && Plan.Defaults && t.Content.IsBlack && !Placed && SeizureFine > 0)) &&
                    (!SeizureNoted || SeizurePosted) && SeizureReputationDue >= 0 && SeizureReputationDue <= 100 &&
                    (SeizureReputationDue == 0 || (SeizurePosted && !SeizureNoted && SeizureReputationLoss == SeizureReputationDue));
            }
        }

        internal enum DisplayStatus { Active, Tracking, Lost, Seized, Pickup, Review }

        internal sealed class DisplayRow
        {
            internal string Id { get; }
            internal Tape Tape { get; }
            internal string? Shell { get; }
            internal bool Tracked { get; }
            internal int Days { get; }
            internal int Value { get; }
            internal int Daily { get; }
            internal long Received { get; }
            internal bool AwaitingPickup { get; }
            internal bool Review { get; }
            internal DisplayStatus Status { get; }
            internal bool CanDismiss => Status == DisplayStatus.Lost || Status == DisplayStatus.Seized;
            internal DisplayRow(string id, Tape tape, string? shell, bool tracked, int days, int value,
                int daily, long received, bool awaitingPickup, bool review, DisplayStatus status)
            {
                Id=id; Tape=tape; Shell=shell; Tracked=tracked; Days=days; Value=value;
                Daily=daily; Received=received; AwaitingPickup=awaitingPickup; Review=review; Status=status;
            }
        }

        // Read-only projection. Never call settlement, prune, restore items or update the save.
        // Placed means a previous delivery was made, not that the item survived an overnight load.
        internal static List<DisplayRow>? DisplayRows()
        {
            if (!Ready) return null;
            var rows=Read();
            if (rows==null) return null;
            int day=StoreStation.GetDayCounter();
            var result=new List<DisplayRow>();
            var shop=EmporiumEntry.Instance;
            List<GameItem>? owned=null;
            foreach (var r in rows)
            {
                if (r.Collected || r.Dismissed) continue;
                var tape=Tape.Read(r.TapeState)!;
                bool pickup=false;
                if (r.Placed && shop!=null)
                {
                    owned ??= shop.GetAllOwnedItems(false,true);
                    var item=Present(owned,tape.Instance);
                    if(item!=null)
                    {
                        if(!OnFront(shop,item)) continue;
                        pickup=true;
                    }
                }
                // Do not expose the pre-rolled outcome or expected return date.
                // Days elapsed and paid days are intentionally independent.
                var plan=r.Plan;
                bool defaulted=plan.Defaults && (long)day >= (long)r.Sold+plan.GuaranteedDays+1;
                var status = r.SeizurePosted ? DisplayStatus.Seized : pickup ? DisplayStatus.Pickup :
                    plan.IsLost(day) ? DisplayStatus.Lost : r.ReviewCredit ? DisplayStatus.Review :
                    defaulted && r.Tracked ? DisplayStatus.Tracking : DisplayStatus.Active;
                int elapsed=Math.Max(0,day-r.Sold);
                if(defaulted && !pickup) elapsed=Math.Min(elapsed,plan.GuaranteedDays+1);
                result.Add(new DisplayRow(r.Id,tape,r.Shell,r.Tracked,elapsed,r.Value,plan.DailyCharge,
                    (long)r.PaidDays*plan.DailyCharge,pickup,r.ReviewCredit,status));
            }
            return result.OrderByDescending(r=>r.AwaitingPickup).ThenByDescending(r=>r.Days).ToList();
        }
        // Only terminal outcomes may be dismissed. Keep unsettled receipts, fines and cash
        // journals in the ledger until the existing settlement path finishes them.
        internal static bool Dismiss(string id)
        {
            if(!Ready || busy || string.IsNullOrEmpty(id)) return false;
            var rows=Read(); if(rows==null)return false;
            int day=StoreStation.GetDayCounter();
            var row=rows.Find(r=>r.Id==id);
            if(row==null || row.Dismissed || row.Collected || row.Placed ||
                (!row.SeizurePosted && !row.Plan.IsLost(day))) return false;
            row.Dismissed=true;
            // No settlement journal is edited and no cash is posted by this UI operation.
            if(string.IsNullOrEmpty(ModHelper.GetModData(ExpansionMod.Id,SettlementKey,"")) && !row.ReviewCredit &&
                row.PaidDays==row.LastPaidDayCount && row.NotedDays==row.PaidDays &&
                (row.Plan.IsLost(day) || row.SeizureNoted)) rows.Remove(row);
            Write(rows); return true;
        }
        internal static void Enable(ModLog? logger)
        {
            if (enabled) return;
            enabled = true; log = logger;
            ModHook.OnNewGameStarted += NewGame;
            ModHook.OnGameLoadedInit += Reset;
            ModHook.OnGameLoadedLate += RecoverOnLoad;

            ModHook.OnGenerateCustomerVeryLate += Generate;
            ModHook.OnShutterOpenedEarly += Open;
            ModHook.OnShutterOpenedLate += DeliverNotices;
        }

        internal static void Disable()
        {
            if (!enabled) return;
            enabled = false;
            ModHook.OnNewGameStarted -= NewGame;
            ModHook.OnGameLoadedInit -= Reset;
            ModHook.OnGameLoadedLate -= RecoverOnLoad;

            ModHook.OnGenerateCustomerVeryLate -= Generate;
            ModHook.OnShutterOpenedEarly -= Open;
            ModHook.OnShutterOpenedLate -= DeliverNotices;
            Reset(); log = null;
        }

        private static void Reset()
        {
            SaleBatch.Reset();
            parties = new ConditionalWeakTable<StoreClientInstance, RentalParty>();
            queuedDay = -1; queued.Clear(); busy = warned = false;
        }
        private static void NewGame(string _) => Reset();
        private static bool Ready => enabled && PlayerStore.HasInstance && StoreStation.Instance != null;

        private static List<Lease>? Read()
        {
            string raw = ModHelper.GetModData(ExpansionMod.Id, Key, "");
            if (string.IsNullOrEmpty(raw)) return new List<Lease>();
            try
            {
                var rows = JsonConvert.DeserializeObject<List<Lease>>(raw);
                if (rows != null && rows.All(r => r != null && r.Valid()) &&
                    rows.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count() == rows.Count)
                    return rows;
            }
            catch (Exception e) when (e is JsonException || e is ArgumentException || e is OverflowException) { }
            if (!warned) { log?.Warning("Rental ledger unreadable: retained original data and paused settlement."); warned = true; }
            return null;
        }

        private static string Write(List<Lease> rows)
        {
            string text = rows.Count == 0 ? "" : JsonConvert.SerializeObject(rows);
            if (text.Length == 0) ModHelper.RemoveModData(ExpansionMod.Id, Key);
            else ModHelper.SetModData(ExpansionMod.Id, Key, text);
            return text;
        }

        private static void Prune(List<Lease> rows, int day)
        {
            // A zero-rate day is settled without a paper receipt, including old paid days.
            foreach (var row in rows)
                if (row.PaidDays > row.NotedDays && row.Plan.DailyCharge == 0) row.NotedDays = row.PaidDays;
            rows.RemoveAll(r => !r.ReviewCredit && r.PaidDays == r.LastPaidDayCount && r.NotedDays == r.PaidDays &&
                (r.Collected || (r.Dismissed && (r.Plan.IsLost(day) || r.SeizureNoted))));

        }

        private static List<Lease>? ReadForSale(Guid id, int day)
        {
            var rows = Read();
            if (rows == null) return null;
            foreach (var old in rows)
            {
                if (old.Collected || old.SeizurePosted || old.Plan.IsLost(day) || Tape.Read(old.TapeState)?.Instance != id) continue;
                if (!old.Placed) return null; // Duplicate checkout.
                old.Collected = true;         // Resold directly from the outer counter.
            }
            return rows;
        }

        internal static void RecordSale(Tape tape, StoreClient buyer, int priceBeforeRental, int riskBaseValue, GameItem? soldItem = null)
        {
            if (!Ready || busy || buyer == null || tape == null || tape.Role != TapeRole.Finished ||
                !RentalRules.CanStartLease(tape.Content.IsRental, tape.Content.RentalThirdParty) ||
                priceBeforeRental <= 0 || riskBaseValue < 0) return;
            int day = StoreStation.GetDayCounter();
            if (day < 0 || day > int.MaxValue - RentalRules.MaximumTerm) return;
            var batch = SaleBatch.Current(day);
            bool append = batch?.CanAppendRental(Key, tape.Instance) == true;
            var rows = append ? null : ReadForSale(tape.Instance, day);
            if (!append && rows == null) return;
            var sprite = buyer.spriteName;
            if (string.IsNullOrEmpty(sprite) || sprite == "default")
            {
                var actual = StoreClientMono.Instance?.image?.sprite;
                if (actual != null && SpriteDict.Instance?.spriteDictionary is { } dict)
                    sprite = dict.FirstOrDefault(p => p.Value == actual).Key;
                if (string.IsNullOrEmpty(sprite)) sprite = buyer.GetSprite();
            }
            string native = "", features = "";
            if (soldItem != null)
            {
                if (ExpansionMod.ReadTape(soldItem)?.Encode() != tape.Encode()) return;
                // Same serializer used by native shop saves; a rented chip contains no child items.
                try { native = RentalItemFeatures.CaptureNativeItem(PlayerStore.Instance, soldItem); }
                catch (Exception e) { log?.Warning("Rental native snapshot unavailable; using tape state: " + e.GetType().Name); }
                try { features = RentalItemFeatures.Capture(soldItem); }
                catch (Exception e) { log?.Warning("Rental persistent feature snapshot unavailable for this disc: " + e.GetType().Name); }
            }
            // Keep the two RNG draws and per-disc default roll, even when reusing a term.
            int term = UnityEngine.Random.Range(RentalRules.MinimumTerm, RentalRules.MaximumTerm + 1);
            var party = PartyFor(PlayerStore.Instance.currentClientInstance, buyer, day, term);
            var plan = RentalRules.Create(day, priceBeforeRental, riskBaseValue, tape.Content.Rental == RentalMode.Tracked,
                party?.Term ?? term, UnityEngine.Random.Range(0, 100));
            var lease = new Lease {
                Id = Guid.NewGuid().ToString("N"), TapeState = tape.Encode(), Shell = CosmeticSnapshot(soldItem), NativeItem = native, NativeFeatures = features, NativeId = soldItem?.uniqueId ?? 0,
                ReturnGroup = party?.Id, Name = buyer.displayName ?? "", Sprite = sprite ?? "", Faction = buyer.clientFaction ?? "",
                Sold = day, Value = priceBeforeRental, Risk = riskBaseValue, Tracked = tape.Content.Rental == RentalMode.Tracked,
                Term = plan.TermDays, Roll = plan.DefaultRoll, LockedDefault = plan.Defaults,
                LockedGuaranteedDays = plan.GuaranteedDays, LockedDailyCharge = plan.DailyCharge, LockedTrackingDelay = plan.TrackingDelay
            };
            CommitLease(lease, tape.Instance, rows, batch);
        }

        private static void CommitLease(Lease lease, Guid id, List<Lease>? rows, SaleBatch? batch)
        {
            int day = lease.Sold;
            if (rows == null && batch?.AppendRental(Key, id, lease) == true) return;
            rows ??= ReadForSale(id, day);
            if (rows == null) return;
            rows.Add(lease);
            Prune(rows, day);
            string text = Write(rows);
            if (batch != null)
                batch.RememberRentals(text, new HashSet<Guid>(rows.Where(r => !r.Collected && !r.SeizurePosted && !r.Plan.IsLost(day))
                    .Select(r => Tape.Read(r.TapeState)!.Instance)));
        }

        private static void RecoverOnLoad()
        {
            if (!Ready || busy || string.IsNullOrEmpty(ModHelper.GetModData(ExpansionMod.Id, SettlementKey, ""))) return;
            busy = true;
            try
            {
                var rows = Read();
                if (rows != null) RecoverSettlement(rows, PlayerStore.Instance.GetCash());
            }
            finally { busy = false; }
        }

        private static bool RecoverSettlement(List<Lease> rows, int cash)
        {
            string raw = ModHelper.GetModData(ExpansionMod.Id, SettlementKey, "");
            if (string.IsNullOrEmpty(raw)) return true;
            RentalSettlement? batch;
            try { batch = JsonConvert.DeserializeObject<RentalSettlement>(raw); }
            catch (JsonException) { batch = null; }
            var lookup = rows.ToDictionary(r => r.Id, StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (batch == null || batch.Changes == null || batch.Changes.Count == 0 ||
                batch.Changes.Any(c => c == null || c.Id == null || !seen.Add(c.Id) ||
                    !lookup.TryGetValue(c.Id, out var r) || c.PaidDays < 0 || c.PaidDays > r.LastPaidDayCount ||
                    c.Fine < 0 || c.Reputation < 0 || c.Reputation > 100 ||
                    (c.Fine == 0 && (c.PaidDays == 0 || c.Reputation != 0)) ||
                    (c.Fine > 0 && (!r.Tracked || !r.Plan.Defaults || r.Collected || r.Placed ||
                        Tape.Read(r.TapeState)?.Content.IsBlack != true))) ||
                batch.Recover(cash) == RentalBatchRecovery.NeedsReview)
            {
                if (!warned) { log?.Warning("Rental settlement outcome is ambiguous; retained checkpoint and paused cash settlement."); warned = true; }
                return false;
            }
            if (batch.Recover(cash) == RentalBatchRecovery.Delivered)
            {
                foreach (var change in batch.Changes)
                {
                    var row = lookup[change.Id];
                    row.PaidDays = Math.Max(row.PaidDays, change.PaidDays);
                    if (row.Plan.DailyCharge == 0) row.NotedDays = row.PaidDays;
                    if (change.Fine > 0 && !row.SeizurePosted)
                    {
                        row.SeizureFine = change.Fine;
                        row.SeizurePosted = true;
                        row.SeizureReputationDue = change.Reputation;
                        row.SeizureReputationLoss = change.Reputation;
                    }
                }
                Write(rows);
            }
            ModHelper.RemoveModData(ExpansionMod.Id, SettlementKey);
            return true;
        }

        private static bool SettleCash(List<Lease> rows, int day, PlayerStore store)
        {
            if (!RecoverSettlement(rows, store.GetCash())) return false;
            int initial = store.GetCash();
            var batch = new RentalSettlement { Before = initial, After = initial };
            foreach (var row in rows)
            {
                if (row.ReviewCredit) continue; // A 0.10.49 checkpoint did not record enough information to guess.
                var plan = row.Plan;
                int paid = plan.TotalPaidDays(day);
                if (paid > row.PaidDays && batch.TryMoveCash(plan.RentOwed(day, row.PaidDays)))
                    batch.Changes.Add(new RentalSettlement.Change { Id = row.Id, PaidDays = paid });
            }
            var byId = batch.Changes.ToDictionary(c => c.Id, StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (row.SeizurePosted || row.Placed || row.Collected || row.DueVisit(day) != RentalVisit.Confiscation) continue;
                int fine = RentalRules.SeizureFine(row.Value, store.contrabandFinePercentage);
                if (fine <= 0 || !batch.TryMoveCash(-fine)) continue;
                if (!byId.TryGetValue(row.Id, out var change))
                {
                    change = new RentalSettlement.Change { Id = row.Id };
                    batch.Changes.Add(change);
                }
                change.Fine = fine;
                change.Reputation = RentalRules.SeizureReputationLoss;
            }
            if (batch.Changes.Count == 0) return true;
            // Native SaveGame writes playerCash and the mod-data dictionary in the same PlayerStore
            // snapshot. The compact before/after journal allows recovery on either side of ModCash.
            ModHelper.SetModData(ExpansionMod.Id, SettlementKey, JsonConvert.SerializeObject(batch));
            try { if (batch.After != batch.Before) store.ModCash(batch.After - batch.Before, false); }
            catch (Exception e) { log?.Warning("Rent credit raised " + e.GetType().Name); }
            return RecoverSettlement(rows, store.GetCash());
        }

        private static void Open()
        {
            if (!Ready || busy) return;
            busy = true;
            try
            {
                var rows = Read();
                if (rows == null || rows.Count == 0) return;
                int day = StoreStation.GetDayCounter();
                if (!SettleCash(rows, day, PlayerStore.Instance)) return;
                try { SettleConfiscationReputation(rows, day); }
                finally { Prune(rows, day); Write(rows); }
            }
            catch (Exception e) { log?.Warning("Rent opening interrupted: " + e.GetType().Name); }
            finally { busy = false; }
        }

        // Re-read after native rewards. Only the paper waits for space, never the settlement.
        private static void DeliverNotices()
        {
            if (!Ready || busy || !string.IsNullOrEmpty(ModHelper.GetModData(ExpansionMod.Id, SettlementKey, ""))) return;
            busy = true;
            try
            {
                var rows = Read();
                if (rows == null || !rows.Any(r => r.PaidDays > r.NotedDays ||
                    (r.SeizurePosted && !r.SeizureNoted && r.SeizureReputationDue == 0))) return;
                int day = StoreStation.GetDayCounter();
                try
                {
                    DeliverConfiscationSlips(rows, day);
                    var pending = rows.Where(r => r.PaidDays > r.NotedDays && r.Plan.DailyCharge > 0).ToArray();
                    if (pending.Length == 0) return;
                    int count = pending.Sum(r => r.PaidDays - r.NotedDays);
                    long amount = pending.Sum(r => (long)(r.PaidDays - r.NotedDays) * r.Plan.DailyCharge);
                    if (AdvertisingLedger.TryDeliverDocument(AdCommissionReceipt.Make(amount, count, isRental: true)))
                        foreach (var r in pending) r.NotedDays = r.PaidDays;
                }
                finally { Prune(rows, day); Write(rows); }
            }
            catch (Exception e) { log?.Warning("Rent notice interrupted: " + e.GetType().Name); }
            finally { busy = false; }
        }

        private static void SettleConfiscationReputation(List<Lease> rows, int day)
        {
            foreach (var row in rows)
            {
                // Never confiscate a disc that was already returned under an older release.
                if (!row.SeizurePosted || row.Placed || row.Collected || row.SeizureNoted ||
                    row.DueVisit(day) != RentalVisit.Confiscation) continue;
                if (row.SeizureReputationDue > 0)
                {
                    var faction = StoreReputation.GetStoreReputation(StoreClient.FACTION_SECURITY);
                    if (faction == null) continue;
                    double before = faction.GetReputationExact();
                    bool applied = false;
                    try
                    {
                        StoreReputation.ModReputationRaw(StoreClient.FACTION_SECURITY, -row.SeizureReputationDue, true);
                        applied = true; // A successful call may legitimately clamp at vanilla's reputation floor.
                    }
                    catch (Exception e)
                    {
                        // The native store changes reputation before notifying its UI. A
                        // presentation exception must not charge the same reputation twice.
                        applied = faction.GetReputationExact() != before || before <= -200.0;
                        log?.Warning("Rental security reputation: " + e.GetType().Name);
                    }
                    if (!applied) continue;
                    row.SeizureReputationDue = 0;
                }
            }
        }

        private static void DeliverConfiscationSlips(List<Lease> rows, int day)
        {
            foreach (var row in rows)
            {
                if (!row.SeizurePosted || row.Placed || row.Collected || row.SeizureNoted ||
                    row.SeizureReputationDue != 0 || row.DueVisit(day) != RentalVisit.Confiscation) continue;
                // The original confiscation slip carries its own inventory sprite, native
                // SecuritySlip markup and close button. Only substitute the title and body.
                if (AdvertisingLedger.TryDeliverDocument(DirectoryMaster.Item("sec_slip", true), receipt =>
                {
                    receipt.ModifyTag("title", tag => { tag.Enable(); tag.SetString(ExpansionMod.L("rental_seizure_receipt_title")); });
                    receipt.ModifyTag("body", tag =>
                    {
                        tag.Enable();
                        tag.SetString(ExpansionMod.L("rental_seizure_receipt_body", row.SeizureFine, row.SeizureReputationLoss ?? RentalRules.SeizureReputationLoss));
                    });
                })) row.SeizureNoted = true;
            }
        }

        private static string ReturnKey(Lease row, RentalVisit route)
        {
            // Route is part of the key: a police recovery must not merge with a renter's visit.
            if (!Guid.TryParseExact(row.ReturnGroup, "N", out var group) || group == Guid.Empty)
                return NativeVisitTracker.Key(NativeVisitTracker.RentalReturn, row.Id);
            return NativeVisitTracker.Key(route == RentalVisit.Security
                ? NativeVisitTracker.RentalSecurity : NativeVisitTracker.RentalReturn, group.ToString("N"));
        }

        private static Dictionary<string, List<Lease>> ReturnGroups(List<Lease> rows, int day)
        {
            var result = new Dictionary<string, List<Lease>>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (row.Collected) continue;
                var route = row.DueVisit(day);
                if (!RentalRules.IsReturnVisit(route)) continue;
                var key = ReturnKey(row, route);
                if (!result.TryGetValue(key, out var group)) result.Add(key, group = new List<Lease>());
                group.Add(row);
            }
            return result;
        }

        private static void Generate(StoreClientManager manager) => QueueDue(manager, MakeClient);

        private static void QueueDue(StoreClientManager manager, Func<List<Lease>, int, StoreClient> createClient)
        {
            if (!Ready || busy || manager == null) return;
            var rows = Read();
            if (rows == null || rows.Count == 0) return;
            int day = StoreStation.GetDayCounter();
            if (day != queuedDay) { queuedDay = day; queued.Clear(); }
            var shop = EmporiumEntry.Instance;
            if (shop == null) return;
            var active = NativeVisitTracker.Pending(manager);
            List<GameItem>? owned = null;
            bool dirty = false;
            foreach (var pair in ReturnGroups(rows, day))
            {
                var key = pair.Key;
                if (queued.Contains(key) || active.Contains(key)) continue;
                var copies = new List<Lease>();
                foreach (var row in pair.Value)
                {
                    if (row.Placed)
                    {
                        owned ??= shop.GetAllOwnedItems(false, true);
                        var seen = Present(owned, Tape.Read(row.TapeState)!.Instance);
                        if (seen != null)
                        {
                            if (!OnFront(shop, seen)) { row.Collected = true; dirty = true; }
                            continue;
                        }
                    }
                    copies.Add(row);
                }
                if (copies.Count != 0 && NativeVisitTracker.TryQueue(manager, createClient(copies, day), key))
                    queued.Add(key);
            }
            if (dirty) { Prune(rows, day); Write(rows); }
        }

        private static StoreClient MakeClient(List<Lease> copies, int day)
        {
            var r = copies[0];
            var route = r.DueVisit(day);
            bool police = route == RentalVisit.Security;
            bool grouped = Guid.TryParseExact(r.ReturnGroup, "N", out var group) && group != Guid.Empty;
            string[] ids = copies.Select(row => row.Id).ToArray();
            string name = police ? ExpansionMod.L("rental_officer_name") :
                !string.IsNullOrEmpty(r.Name) ? r.Name : ExpansionMod.L("rental_customer_name");
            var client = new StoreClient {
                identifier = police ? NativeVisitTracker.RentalSecurity : NativeVisitTracker.RentalReturn, displayName = name,
                spriteName = police ? "maleSec1" : string.IsNullOrEmpty(r.Sprite) ? "maleScav2" : r.Sprite,
                clientFaction = police ? StoreClient.FACTION_SECURITY : r.Faction, dismissable = false, cooldown = 0
            };
            client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
            ModHelper.SetClientSource(client, ExpansionMod.Id);
            var greeting = ids.Length > 1
                ? ExpansionMod.L(police ? "rental_security_return_batch" : "rental_customer_return_batch")
                : ExpansionMod.L(police ? "rental_security_return" : "rental_customer_return");
            var first = new Dialogue();
            string ReturnDialogue()
            {
                int delivered = Deliver(ids, route, grouped, client, Restore, PlaceReturn);
                return delivered == ids.Length ? greeting : delivered > 0
                    ? ExpansionMod.L("rental_return_partial") : ExpansionMod.L("rental_return_later");
            }
            first.ResolveOnStart(name, greeting, ReturnDialogue,
                last => last.SetEndAction(() =>
                {
                    if (Current(client)) PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
                }));
            client.mainDialogue = first;
            client.willAcceptItem = _ => false;
            client.CompleteClientCreation(false);
            return client;
        }
        private static bool Current(StoreClient client) => Ready &&
            ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client);
        private static GameItem? Present(IEnumerable<GameItem> owned, Guid instance) => owned.FirstOrDefault(item =>
            item != null && (item.identifier == ExpansionMod.MasterId || item.identifier == ExpansionMod.CarrierId) &&
            ExpansionMod.ReadTape(item)?.Instance == instance);
        private static bool OnFront(EmporiumEntry shop, GameItem item)
        {
            var inv = item.parentInventory;
            for (int i = 0; inv != null && i < 64; i++, inv = inv.GetParentItem()?.parentInventory)
                if (ReferenceEquals(inv, shop.frontInvinvElement)) return true;
            return false;
        }

        private static string? CosmeticSnapshot(GameItem? tape)
        {
            var look=ShellArt.Read(tape);
            return look.Empty?null:look.Encode();
        }

        private static GameItem? Restore(Lease r, Tape tape)
        {
            string key = tape.Source == Guid.Empty ? ExpansionMod.MasterId : ExpansionMod.CarrierId;
            GameItem? item = null;
            try
            {
                if (r.NativeItem.Length > 0)
                {
                    var data = UnityEngine.JsonUtility.FromJson<SaveState>(r.NativeItem)?.saveItems;
                    if (data == null || data.Count != 1 || data[0] == null || data[0].identifier != key ||
                        data[0].unitCount != 1 || data[0].uniqueId != r.NativeId) return null;
                    item = SaveManager.DecodeNodes(data);
                    if (item == null || item.identifier != key || item.uniqueId != r.NativeId ||
                        ExpansionMod.ReadTape(item)?.Encode() != r.TapeState)
                    { item?.Destroy(); return null; }
                    item.RemoveTemporaryClientFeature();
                    item.RemoveFeatureTemporaryBuying();
                    item.RemoveFeatureTemporarySelling();
                }
                else
                {
                    item = ModHelper.SpawnItem(key);
                    if (item == null) return null;
                    if (r.NativeId > 0) item.uniqueId = r.NativeId;
                }
                ExpansionMod.WriteTape(item, tape);
                if(ShellAppearance.TryRead(r.Shell,out var look) && !look.Empty) ShellArt.Apply(item,look);
                RentalItemFeatures.Restore(item, r.NativeFeatures, r.NativeId);
                return item;
            }
            catch { if (item != null && item.parentInventory == null) item.Destroy(); throw; }
        }

        private static bool PlaceReturn(EmporiumEntry shop, GameItem item, bool grouped) =>
            SafeOwnedPlacement.TryPlaceOutside(shop, item) || (grouped && SafeOwnedPlacement.TryPlace(shop, item));

        private static int Deliver(string[] ids, RentalVisit route, bool grouped, StoreClient client,
            Func<Lease, Tape, GameItem?> restore, Func<EmporiumEntry, GameItem, bool, bool> place)
        {
            if (!Current(client) || busy) return 0;
            busy = true;
            try
            {
                var rows = Read();
                var shop = EmporiumEntry.Instance;
                if (rows == null || shop == null) return 0;
                var owned = shop.GetAllOwnedItems(false, true);
                int day = StoreStation.GetDayCounter();
                int returned = 0;
                foreach (var id in ids)
                {
                    if (!Current(client)) break;
                    var row = rows.Find(lease => lease.Id == id);
                    if (row != null && (row.Collected || (row.DueVisit(day) == route &&
                        DeliverOne(id, rows, row, shop, owned, grouped, restore, place))))
                        returned++;
                }
                return returned;
            }
            catch (Exception e) { log?.Warning("Rental batch return deferred: " + e.GetType().Name); return 0; }
            finally { busy = false; }
        }

        private static bool DeliverOne(string id, List<Lease> rows, Lease r, EmporiumEntry shop,
            List<GameItem> owned, bool grouped, Func<Lease, Tape, GameItem?> restore,
            Func<EmporiumEntry, GameItem, bool, bool> place)
        {
            GameItem? item = null;
            try
            {
                var tape = Tape.Read(r.TapeState)!;
                var seen = Present(owned, tape.Instance);
                if (seen != null)
                {
                    r.Placed = true; r.Collected = !OnFront(shop, seen); Write(rows); return true;
                }
                item = restore(r, tape);
                if (item == null) return false;
                var store = PlayerStore.Instance; var run = store.runID;
                var returnedItem = item;
                void OnMoved(GameItem moved, GameInventory target, SlotMarker _)
                {
                    if (!enabled || !ReferenceEquals(moved, returnedItem) || !ReferenceEquals(store, PlayerStore.Instance) ||
                        store.runID != run || !ReferenceEquals(shop, EmporiumEntry.Instance) || ReferenceEquals(target, shop.frontInvinvElement) ||
                        OnFront(shop, moved) || !GeneralHelper.IsItemOwned(moved)) return;
                    if (!shop.GetAllOwnedItems(false, true).Any(o => ReferenceEquals(o, moved))) return;
                    var latest = Read();
                    if (latest == null) return;
                    var live = latest.Find(row => row.Id == id);
                    if (live != null && !live.Collected)
                    {
                        live.Placed = live.Collected = true;
                        Write(latest);
                    }
                    // Once collected (or already pruned) later moves cannot affect this lease.
                    returnedItem.onSlotAddItemFunc -= OnMoved;
                }
                item.onSlotAddItemFunc += OnMoved;
                if (!place(shop, item, grouped)) return false;
                r.Placed = true;
                r.Collected = SafeOwnedPlacement.InSavedCustody(shop, item);
                if (r.Collected) item.onSlotAddItemFunc -= OnMoved;
                owned.Add(item);
                Write(rows); // Preserve each successfully placed disc even if a later disc does not fit.
                return true;
            }
            catch (Exception e) { log?.Warning("Rental return deferred for " + id + ": " + e.GetType().Name); return false; }
            finally { if (item != null && item.parentInventory == null) item.Destroy(); }
        }
    }
}
