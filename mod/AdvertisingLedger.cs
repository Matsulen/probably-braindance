using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace BraindanceExpansion
{
    internal static class AdvertisingLedger
    {
        private const string Key = "advertising_sales_v1";
        private const string LastOpenKey = "ad_last_open_day";
        private static ModLog? log;
        private static bool enabled;
        private static bool processing;
        private static bool invalidReported;

        internal sealed class Receipt
        {
            public string Id { get; set; } = "";
            public int Due { get; set; }
            public int Sold { get; set; }
            public int? LockedCommission { get; set; }
            public string Faction { get; set; } = "";
            public ComplaintRoute Route { get; set; }
            public bool Paid { get; set; }
            public bool PaymentNeedsReview { get; set; }
            public bool CommissionNoted { get; set; }
            public bool Resolved { get; set; }
            [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
            public bool CheckRental { get; set; }

            // Legacy saves have independent IDs. Never guess from a matching price,
            // customer or day, including two identical purchases in one batch.
            internal bool JointVisit(RentalFalseLabelComplaints.Complaint row) =>
                CheckRental && row.CheckAd && Route == ComplaintRoute.ReturnVisit && !Resolved && Faction == StoreClient.FACTION_LOWER &&
                row.NeedsVisit && !row.Settled && row.Id == Id && row.Day == Due && row.Price == Sold;
        }

        internal static void Enable(ModLog? logger)
        {
            log = logger; enabled = true;
            ModHook.OnGameLoadedLate += OnReady;
            ModHook.OnShutterOpenedEarly += PayAtFirstOpening;
            ModHook.OnShutterOpenedLate += PostOpeningNotices;
            ModHook.OnNewGameStarted += NewGame;
            ModHook.OnGenerateCustomerVeryLate += QueueComplaints;
        }

        internal static void Disable()
        {
            enabled = false; log = null;
            ModHook.OnGameLoadedLate -= OnReady;
            ModHook.OnShutterOpenedEarly -= PayAtFirstOpening;
            ModHook.OnShutterOpenedLate -= PostOpeningNotices;
            ModHook.OnNewGameStarted -= NewGame;
            ModHook.OnGenerateCustomerVeryLate -= QueueComplaints;
        }

        private static void NewGame(string _) { invalidReported = false; }
        private static void OnReady() { invalidReported = false; }

        private static List<Receipt>? Read()
        {
            string raw = ModHelper.GetModData(ExpansionMod.Id, Key, "");
            if (string.IsNullOrEmpty(raw)) return new List<Receipt>();
            try
            {
                var receipts = JsonConvert.DeserializeObject<List<Receipt>>(raw);
                if (receipts != null && receipts.All(r => r != null && Guid.TryParseExact(r.Id, "N", out var parsed) &&
                    parsed != Guid.Empty && r.Due > 0 && r.Sold > 0 && (r.LockedCommission ?? 0) >= 0 && r.Faction != null &&
                    Enum.IsDefined(typeof(ComplaintRoute), r.Route) && (r.Route == ComplaintRoute.None || r.Faction.Length > 0)) &&
                    receipts.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count() == receipts.Count)
                    return receipts;
            }
            catch (JsonException) { }
            if (!invalidReported)
            {
                invalidReported = true;
                log?.Warning("Braindance receipts unreadable; retained original data and paused ad settlement.");
            }
            return null;
        }

        private static string Encode(List<Receipt> ledger)
        {
            // An unresolved complaint is retained independently even after its commission has been paid.
            ledger.RemoveAll(r => r.Paid && (r.CommissionNoted || Commission(r) == 0) && (r.Route == ComplaintRoute.None || r.Resolved));
            return ledger.Count == 0 ? "" : JsonConvert.SerializeObject(ledger);
        }

        private static string Write(List<Receipt> ledger)
        {
            string value = Encode(ledger);
            if (value.Length == 0) ModHelper.RemoveModData(ExpansionMod.Id, Key);
            else ModHelper.SetModData(ExpansionMod.Id, Key, value);
            return value;
        }

        internal static void RecordSale(int nativeSoldPrice, string faction, ComplaintRoute route) =>
            RecordCounterSale(nativeSoldPrice, faction, route, null);

        internal static void RecordCounterSale(int nativeSoldPrice, string faction, ComplaintRoute route, string? complaintId)
        {
            if (!enabled || nativeSoldPrice <= 0 || StoreStation.Instance == null) return;
            int today = StoreStation.GetDayCounter();
            int due = EditorServiceRules.NextDay(today);
            if (due < 1 || due <= today) return;
            var row = new Receipt { Id = complaintId ?? Guid.NewGuid().ToString("N"), Due = due, Sold = nativeSoldPrice,
                CheckRental = complaintId != null && faction == StoreClient.FACTION_LOWER && route == ComplaintRoute.ReturnVisit,
                LockedCommission = TapeMarketRules.Percent(nativeSoldPrice, TapeMarketRules.CommissionPercent),
                Faction = faction ?? "", Route = string.IsNullOrEmpty(faction) ? ComplaintRoute.None : route };
            var batch = SaleBatch.Current(today);
            if (batch?.AppendAd(Key, row) == true) return;
            var ledger = Read();
            if (ledger == null) return;
            ledger.Add(row);
            string text = Write(ledger);
            batch?.RememberAds(text);
        }

        private static int Commission(Receipt row) => row.LockedCommission ?? TapeMarketRules.Percent(row.Sold, 30); // Pre-configuration contract.

        // Vanilla milestone rewards reserve their space between the two shutter hooks.
        private static void PostOpeningNotices()
        {
            if (!enabled || processing || !PlayerStore.HasInstance || StoreStation.Instance == null) return;
            int day = StoreStation.GetDayCounter();
            if (ModHelper.GetModDataInt(ExpansionMod.Id, LastOpenKey, -1) != day) return;
            processing = true;
            try
            {
                var ledger = Read();
                if (ledger == null || ledger.Count == 0) return;
                try { DeliverOpeningNotices(ledger, day); }
                catch (Exception ex) { log?.Warning($"Braindance opening receipt was not fully delivered: {ex.GetType().Name}."); }
                finally { Write(ledger); }
            }
            finally { processing = false; }
        }

        private static void DeliverOpeningNotices(List<Receipt> ledger, int day)
        {
            var paid = ledger.Where(r => TapeMarketRules.Due(day, r.Due) &&
                r.Paid && !r.CommissionNoted && Commission(r) > 0).ToArray();
            long amount = paid.Sum(r => (long)Commission(r));
            if (paid.Length > 0 && TryDeliverDocument(AdCommissionReceipt.Make(amount, paid.Length)))
                foreach (var r in paid) r.CommissionNoted = true;

            foreach (var r in ledger)
            {
                if (!TapeMarketRules.Due(day, r.Due) || r.Route != ComplaintRoute.Notice || r.Resolved) continue;
                if (!DeliverNote("ad_complaint_title", "ad_complaint_customer",
                    ExpansionMod.L("ad_complaint_note_body", r.Sold))) continue;
                r.Resolved = true;
                StoreReputation.ModReputationRaw(r.Faction, -TapeMarketRules.ComplaintReputation, true);
            }
        }

        private static void PayAtFirstOpening()
        {
            if (!enabled || processing || !PlayerStore.HasInstance || StoreStation.Instance == null) return;
            int day = StoreStation.GetDayCounter();
            int lastOpen = ModHelper.GetModDataInt(ExpansionMod.Id, LastOpenKey, -1);
            if (!TapeMarketRules.FirstAdvertisingOpen(day, lastOpen)) return;

            // This official event runs after the native shutter is actually set Open.
            // Loading a saved day or screening customers never enters this settlement path.
            processing = true;
            try
            {
                ModHelper.SetModDataInt(ExpansionMod.Id, LastOpenKey, day);
                var ledger = Read();
                if (ledger == null || ledger.Count == 0) return;
                var store = PlayerStore.Instance;
                long credited = 0;
                int transactions = 0;
                foreach (var r in ledger)
                {
                    if (!TapeMarketRules.MayPostAdvertisingCredit(day, r.Due, r.Paid, r.PaymentNeedsReview)) continue;
                    int amount = Commission(r);
                    int before = store.GetCash();
                    if (!TapeMarketRules.CreditFits(before, amount))
                    {
                        log?.Warning($"Braindance ad commission deferred: native cash cannot hold receipt {r.Id}.");
                        continue;
                    }

                    try { if (amount > 0) ModHelper.AddCredit(amount, false); }
                    catch (Exception ex)
                    {
                        log?.Warning($"Braindance ad native credit raised {ex.GetType().Name} for receipt {r.Id}.");
                    }

                    int after = store.GetCash();
                    if (!TapeMarketRules.CreditAcknowledged(before, after, amount))
                    {
                        r.PaymentNeedsReview = true;
                        log?.Warning($"Braindance ad receipt held for reconciliation: {r.Id}, expected={amount}, observed={(long)after - before}. No automatic retry.");
                        continue;
                    }
                    r.Paid = true;
                    credited += amount;
                    if (amount > 0) transactions++;
                }
                // Record verified cash before paper creation/localization; an optional presentation failure
                // must never move money on a later opening.
                Write(ledger);
                if (credited > 0)
                {
                    log?.Log($"Braindance ad commission at first open day {day}: {credited} from {transactions} sale(s).");
                    if (ReputationUIManager.Instance != null)
                        StoreUIManager.Instance?.Notify(ExpansionMod.L("ad_commission_open_paid", credited, transactions));
                }
            }
            finally { processing = false; }
        }

        private static bool DeliverNote(string title, string sender, string body)
        {
            var note = PreBuiltItemHelper.CreateHandNoteFromList(new List<string> { body },
                ExpansionMod.L(title), ExpansionMod.L(sender), 1);
            return TryDeliverDocument(note);
        }

        // Takes ownership of a freshly created document, including failed placements.
        internal static bool TryDeliverDocument(GameItem? note, Action<GameItem>? prepare = null)
        {
            if (note == null || note.parentInventory != null) return false;
            try
            {
                var store = EmporiumEntry.Instance;
                if (store == null) return false;
                prepare?.Invoke(note);
                ModHelper.SetItemOwnerShip(note, true);
                // Like native shop event slips, a successful front-tray placement is ephemeral
                // unless the player takes it. Do not reconstruct a placed document on load.
                if (store.frontInvinvElement != null && GraphUtils.TryAcceptAll(store.frontInvinvElement, note, 1) == 0 &&
                    note.parentInventory != null) return true;
                return note.parentInventory == null && SafeOwnedPlacement.TryPlace(store, note);
            }
            finally { if (note.parentInventory == null) note.Destroy(); }
        }

        internal static Dictionary<string, Receipt>? ReturnVisits() =>
            Read()?.Where(r => r.CheckRental && r.Route == ComplaintRoute.ReturnVisit && !r.Resolved)
                .ToDictionary(r => r.Id, StringComparer.Ordinal);

        private static void QueueComplaints(StoreClientManager manager)
        {
            if (!enabled || manager == null || !PlayerStore.HasInstance || StoreStation.Instance == null) return;
            var ledger = Read();
            if (ledger == null) return;
            int today = StoreStation.GetDayCounter();
            var active = NativeVisitTracker.Pending(manager);
            Dictionary<string, RentalFalseLabelComplaints.Complaint>? rentals = null;
            foreach (var r in ledger)
            {
                if (!TapeMarketRules.Due(today, r.Due) || r.Resolved || r.Route != ComplaintRoute.ReturnVisit) continue;
                string key = NativeVisitTracker.Key(NativeVisitTracker.AdComplaint, r.Id);
                if (active.Contains(key)) continue;
                RentalFalseLabelComplaints.Complaint? paired = null;
                if (r.CheckRental)
                {
                    rentals ??= RentalFalseLabelComplaints.Read()?.ToDictionary(row => row.Id, StringComparer.Ordinal);
                    if (rentals == null) continue;
                    if (rentals.TryGetValue(r.Id, out var row) && r.JointVisit(row)) paired = row;
                }
                if (NativeVisitTracker.TryQueue(manager, MakeComplaint(r, paired), key)) active.Add(key);
            }
        }

        private static StoreClient MakeComplaint(Receipt r, RentalFalseLabelComplaints.Complaint? paired)
        {
            string name = paired != null && paired.Name.Length > 0 ? paired.Name : ExpansionMod.L("ad_complaint_customer");
            var client = new StoreClient
            {
                identifier = NativeVisitTracker.AdComplaint, displayName = name, cooldown = 0,
                spriteName = paired != null && paired.Sprite.Length > 0 ? paired.Sprite : "maleScav2",
                dismissable = false, clientFaction = r.Faction
            };
            client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
            ModHelper.SetClientSource(client, ExpansionMod.Id);
            var dialogue = new Dialogue();
            var menu = dialogue.Append(name, ExpansionMod.L("ad_complaint_greet", r.Sold));
            if (paired != null)
                menu = menu.NextDialogue().Append(name, ExpansionMod.L("rental_fraud_visit", paired.Price));
            var refund = new Dialogue().SetText("PLAYER", ExpansionMod.L("ad_complaint_refund", r.Sold));
            var decline = new Dialogue().SetText("PLAYER", ExpansionMod.L("ad_complaint_decline"));
            menu.AddChoice(DirectoryMaster.Item("$", true), "", "", refund, () =>
                refund.NextDialogue().Append(name, ExpansionMod.L(Resolve(client, r.Id, true)
                    ? "ad_complaint_refunded" : "ad_complaint_unresolved")).SetEndAction(() => DialogUIManager.Instance?.CurrentClientLeave(1f)),
                () => PlayerStore.HasInstance && PlayerStore.Instance.CanPay(r.Sold));
            menu.AddChoice(DirectoryMaster.Item("$", true), "", "", decline, () =>
                decline.NextDialogue().Append(name, ExpansionMod.L(Resolve(client, r.Id, false)
                    ? "ad_complaint_declined" : "ad_complaint_unresolved")).SetEndAction(() => DialogUIManager.Instance?.CurrentClientLeave(1f)), null);
            client.mainDialogue = dialogue;
            client.willAcceptItem = _ => false;
            client.CompleteClientCreation(false);
            return client;
        }

        internal static bool Resolve(StoreClient client, string id, bool refund)
        {
            if (!enabled || processing || !PlayerStore.HasInstance) return false;
            var store = PlayerStore.Instance;
            if (!ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), client)) return false;
            var ledger = Read();
            var r = ledger?.Find(row => row.Id == id);
            if (ledger == null || r == null || r.Route != ComplaintRoute.ReturnVisit || r.Resolved) return false;
            processing = true;
            try
            {
                string? paired = null;
                if (r.CheckRental)
                {
                    var rentals = RentalFalseLabelComplaints.Read();
                    if (rentals == null) return false;
                    var row = rentals.Find(r.JointVisit);
                    if (row != null)
                    {
                        row.Settled = true;
                        paired = RentalFalseLabelComplaints.Encode(rentals);
                    }
                }
                r.Resolved = true;
                if (refund)
                {
                    var change = (Key, Encode(ledger));
                    return paired == null ? CashCommit.TryPay(store, r.Sold, change) :
                        CashCommit.TryPay(store, r.Sold, change, (RentalFalseLabelComplaints.Key, paired));
                }
                StoreReputation.ModReputationRaw(r.Faction, -TapeMarketRules.ComplaintReputation, ReputationUIManager.Instance != null);
                Write(ledger);
                if (paired != null) ModHelper.SetModData(ExpansionMod.Id, RentalFalseLabelComplaints.Key, paired);
                return true;
            }
            finally { processing = false; }
        }

#if BRAINDANCE_QA
        internal static string Inspect()
        {
            var list = Read();
            return list == null ? "unreadable" : $"lastOpen={ModHelper.GetModDataInt(ExpansionMod.Id, LastOpenKey, -1)} " + string.Join(" / ", list.Select(r =>
                $"{r.Id} due={r.Due} actual={r.Sold} faction={r.Faction} paid={r.Paid} review={r.PaymentNeedsReview} complaint={r.Route} commissionNotice={r.CommissionNoted} settled={r.Resolved}"));
        }
#endif
    }
}
