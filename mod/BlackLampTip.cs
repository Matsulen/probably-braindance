using System;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class BlackLampTip
    {
        internal const string ClientId = "braindance_expansion.black_lamp_tip";
        private const string SalesKey = "black_lamp_tip_ordinary_sales";
        private const string ToldKey = "black_lamp_tip_told";
        private static readonly Func<StoreClient> Factory = Create;
        private static bool enabled;

        private static int SalesNeeded => Balance.Int("supply.black_lamp_tip_sales", 3, 1, 1000, "暗灯引导需要完成的普通超梦成交数");
        private static int ReputationNeeded => Balance.Int("supply.black_lamp_tip_reputation", 10, 0, 200, "暗灯引导所需的黑市声望");

        internal static void Enable()
        {
            if (enabled) return;
            enabled = true;
            ModHook.OnGenerateCustomerNormal += Queue;
            ModHook.OnGameLoadedLate += RegisterOnLoad;
            ModHook.OnNewGameStarted += RegisterOnNew;
            Register();
        }

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnGenerateCustomerNormal -= Queue;
            ModHook.OnGameLoadedLate -= RegisterOnLoad;
            ModHook.OnNewGameStarted -= RegisterOnNew;
            var directory = StoreClientListDict.storeClientDict;
            if (directory?.TryGetValue(ClientId, out var found) == true && ReferenceEquals(found, Factory))
                directory.Remove(ClientId);
        }

        private static void RegisterOnLoad() => Register();
        private static void RegisterOnNew(string _) => Register();
        private static bool Register()
        {
            var directory = StoreClientListDict.storeClientDict;
            if (!enabled || directory == null) return false;
            if (directory.TryGetValue(ClientId, out var found)) return ReferenceEquals(found, Factory);
            directory.Add(ClientId, Factory);
            return true;
        }

        internal static bool Counts(Tape? tape, int price) =>
            price > 0 && tape?.Role == TapeRole.Finished && !tape.Content.IsBlack &&
            !tape.Content.IsRental && !tape.Content.IsEffectivelyContraband;

        internal static bool Qualified(int sales, double reputation, bool told, bool metSupplier) =>
            !told && !metSupplier && sales >= SalesNeeded && reputation >= ReputationNeeded;

        private static int Read(string key) => ModHelper.GetModDataInt(ExpansionMod.Id, key, 0);
        private static void Write(string key, int value) => ModHelper.SetModDataInt(ExpansionMod.Id, key, value);
        private static bool AlreadyKnows => Read(ToldKey) > 0 || DarkLampVisitCooldown.LastVisit(BlackLampRules.SupplierId) > 0;

        [HarmonyPatch(typeof(SoldItem), nameof(SoldItem.TrackItem), new[] { typeof(GameItem), typeof(StoreClient), typeof(int) })]
        private static class PaidSale
        {
            private static void Postfix(GameItem __0, StoreClient __1, int __2)
            {
                if (!enabled || !PlayerStore.HasInstance || __0 == null || __1 == null || __2 <= 0 ||
                    (__0.identifier != ExpansionMod.MasterId && __0.identifier != ExpansionMod.CarrierId) ||
                    ContrabandHelper.IsContraband(__0) || AlreadyKnows) return;
                int count = Read(SalesKey);
                if (count < SalesNeeded && Counts(ExpansionMod.ReadTape(__0), __2)) Write(SalesKey, Math.Max(0, count) + 1);
            }
        }

        private static void Queue(StoreClientManager manager)
        {
            if (!enabled || !PlayerStore.HasInstance || StoreStation.Instance == null) return;
            var store = PlayerStore.Instance;
            if (!ReferenceEquals(store.storeClientManager, manager) || store.storeState != PlayerStore.StoreState.MORNING ||
                store.storeReputations == null || manager.GetClientStack().Exists(c => c.identifier == ClientId) ||
                store.currentClientInstance?.GetClientBlueprint()?.identifier == ClientId) return;
            var reputation = StoreReputation.GetStoreReputation(StoreClient.FACTION_CRIME)?.GetReputationExact() ?? 0;
            if (!Qualified(Read(SalesKey), reputation, Read(ToldKey) > 0,
                DarkLampVisitCooldown.LastVisit(BlackLampRules.SupplierId) > 0) || !Register()) return;
            manager.TryAddClient(Factory(), noDuplicate: true);
        }

        private static StoreClient Create()
        {
            var client = new StoreClient
            {
                identifier = ClientId,
                displayName = ExpansionMod.L("black_lamp_tip_name"),
                spriteName = "maleBM3",
                clientIntent = StoreClient.ClientIntent.DIALOGUE,
                dismissable = true
            };
            StoreClientFactionSetup.InitBlackMarket(client);
            ModHelper.SetClientSource(client, ExpansionMod.Id);
            client.mainDialogue = DialoguePages.Line(client.displayName, ExpansionMod.L("black_lamp_tip_dialogue"), () =>
            {
                if (!enabled || !PlayerStore.HasInstance ||
                    !ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client)) return;
                Write(ToldKey, 1);
                PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
            });
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }
    }
}
