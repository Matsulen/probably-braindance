using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace BraindanceExpansion
{
    internal static class RentalFalseLabelComplaints
    {
        internal const string Key = "rental_false_label_sales_v1";
        private static bool warned;
        internal sealed class Complaint
        {
            public string Id { get; set; } = "";
            public int Day { get; set; }
            public int Price { get; set; }
            public bool NeedsVisit { get; set; }
            [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
            public bool CheckAd { get; set; }
            public bool Noted { get; set; }
            public bool Settled { get; set; }
            public string Name { get; set; } = "";
            public string Sprite { get; set; } = "";
        }
        internal static void Enable() { ModHook.OnShutterOpenedLate += Notes; ModHook.OnGenerateCustomerVeryLate += Queue; }
        internal static void Disable() { ModHook.OnShutterOpenedLate -= Notes; ModHook.OnGenerateCustomerVeryLate -= Queue; warned = false; }
        internal static List<Complaint>? Read()
        {
            var data = ModHelper.GetModData(ExpansionMod.Id, Key, "");
            var records = Parse(data);
            if (records == null && !warned)
                UnityEngine.Debug.LogWarning("Braindance rental complaints unreadable. Retained original data and paused complaints.");
            warned = records == null;
            return records;
        }
        private static List<Complaint>? Parse(string data)
        {
            if (string.IsNullOrEmpty(data)) return new List<Complaint>();
            try
            {
                var records = JsonConvert.DeserializeObject<List<Complaint>>(data);
                if (records == null) return null;
                var seen = new HashSet<Guid>();
                foreach (var row in records)
                    if (row == null || !Guid.TryParseExact(row.Id, "N", out var id) || id == Guid.Empty ||
                        !seen.Add(id) || row.Day <= 0 || row.Price <= 0 || row.Name == null || row.Sprite == null ||
                        (row.Settled && !row.NeedsVisit)) return null;
                return records;
            }
            catch (Exception e) when (e is JsonException || e is ArgumentException || e is OverflowException) { return null; }
        }
        internal static string Encode(List<Complaint> records)
        {
            records.RemoveAll(c => c.Noted && (!c.NeedsVisit || c.Settled));
            return JsonConvert.SerializeObject(records);
        }
        private static void Write(List<Complaint> records) => ModHelper.SetModData(ExpansionMod.Id, Key, Encode(records));
        internal static void Record(StoreClient client, int price, string complaintId, bool hiddenAd)
        {
            if (client.clientFaction != StoreClient.FACTION_LOWER || price <= 0 || StoreStation.Instance == null) return;
            int today = StoreStation.GetDayCounter();
            if (today < 0 || today == int.MaxValue) return;
            var records = Read();
            if (records == null) return;
            records.Add(new Complaint { Id = complaintId, Day = today + 1, Price = price, CheckAd = hiddenAd,
                NeedsVisit = UnityEngine.Random.Range(0,100) < Balance.Int("rental.falseLabel.refundVisitChancePercent", 50, 0, 100, "下层区顾客投诉假出租标签后上门追讨退款的概率（%）。"), Name = client.displayName ?? "", Sprite = client.spriteName ?? "" });
            Write(records);
        }
        private static void Notes()
        {
            if (!PlayerStore.HasInstance || StoreStation.Instance == null) return;
            var records = Read();
            if (records == null || records.Count == 0) return;
            int day = StoreStation.GetDayCounter();
            bool changed = false;
            try
            {
                foreach (var row in records)
                {
                    if (row.Day > day || row.Noted) continue;
                    var note = PreBuiltItemHelper.CreateHandNoteFromList(new List<string> { ExpansionMod.L("rental_fraud_note") },
                        ExpansionMod.L("rental_fraud_title"), Sender(row), 1);
                    if (!AdvertisingLedger.TryDeliverDocument(note)) continue;
                    row.Noted = changed = true;
                    StoreReputation.ModReputationRaw(StoreClient.FACTION_LOWER, -Balance.Int("rental.falseLabel.reputationLoss", 3, 0, 100, "下层区顾客投诉假出租标签时扣除的声望点数。"), true);
                }
            }
            finally { if (changed) Write(records); }
        }
        private static string Sender(Complaint row) => string.IsNullOrEmpty(row.Name) ? ExpansionMod.L("ad_complaint_customer") : row.Name;
        private static void Queue(StoreClientManager manager)
        {
            var records = Read();
            if (!PlayerStore.HasInstance || StoreStation.Instance == null || records == null) return;
            int day = StoreStation.GetDayCounter();
            var active = NativeVisitTracker.Pending(manager);
            Dictionary<string, AdvertisingLedger.Receipt>? ads = null;
            foreach (var row in records)
            {
                if (row.Day > day || !row.NeedsVisit || row.Settled) continue;
                // The ad visit includes both grievances. Do not add a second
                // customer even if the native queue was full on the first try.
                if (row.CheckAd)
                {
                    ads ??= AdvertisingLedger.ReturnVisits();
                    if (ads == null || (ads.TryGetValue(row.Id, out var ad) && ad.JointVisit(row))) continue;
                }
                var key = NativeVisitTracker.Key(NativeVisitTracker.RentalComplaint, row.Id);
                if (active.Contains(key)) continue;
                var name = Sender(row);
                var client = new StoreClient { identifier=NativeVisitTracker.RentalComplaint, cooldown=0, displayName=name, spriteName=string.IsNullOrEmpty(row.Sprite) ? "maleScav2" : row.Sprite,
                    clientFaction = StoreClient.FACTION_LOWER, clientIntent=StoreClient.ClientIntent.DIALOGUE, dismissable=false };
                var first = new Dialogue();
                var ask = DialoguePages.Append(first, name, ExpansionMod.L("rental_fraud_visit", row.Price));
                var yes = new Dialogue().SetText("PLAYER", ExpansionMod.L("ad_complaint_refund", row.Price));
                var no = new Dialogue().SetText("PLAYER", ExpansionMod.L("ad_complaint_decline"));
                ask.AddChoice(DirectoryMaster.Item("$", true), "", "", yes, () => End(yes, client, row.Id, true),
                    () => PlayerStore.HasInstance && PlayerStore.Instance.CanPay(row.Price));
                ask.AddChoice(DirectoryMaster.Item("$", true), "", "", no, () => End(no, client, row.Id, false), null);
                client.mainDialogue=first;
                client.willAcceptItem = _ => false;
                ModHelper.SetClientSource(client, ExpansionMod.Id);
                client.CompleteClientCreation(false);
                if (NativeVisitTracker.TryQueue(manager, client, key)) active.Add(key);
            }
        }
        private static void End(Dialogue dialogue, StoreClient client, string id, bool pay)
        {
            if (!PlayerStore.HasInstance || StoreStation.Instance == null) return;
            var store = PlayerStore.Instance;
            if (!ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), client)) return;
            // A choice can outlive the quoted balance. Always end this non-dismissable
            // visit, but keep a failed refund due so the complaint can return.
            bool refunded = false;
            var records = Read();
            var row = records?.Find(c => c.Id == id);
            if (records != null && row != null && row.NeedsVisit && !row.Settled && row.Day <= StoreStation.GetDayCounter())
            {
                var ads = row.CheckAd ? AdvertisingLedger.ReturnVisits() : null;
                if (ads != null && ads.TryGetValue(row.Id, out var ad) && ad.JointVisit(row))
                    refunded = AdvertisingLedger.Resolve(client, id, pay) && pay;
                else if (!row.CheckAd || ads != null)
                {
                    row.Settled = true;
                    if (pay) refunded = CashCommit.TryPay(store, row.Price, (Key, Encode(records)));
                    else Write(records);
                }
            }
            dialogue.NextDialogue().Append(client.displayName, ExpansionMod.L(refunded ? "ad_complaint_refunded" : "ad_complaint_unresolved"))
                .SetEndAction(() =>
                {
                    if (PlayerStore.HasInstance && ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client))
                        DialogUIManager.Instance?.CurrentClientLeave(1f);
                });
        }
    }
}
