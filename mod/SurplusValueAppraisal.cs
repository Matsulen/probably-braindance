using System;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class SurplusValueAppraisal
    {
        // The physical hand belongs to Mia, not the player. Keep it on the outer counter until settlement.
        private sealed class Session
        {
            internal readonly StoreClient Client;
            internal readonly GameItem Hand;
            internal readonly Action Complete;
            internal int? Amount;
            internal bool WindowOpen;
            internal bool ReplyStarted;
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
            if (old.Hand.parentInventory != null) old.Hand.parentInventory.Expel(old.Hand);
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
            DialoguePages.Append(client.mainDialogue, client.displayName, SurplusValueText.L("estimate"))
                .NextDialogue().Append(client.displayName, ExpansionMod.L("sv_mia_inspection_hand_hint")).SetEndAction(() => PlaceHand(client, complete));
        }

        private static void PlaceHand(StoreClient client, Action complete)
        {
            if (!SurplusValueStory.IsCurrent(client) || active != null) return;
            client.tryInterceptDismiss = null;
            client.dismissable = false;
            var front = EmporiumEntry.Instance?.frontInvinvElement;
            var hand = front == null ? null : MakeHand();
            if (hand == null)
            {
                PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
                return;
            }
            ModHelper.SetItemOwnerShip(hand, false);
            if (GraphUtils.TryAcceptAllMid(front!, hand, 1) != 0 || !ReferenceEquals(hand.parentInventory, front))
            {
                hand.Destroy();
                var retry = new Dialogue();
                OfferRetry(retry, client, complete);
                DialogUIManager.Instance?.StartDialogue(retry, false);
                return;
            }
            var session = new Session(client, hand, complete);
            active = session;
            client.clientIntent = StoreClient.ClientIntent.APPRAISAL_SERVICE;
            hand.activateDefault = true;
            hand.mayActivateSlotItemFunc = (item, _, __) => CanInspect(session, item);
            hand.canActivateSlotItemFunc = (item, _, __) => CanInspect(session, item);
            hand.onActivateSlotItemFunc = (item, _, __) =>
            {
                if (CanInspect(session, item)) InspectionUIManager.Instance?.OnInspectItem(item);
            };
            AllowSkip(client, complete);
            NegociationUIManager.Instance?.RefreshUI();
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
            Choice("estimate_again", () => PlaceHand(client, complete));
            Choice("estimate_decline", () => PlayerStore.Instance.TryPlayerDismissCurrentClient(false));
        }

        private static bool CanInspect(Session s, GameItem item) => ReferenceEquals(active, s) &&
            ReferenceEquals(s.Hand, item) && !s.Amount.HasValue && !s.ReplyStarted &&
            item.parentInventory != null && SurplusValueStory.IsCurrent(s.Client) &&
            ReferenceEquals(item.parentInventory, EmporiumEntry.Instance?.frontInvinvElement);

        [HarmonyPatch(typeof(GeneralHelper), nameof(GeneralHelper.MayInteractNonOwnedActivate))]
        private static class ActivateCommissionHand
        {
            private static void Postfix(GameItem __0, ref bool __result)
            {
                if (active is Session s && CanInspect(s, __0)) __result = true;
            }
        }

        // Prevent the exact customer-owned hand from being taken, sold, or moved into inventory.
        [HarmonyPatch(typeof(GameItem), nameof(GameItem.MayRemove))]
        private static class ProtectCommissionHand
        {
            private static void Postfix(GameItem __instance, ref bool __result)
            {
                if (__result && ReferenceEquals(active?.Hand, __instance)) __result = false;
            }
        }

        // Keep vanilla parsing, inspection UI and estimate entry. Only this exact
        // customer hand bypasses native appraisal fee, XP, achievement and disposal.
        [HarmonyPatch(typeof(AppraisalServiceHelper), nameof(AppraisalServiceHelper.OnEstimate))]
        private static class EstimatePatch
        {
            private static bool Prefix(GameItem __0, int __1)
            {
                var s = active;
                if (s == null || !ReferenceEquals(s.Hand, __0)) return true;
                if (s.WindowOpen && CanInspect(s, __0) && __1 >= 0) s.Amount = __1;
                return false;
            }
        }

        // Do not let an unrelated item borrow Mia's temporary service intent.
        [HarmonyPatch(typeof(InspectionUIManager), nameof(InspectionUIManager.OnInspectItem))]
        private static class InspectPatch
        {
            private static bool Prefix(GameItem __0)
            {
                var s = active;
                if (s == null || !SurplusValueStory.IsCurrent(s.Client)) return true;
                if (!CanInspect(s, __0)) return false;
                s.WindowOpen = true;
                return true;
            }
        }

        [HarmonyPatch(typeof(InspectionUIManager), nameof(InspectionUIManager.CloseUI))]
        private static class ClosePatch
        {
            private static void Prefix(InspectionUIManager __instance, out Session? __state)
            {
                var s = active;
                // Another inspector can clear the preview before CloseUI runs.
                var item = __instance.currentInspectingItem;
                __state = s != null && s.WindowOpen && ReferenceEquals(__instance, InspectionUIManager.Instance) &&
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
                s.WindowOpen = false;
                // ESC leaves the exact same hand and its interaction entry in place.
                if (!s.Amount.HasValue) return;
                if (s.ReplyStarted) return;
                s.ReplyStarted = true;
                var client = s.Client;
                if (!SurplusValueStory.IsCurrent(client)) return;
                var reply = new Dialogue();
                reply.SetPriority(Dialogue.IMPORTANT_PRIORITY);
                if (s.Amount is int amount)
                {
                    client.dismissable = false;
                    client.tryInterceptDismiss = null;
                    reply.Append(client.displayName, SurplusValueText.L("quote" + SurplusValueState.Reply(amount)))
                        .NextDialogue().Append(client.displayName, SurplusValueText.L("estimate_end"))
                        .SetEndAction(() =>
                        {
                            if (!SurplusValueStory.IsCurrent(client)) return;
                            s.Complete();
                            Reset();
                            PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
                        });
                }
                if (DialogUIManager.Instance == null || !DialogUIManager.Instance.StartDialogue(reply, false))
                {
                    // A higher-priority dialogue interrupted the answer; keep the same item and allow retry.
                    s.Amount = null;
                    s.ReplyStarted = false;
                    AllowSkip(client, s.Complete);
                }
            }
        }
    }
}
