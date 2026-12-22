using System;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    internal static class StreetRecordings
    {
        private const string OrdersKey = "sign_recordings_v1";
        private const string DeliveryId = "braindance_expansion.sign_recording_delivery";
        private static readonly Func<StoreClient> DeliveryFactory = CreateDelivery;
        private static ModLog? log;
        private static int queuedDay = -1;
        private static bool busy, enabled, warned;
        private static bool Active => enabled && ActorAppointments.Active;

        internal static void Enable(ModLog? modLog)
        {
            enabled = true;
            log = modLog;
            Reset();
            ModHook.OnNewGameStarted += ResetNew;
            ModHook.OnGameLoadedInit += Reset;
            ModHook.OnGenerateCustomerVeryLate += QueueDelivery;
        }

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnNewGameStarted -= ResetNew;
            ModHook.OnGameLoadedInit -= Reset;
            ModHook.OnGenerateCustomerVeryLate -= QueueDelivery;
            var directory = StoreClientListDict.storeClientDict;
            if (directory != null && directory.TryGetValue(DeliveryId, out var factory) &&
                ReferenceEquals(factory, DeliveryFactory)) directory.Remove(DeliveryId);
            log = null;
        }

        private static void ResetNew(string _) => Reset();
        private static void Reset() { queuedDay = -1; busy = warned = false; }
        private static string Text(string key, params object[] args) => ExpansionMod.L("street_recording_" + key, args);
        private static string Stored() => ModHelper.GetModData(ExpansionMod.Id, OrdersKey, "");
        private static bool Read(out List<StreetOrder> orders)
        {
            if (StreetOrder.TryRead(Stored(), out orders)) return true;
            if (!warned) log?.Warning("Unknown street recording order format. Saved orders left intact.");
            warned = true;
            return false;
        }

        private static bool Write(List<StreetOrder> orders)
        {
            string value = StreetOrder.Write(orders);
            if (value.Length == 0) ModHelper.RemoveModData(ExpansionMod.Id, OrdersKey);
            else ModHelper.SetModData(ExpansionMod.Id, OrdersKey, value);
            return Stored() == value;
        }

        private static bool Current(StoreClient client) => Active && !busy &&
            ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client);

        private static StoreClient Resident(string portrait, bool returning)
        {
            var client = new StoreClient
            {
                identifier = returning ? DeliveryId : BuybackRules.SupplierId,
                displayName = Text(returning ? "delivery_name" : "name"),
                spriteName = portrait,
                dismissable = true,
                clientIntent = returning ? StoreClient.ClientIntent.DIALOGUE : StoreClient.ClientIntent.SELL
            };
            if (!returning) client.attractedItemId = BuybackRules.SignId;
            StoreClientFactionSetup.InitLowerLevelCitizen(client);
            ModHelper.SetClientSource(client, ExpansionMod.Id);
            return client;
        }

        private static int Roll(int max) => UnityEngine.Random.Range(0, max);

        internal static StoreClient? Offer()
        {
            if (!Active || busy || !StreetOrder.IsCommission(Roll(100), StoreStation.GetDayCounter()) || !RegisterDelivery() ||
                !Read(out var pending) || pending.Any(order => order.Due > StoreStation.GetDayCounter()) ||
                !ConfirmedThemeRules.TrySelectDistinct(ConfirmedThemeCatalog.Street(), 3, Roll, out var choices))
                return null;

            string portrait = SpriteDict.GetRandomLowerLevelSpriteName();
            if (string.IsNullOrEmpty(portrait) || portrait == "default") return null;
            var client = Resident(portrait, false);
            client.mainDialogue = new Dialogue();
            var menu = DialoguePages.Append(client.mainDialogue, client.displayName, Text("offer"));
            bool answered = false;
            int today = StoreStation.GetDayCounter();
            bool Open() => !answered && Current(client) && StoreStation.GetDayCounter() == today;
            foreach (var theme in choices)
            {
                string extra = StreetOrder.RollExtra(ConfirmedThemeCatalog.StreetExtras(theme.Id), Roll);
                int fee = StreetOrder.Fee(theme.FixedBase, extra);
                string label = Text("quote", ExpansionMod.L("primary_theme_" + theme.Id), fee);
                var spoken = new Dialogue().SetText("PLAYER", label);
                var reply = spoken.NextDialogue().SetText(client.displayName, "");
                menu.AddChoice(DirectoryMaster.Item("$", true), label, "", spoken, () =>
                {
                    if (!Open()) return;
                    answered = true;
                    bool paid = Accept(client, today, theme, fee, extra);
                    ActorAppointments.LeaveAfterFinalPage(DialoguePages.Append(reply, client.displayName,
                        Text(paid ? "accept" : "failed")), client);
                    if (paid) client.OnIntroduced();
                }, () => Open() && PlayerStore.Instance.CanPay(fee));
            }
            var decline = new Dialogue().SetText("PLAYER", Text("decline"));
            ActorAppointments.LeaveAfterFinalPage(decline.NextDialogue().Append(client.displayName, Text("leave")), client);
            menu.AddChoice(DirectoryMaster.Item("$", true), Text("decline"), "", decline, () =>
            {
                if (!Open()) return;
                answered = true;
                client.OnIntroduced();
            }, Open);
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }

        private static bool Accept(StoreClient client, int today, PrimaryDefinition theme, int fee, string extra)
        {
            if (!Current(client) || today != StoreStation.GetDayCounter() || !PlayerStore.Instance.CanPay(fee) ||
                !Read(out var orders) || orders.Any(order => order.Due > today) ||
                !ConfirmedThemeCatalog.IsStreet(theme)) return false;
            var store = PlayerStore.Instance;
            var order = StreetOrder.Accept(Guid.NewGuid(), today, theme, client.spriteName, store.GetCash(), fee, extra);
            if (order == null) return false;
            busy = true;
            try
            {
                orders.Add(order);
                return CashCommit.TryPay(store, fee, (OrdersKey, StreetOrder.Write(orders)));
            }
            finally { busy = false; }
        }

        private static bool RegisterDelivery()
        {
            var clients = StoreClientListDict.storeClientDict;
            if (clients == null) return false;
            if (clients.TryGetValue(DeliveryId, out var factory)) return ReferenceEquals(factory, DeliveryFactory);
            clients.Add(DeliveryId, DeliveryFactory);
            return true;
        }

        private static StreetOrder? Next(List<StreetOrder> orders, int day) =>
            orders.FirstOrDefault(order => order.Due <= day && ConfirmedThemeCatalog.Find(order.Theme)?.LegalOrdinary == true);

        private static void QueueDelivery(StoreClientManager manager)
        {
            if (!Active || busy || manager == null || queuedDay == StoreStation.GetDayCounter() ||
                !Read(out var orders) || orders.Count == 0 || !RegisterDelivery() ||
                PlayerStore.Instance.currentClientInstance?.GetClientBlueprint()?.identifier == DeliveryId ||
                manager.GetClientStack().Exists(c => c?.identifier == DeliveryId)) return;
            int today = StoreStation.GetDayCounter();
            var shop = EmporiumEntry.Instance;
            var order = Next(orders, today);
            while (order != null && shop != null && ActorAppointments.FindPresentMaster(shop, order.Id, out bool front) && !front)
            {
                orders.Remove(order);
                if (!Write(orders)) return;
                order = Next(orders, today);
            }
            if (order == null) return;
            manager.TryAddClient(BuildDelivery(order), noDuplicate: true);
            if (manager.GetClientStack().Exists(c => c?.identifier == DeliveryId)) queuedDay = today;
        }

        private static StoreClient CreateDelivery() =>
            BuildDelivery(Active && Read(out var orders) ? Next(orders, StoreStation.GetDayCounter()) : null);

        private static StoreClient BuildDelivery(StreetOrder? order)
        {
            var client = Resident(order?.Portrait ?? "maleLower4", true);
            client.mainDialogue = new Dialogue();
            var greeting = client.mainDialogue.Append(client.displayName, order == null ? Text("leave") :
                Text("return", ExpansionMod.L("primary_theme_" + order.Theme)));
            if (order == null) ActorAppointments.LeaveAfterFinalPage(greeting, client);
            else
            {
                string handover = Text("handover");
                greeting.NextDialogue().ResolveOnStart(client.displayName, handover, () =>
                {
                    if (!Current(client)) return handover;
                    var result = Handover(order);
                    if (result == ActorAppointments.Delivery.Ready) return handover;
                    return result == ActorAppointments.Delivery.Collected ?
                        ExpansionMod.L("actor_delivery_already_collected") : Text("full");
                }, last => ActorAppointments.LeaveAfterFinalPage(last, client));
            }
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }

        private static ActorAppointments.Delivery Handover(StreetOrder expected)
        {
            if (!Read(out var orders)) return ActorAppointments.Delivery.Pending;
            int today = StoreStation.GetDayCounter();
            var order = Next(orders, today);
            if (order == null || order.Id != expected.Id) return ActorAppointments.Delivery.Collected;
            return ActorAppointments.PlacePaidMaster(order.Id,
                () => order.BuildDelivery(today, ConfirmedThemeCatalog.Find(order.Theme), TrialTuning.StarterComplexity),
                () => Collected(order.Id));
        }

        private static void Collected(Guid id)
        {
            if (Active && Read(out var orders) && orders.RemoveAll(order => order.Id == id) == 1)
                Write(orders);
        }
    }
}
