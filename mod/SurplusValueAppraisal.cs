using System;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class SurplusValueAppraisal
    {
        // This preview has no parent inventory and is never offered for sale.
        private sealed class Session
        {
            internal readonly StoreClient Client;
            internal readonly GameItem Hand;
            internal readonly Action Complete;
            internal int? Amount;
            internal Session(StoreClient client, GameItem hand, Action complete)
            { Client = client; Hand = hand; Complete = complete; }
        }
        private static Session? active;

        internal static GameItem? MakeHand()
        {
            var hand = DirectoryMaster.Item("hand", true);
            if (hand == null) return null;
            AppHandHelper.InitAppHandItem(hand);
            hand.ModifyTag("HAND_MATERIAL", tag => tag.SetString("CARBON_COMPOSITE"));
            hand.ModifyTag("HAND_INTERFACE", tag => tag.SetString("EMG_PLUS"));
            hand.ModifyTag("HAND_CONDITION", tag => tag.SetString("WEAR"));
            AppHandHelper.RefreshSpriteForMaterial(hand);
            int value = AppHandHelper.GetCorrectValue(hand);
            hand.unitBaseValue = value;
            hand.SetValue(value);
            return hand;
        }

        internal static void Reset()
        {
            var old = active;
            active = null;
            if (old == null) return;
            old.Client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
            var ui = InspectionUIManager.Instance;
            if (ui != null && ReferenceEquals(ui.currentInspectingItem, old.Hand)) ui.CloseUI();
            old.Hand.Destroy();
        }

        internal static void Configure(StoreClient client, Action complete)
        {
            client.AddBasicDialog();
            client.dismissable = false;
            client.OnDismiss += () =>
            {
                client.tryInterceptDismiss = null;
                if (ReferenceEquals(active?.Client, client)) Reset();
            };
            DialoguePages.Append(client.mainDialogue, client.displayName, SurplusValueText.L("estimate")).SetEndAction(() => Inspect(client, complete));
        }

        private static void Inspect(StoreClient client, Action complete)
        {
            if (!SurplusValueStory.IsCurrent(client) || active != null) return;
            client.tryInterceptDismiss = null;
            client.dismissable = false;
            var ui = InspectionUIManager.Instance;
            var hand = ui == null ? null : MakeHand();
            if (hand == null)
            {
                PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
                return;
            }
            active = new Session(client, hand, complete);
            client.clientIntent = StoreClient.ClientIntent.APPRAISAL_SERVICE;
            ui!.OnInspectItem(hand);
        }

        // Both the bell and the dismiss button consume this hook before OnDismiss.
        // A forced departure (e.g. loading a save) must not count as a player skip.
        private static void AllowSkip(StoreClient client, Action complete)
        {
            client.tryInterceptDismiss = () =>
            {
                if (!client.reported && SurplusValueStory.IsCurrent(client)) complete();
                return false; // Let vanilla dismiss Mia and honour the bell's call-next flag.
            };
            client.dismissable = true;
        }

        private static void OfferRetry(Dialogue reply, StoreClient client, Action complete)
        {
            AllowSkip(client, complete);
            reply.Append(client.displayName, SurplusValueText.L("estimate_retry"));
            bool Pending() => client.dismissable && SurplusValueStory.IsCurrent(client);
            void Choice(string key, Action action)
            {
                string label = SurplusValueText.L(key);
                var spoken = new Dialogue().SetText("PLAYER", label);
                spoken.SetEndAction(() => { if (Pending()) action(); });
                reply.AddChoice(DirectoryMaster.Item("$", true), label, "", spoken, null, Pending);
            }
            Choice("estimate_again", () => Inspect(client, complete));
            Choice("estimate_decline", () => PlayerStore.Instance.TryPlayerDismissCurrentClient(false));
        }

        // Keep vanilla parsing, inspection UI and estimate entry. Only the exact
        // detached preview bypasses the vanilla fee, XP, achievements and disposal.
        [HarmonyPatch(typeof(AppraisalServiceHelper), nameof(AppraisalServiceHelper.OnEstimate))]
        private static class EstimatePatch
        {
            private static bool Prefix(GameItem __0, int __1)
            {
                var s = active;
                if (s == null || !ReferenceEquals(s.Hand, __0)) return true;
                if (SurplusValueStory.IsCurrent(s.Client) && __1 >= 0 && !s.Amount.HasValue) s.Amount = __1;
                return false;
            }
        }

        // Do not let an unrelated item borrow Mia's temporary service intent.
        [HarmonyPatch(typeof(InspectionUIManager), nameof(InspectionUIManager.OnInspectItem))]
        private static class InspectPatch
        {
            private static bool Prefix(GameItem __0) =>
                active == null || ReferenceEquals(active.Hand, __0) || !SurplusValueStory.IsCurrent(active.Client);
        }

        [HarmonyPatch(typeof(InspectionUIManager), nameof(InspectionUIManager.CloseUI))]
        private static class ClosePatch
        {
            private static void Prefix(InspectionUIManager __instance, out Session? __state)
            {
                var s = active;
                // Another inspector can clear the preview before CloseUI runs.
                var item = __instance.currentInspectingItem;
                __state = s != null && ReferenceEquals(__instance, InspectionUIManager.Instance) &&
                    (item == null || ReferenceEquals(item, s.Hand)) ? s : null;
            }

            private static void Postfix(InspectionUIManager __instance, Session? __state)
            {
                var s = __state;
                if (s == null || !ReferenceEquals(active, s)) return;
                if (__instance.isEditingAppraisalField)
                {
                    __instance.isEditingAppraisalField = false;
                    StoreUIManager.Instance?.StopTyping();
                }
                Reset();
                var client = s.Client;
                if (!SurplusValueStory.IsCurrent(client)) return;
                var reply = new Dialogue();
                reply.SetPriority(Dialogue.IMPORTANT_PRIORITY);
                if (s.Amount is int amount)
                {
                    reply.Append(client.displayName, SurplusValueText.L("quote" + SurplusValueState.Reply(amount)))
                        .NextDialogue().Append(client.displayName, SurplusValueText.L("estimate_end"))
                        .SetEndAction(() =>
                        {
                            if (!SurplusValueStory.IsCurrent(client)) return;
                            s.Complete();
                            PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
                        });
                }
                else OfferRetry(reply, client, s.Complete);
                if (!DialogUIManager.Instance.StartDialogue(reply, false) && s.Amount.HasValue)
                    client.dismissable = true; // A higher priority event took over. Retry the visit later.
            }
        }
    }
}
