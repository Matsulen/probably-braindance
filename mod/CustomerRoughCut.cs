using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    // Like a native counter service, the work and its payment finish in one visit.
    // The forecast creates only a blueprint. A live visitor owns the puzzle seed.
    internal static class CustomerRoughCut
    {
        private static readonly Func<StoreClient> Factory = Create;

        internal static bool Registered =>
            StoreClientListDict.storeClientDict != null &&
            StoreClientListDict.storeClientDict.TryGetValue(BuybackRules.CutClientId, out var factory) &&
            ReferenceEquals(factory, Factory);

        internal static bool Register()
        {
            var directory = StoreClientListDict.storeClientDict;
            if (directory == null) return false;
            if (directory.TryGetValue(BuybackRules.CutClientId, out var found))
                return ReferenceEquals(found, Factory);
            directory.Add(BuybackRules.CutClientId, Factory);
            return true;
        }

        internal static void Unregister()
        {
            if (Registered) StoreClientListDict.storeClientDict.Remove(BuybackRules.CutClientId);
        }

        private static bool IsCutter(GameItem item) =>
            item != null && item.identifier == EditorServiceRules.RoughCutterId && RoughCutter.Find(item) != null;

        internal static bool HasCutter() =>
            EmporiumEntry.Instance?.GetAllOwnedItems(false, false).Exists(IsCutter) == true;

        private static StoreClient Create() => CreateVisitClient(BuybackRules.CutClientId,
            ExpansionMod.L("cut_client_name"), "maleLower4", null, "cut_client_offer",
            _ =>
            {
                int day = StoreStation.GetDayCounter();
                int grade = day < 15 ? UnityEngine.Random.Range(0, 4) :
                    BuybackRules.CutGrade(day, UnityEngine.Random.Range(0, 100));
                return (grade, BuybackRules.CutFee(grade, day), "", 0);
            });

        internal static StoreClient CreateVisitClient(string id, string name, string portrait, Action<StoreClient>? faction,
            string offerKey, Func<StoreClient, (int Grade, int Fee, string Theme, int Value)?> arrive)
        {
            var client = new StoreClient
            {
                identifier = id,
                displayName = name,
                spriteName = portrait,
                dismissable = true,
                clientIntent = StoreClient.ClientIntent.DIALOGUE
            };
            if (faction == null) StoreClientFactionSetup.InitLowerLevelCitizen(client);
            else faction(client);
            ModHelper.SetClientSource(client, ExpansionMod.Id);
            Visit? visit = null;
            client.OnArrival += () =>
            {
                if (visit != null || !PlayerStore.HasInstance || (faction == null && !Registered)) return;
                var terms = arrive(client);
                if (!terms.HasValue)
                {
                    client.mainDialogue = DialoguePages.Line(client.displayName, ExpansionMod.L("cut_client_leave"),
                        () =>
                        {
                            var store = PlayerStore.Instance;
                            if (ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), client))
                                store.DismissCurrentClient(callNextWhenPossible: false);
                        });
                    return;
                }
                var quote = terms.Value;
                string offer = faction == null ? ExpansionMod.L(offerKey, quote.Fee) :
                    ExpansionMod.L(offerKey, quote.Theme, quote.Value, quote.Fee);
                visit = new Visit(client, PlayerStore.Instance, quote.Grade, quote.Fee, offer);
                client.mainDialogue = visit.Offer();
            };
            client.OnDismiss += () => visit?.End();
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }

        // Native choice buttons occupy the player bubble area. Finish the setup
        // reminder before the customer's last page, which owns all choices.
        internal static Dialogue AppendOffer(Dialogue first, string customer, string quote, string? setup)
        {
            if (string.IsNullOrEmpty(setup)) return first.Append(customer, quote);
            var pages = DialoguePages.Split(quote);
            var page = first;
            for (int i = 0; i + 1 < pages.Length; i++)
                page = page.SetText(customer, pages[i]).NextDialogue();
            return page.Append("PLAYER", setup).NextDialogue()
                .SetText(customer, pages.Length == 0 ? quote : pages[pages.Length - 1]);
        }

        private sealed class Visit
        {
            private readonly Guid id = Guid.NewGuid();
            private readonly StoreClient client;
            private readonly PlayerStore store;
            private readonly int grade, cost, fee;
            private RoughCutter? running;
            private bool paid, dismissed;

            private readonly string offer;
            internal Visit(StoreClient client, PlayerStore store, int grade, int fee, string offer)
            {
                this.client = client;
                this.store = store;
                this.grade = grade;
                cost = RoughCutter.Cost(grade);
                this.fee = fee;
                this.offer = offer;
            }

            private bool Current() => !dismissed && PlayerStore.HasInstance &&
                ReferenceEquals(store, PlayerStore.Instance) &&
                ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), client);

            private bool CanWork() => !paid && Current() && TapeMarketRules.CreditFits(store.GetCash(), fee);

            internal void End()
            {
                // The native OnDismiss callback runs before currentClientInstance clears.
                dismissed = true;
                running?.EndForClient(id);
                running = null;
            }

            private void Leave()
            {
                if (Current()) store.DismissCurrentClient(callNextWhenPossible: false);
            }

            internal Dialogue Offer()
            {
                // Choice buttons are rechecked every 0.2 s. Only inspect these machines
                // in that hot path, so the player can install a chip or recharge in place.
                var machines = new List<RoughCutter>();
                var shop = EmporiumEntry.Instance;
                if (shop != null)
                    foreach (var item in shop.GetAllOwnedItems(false, false))
                        if (item?.identifier == EditorServiceRules.RoughCutterId &&
                            RoughCutter.Find(item) is RoughCutter cutter) machines.Add(cutter);
                RoughCutter? Ready(bool automatic = false)
                {
                    foreach (var cutter in machines)
                        if (cutter.ReadyForClient(cost, automatic)) return cutter;
                    return null;
                }

                var first = new Dialogue();
                var menu = AppendOffer(first, client.displayName, offer,
                    Ready() == null ? ExpansionMod.L("cut_client_blocked") : null);
                bool hasAutomatic = machines.Exists(cutter => cutter.HasAutoChip);
                void AddCutChoice(bool automatic, string labelKey)
                {
                    string acceptLabel = ExpansionMod.L(labelKey, cost);
                    var accept = new Dialogue().SetText("PLAYER", acceptLabel);
                    accept.NextDialogue().Append("PLAYER", ExpansionMod.L("cut_client_start")).SetEndAction(() =>
                    {
                        if (!CanWork() || running != null) return;
                        running = Ready(automatic);
                        bool started = running != null && running.OpenForClient(id, grade, CanWork, Reward, Resume, automatic);
                        // Automatic work completes synchronously; the manual panel invokes Resume on close.
                        if (automatic || !started) Resume();
                    });
                    menu.AddChoice(DirectoryMaster.Item("$", true), acceptLabel, ExpansionMod.L("cut_client_blocked"),
                        accept, client.OnIntroduced, () => CanWork() && running == null && Ready(automatic) != null);
                }
                AddCutChoice(false, hasAutomatic ? "cut_client_manual" : "cut_client_accept");
                if (hasAutomatic) AddCutChoice(true, "cut_client_auto");
                string declineLabel = ExpansionMod.L("cut_client_decline");
                var decline = new Dialogue().SetText("PLAYER", declineLabel);
                decline.NextDialogue().Append(client.displayName, ExpansionMod.L("cut_client_leave")).SetEndAction(Leave);
                menu.AddChoice(DirectoryMaster.Item("$", true), declineLabel, "", decline, client.OnIntroduced,
                    () => !paid && running == null && Current());
                return first;
            }

            private void Reward()
            {
                // DrawPowerSource has already succeeded. Use silent native credit so
                // a register sound failure cannot charge or pay for the same cut twice.
                paid = true;
                int before = store.GetCash();
                try { store.ModCash(fee, false); }
                catch (Exception) when (TapeMarketRules.CreditAcknowledged(before, store.GetCash(), fee)) { }
                try { EmporiumAudioPlayer.Instance?.PlayRegister(); }
                catch (Exception) { }
            }

            private void Resume()
            {
                running = null;
                if (RoughCutPanel.ClosingAll || !Current()) return;
                // Never reuse an executed end action. A cancelled job keeps its seed,
                // difficulty and fee and can be retried without billing the source.
                client.mainDialogue = paid
                    ? DialoguePages.Line(client.displayName, ExpansionMod.L("cut_client_paid", fee), Leave)
                    : Offer();
                DialogUIManager.Instance?.StartDialogue(client.mainDialogue, false);
            }
        }
    }
}
