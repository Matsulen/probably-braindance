using System;

namespace BraindanceExpansion
{
    internal static class SurplusValueReturn
    {
        internal const string HandTag = "braindance_expansion.surplus_value_original_v1";
        private const string GiftTag = "braindance_expansion.surplus_value_gift_v1";
        private const string CoreId = "system_capped_neural_core";

        internal static void Configure(StoreClient client, int scene, Guid handId, Guid giftId,
            Func<bool, bool> complete)
        {
            var first = client.mainDialogue = new Dialogue();
            bool finished = false;
            bool Current() => !finished && PlayerStore.HasInstance &&
                ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client);
            void Leave()
            {
                if (PlayerStore.HasInstance && ReferenceEquals(
                    PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client))
                    PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
            }
            Dialogue Say(Dialogue page, string key) =>
                DialoguePages.Append(page, client.displayName, SurplusValueText.L("sv_ret_" + key));
            void Choice(Dialogue menu, string key, Action<Dialogue> onSelect)
            {
                string label = SurplusValueText.L("sv_ret_" + key);
                var spoken = new Dialogue().SetText("PLAYER", label);
                bool picked = false;
                menu.AddChoice(DirectoryMaster.Item("$", true), label, "", spoken, () =>
                {
                    if (!Current() || picked) return;
                    picked = true;
                    onSelect(spoken.NextDialogue());
                }, () => Current() && !picked);
            }
            void End(Dialogue reply, string key, Func<bool> commit)
            {
                finished = true;
                Say(reply, commit() ? key : "later").SetEndAction(Leave);
            }

            if (scene == 31)
            {
                void Decline(Dialogue menu) => Choice(menu, "sorry", reply => End(reply, "bye", () => complete(false)));
                void Recognize(Dialogue page, GameItem hand)
                {
                    var offer = Say(page, "found");
                    Choice(offer, "give", reply => End(reply, "thanks", () => ReturnHand(handId, hand, complete)));
                    Decline(offer);
                }
                Choice(Say(first, "hello"), "ask", reply =>
                {
                    var menu = Say(reply, "work");
                    bool ready = false;
                    menu.SetStartAction(() =>
                    {
                        if (ready || !Current()) return;
                        ready = true;
                        // A player may already have set the hand down, including
                        // while Mia was telling her story. Never move it for them.
                        var hand = Original(handId);
                        if (hand != null && OnCounter(hand))
                        {
                            Recognize(menu.NextDialogue(), hand);
                            return;
                        }

                        Decline(menu);
                        if (handId == Guid.Empty) return;
                        void Placed(GameItem item)
                        {
                            if (!Current() || item == null || item.identifier != "hand" || !OnCounter(item)) return;
                            var ui = DialogUIManager.Instance;
                            if (ui == null || !ReferenceEquals(ui.GetCurrentDialog(), menu) ||
                                !ReferenceEquals(Original(handId), item)) return;

                            // Refreshing the same counter can fire this callback again.
                            // Only replace Mia's own question. Transfer on confirmation.
                            var found = new Dialogue();
                            Recognize(found, item);
                            ui.HideChoiceBubble();
                            if (ui.StartDialogue(found, true)) client.onItemAddedToCounters -= Placed;
                        }
                        client.onItemAddedToCounters += Placed;
                        client.OnDismiss += () => client.onItemAddedToCounters -= Placed;
                    });
                });
            }
            else if (scene == 32)
            {
                var goodbye = Say(first, "reward").NextDialogue();
                string thanks = SurplusValueText.L("sv_ret_accepted");
                goodbye.ResolveOnStart(client.displayName, thanks,
                    () => Current() && GiveCore(giftId, complete) ? thanks : SurplusValueText.L("sv_ret_retry"),
                    last => last.SetEndAction(Leave));
            }
            client.AddBasicDialog();
        }

        // Items already held by the player keep their original tag across the story rename.
        private static bool MatchesTag(GameItem item, string tag, string legacy, string expected)
        {
            var value = item.ReadTagString(tag);
            return (string.IsNullOrEmpty(value) ? item.ReadTagString(legacy) : value) == expected;
        }

        private static GameItem? Original(Guid id)
        {
            var shop = EmporiumEntry.Instance;
            if (shop == null || id == Guid.Empty) return null;
            string expected = id.ToString("N");
            GameItem? found = null;
            foreach (var item in shop.GetAllOwnedItems(false, true))
            {
                if (item == null || item.identifier != "hand" || !GeneralHelper.IsItemOwned(item) ||
                    !MatchesTag(item, HandTag, "braindance_expansion.first_hand_original_v1", expected)) continue;
                if (item.unitCount != 1 || (found != null && !ReferenceEquals(found, item))) return null;
                found = item;
            }
            return found;
        }

        private static bool OnCounter(GameItem hand)
        {
            var shop = EmporiumEntry.Instance;
            return shop != null && hand.parentInventory != null &&
                (ReferenceEquals(hand.parentInventory, shop.backInvinvElement) ||
                 ReferenceEquals(hand.parentInventory, shop.frontInvinvElement));
        }

        private static bool ReturnHand(Guid id, GameItem hand, Func<bool, bool> complete)
        {
            if (!ReferenceEquals(Original(id), hand) || !OnCounter(hand) || !hand.MayRemove() || hand.MaxNumRemove() < 1)
                return false;
            var counter = hand.parentInventory;
            if (!counter.Expel(hand)) return false;
            bool done = false;
            try
            {
                done = complete(true);
                return done;
            }
            finally
            {
                // Expel keeps the original grid transform. A rejected synchronous stage write
                // restores the very same hand to the cell it just occupied.
                if (done) hand.Destroy();
                else if (hand.parentInventory == null) counter.UncheckedAccept(hand);
            }
        }

        internal static bool IsGift(GameItem item, Guid giftId) => giftId != Guid.Empty && item != null &&
            item.identifier == CoreId && GeneralHelper.IsItemOwned(item) &&
            MatchesTag(item, GiftTag, "braindance_expansion.first_hand_gift_v1", giftId.ToString("N"));

        private static bool GiveCore(Guid giftId, Func<bool, bool> complete)
        {
            var shop = EmporiumEntry.Instance;
            var front = shop?.frontInvinvElement;
            if (shop == null || front == null || giftId == Guid.Empty) return false;
            bool Handoff(GameItem item)
            {
                if (!ReferenceEquals(item.parentInventory, front) || !IsGift(item, giftId) || !complete(true)) return false;
                SurplusValueStory.TrackCore(item);
                return true;
            }
            var existing = shop.GetAllOwnedItems(false, true).Find(item => IsGift(item, giftId));
            if (existing != null)
                return SafeOwnedPlacement.InSavedCustody(shop, existing) ? complete(true) : Handoff(existing);
            if (HiddenStashHelper.GetParkedItems().Exists(item => IsGift(item, giftId))) return complete(true);

            if (front.IsInsertLocked()) return false;
            var core = DirectoryMaster.Item(CoreId, true);
            if (core == null || core.identifier != CoreId)
            {
                core?.Destroy();
                return false;
            }
            core.ModifyTag(GiftTag, tag => { tag.SetEnabled(true); tag.SetString(giftId.ToString("N")); });
            // Same handoff as Wilde's card. The game discards unplaced items, so
            // leave the gift due unless the owned core actually reached the table.
            PlayerStore.Instance.AddDirectSellingItemToTableMiddle(core, true);
            return Handoff(core);
        }

        internal static string? Text(string key, bool zh) => key switch
        {
            "sv_ret_hello" => zh
                ? "你好。你还记得我吗？\n你这里有二手的机械手吗？我需要一只右手。\n我得等到重新开始工作以后才能付钱。"
                : "Hello. Do you remember me?\nDo you have any secondhand mechanical hands? I need a right hand. I won't be able to pay until I'm back at work.",
            "sv_ret_ask" => zh ? "你原来的那只呢？" : "What happened to your old one?",
            "sv_ret_work" => zh
                ? "还记得之前说的工作吗？他们是赤爪帮的人。\n一到现场他们就把它拆走了。\n我当时还以为录制结束以后，他们会还给我。\n我到的时候，杜安还在里面。他就躺在我旁边的那张床上。\n我们都被绑住了。\n他们在取他的器官。杜安还活着。\n负责录制的人让他们把灯调亮一些。\n他说这样什么也看不清。\n后来治安部的人解救了我们...但是杜安已经死了。\n我也差点被带上那张解剖床。\n对不起。我是来买东西的。你这里有我能用的吗？"
                : "Remember that job I told you about? They were Red Claws. They took it off as soon as I got there. I thought they'd give it back after the recording.\nDuan was still there when I arrived. He was lying on the bed next to mine. We were both strapped down.\nThey were taking his organs. Duan was alive. The man doing the recording asked them to turn the lights up. He said he couldn't see a thing.\nSecurity rescued us later... but Duan was already dead. I almost ended up on that table myself.\nI'm sorry. I came here to buy something. Do you have anything I could use?",
            "sv_ret_show" => zh ? "把机械手放在柜台上" : "Put the mechanical hand on the counter.",
            "sv_ret_wait" => zh ? "我可以在这里等一会儿。" : "I can wait a moment.",
            "sv_ret_found" => zh ? "等一下。这是我的机械手！你在哪里找到它的？" : "Wait. That's my hand!\nWhere did you find it?",
            "sv_ret_give" => zh ? "有人把它卖给了我。拿去吧，它是你的。" : "Someone sold it to me. Take it. It's yours.",
            "sv_ret_thanks" => zh ? "你是说，我不用付钱？\n谢谢你。我想我明天就可以回去工作了。" : "You mean I don't have to pay?\nThank you. I think I can go back to work tomorrow.",
            "sv_ret_sorry" => zh ? "抱歉，我帮不了你。" : "I'm sorry. I can't help you.",
            "sv_ret_bye" => zh ? "我明白了。谢谢你听我说这些。" : "I understand. Thank you for listening.",
            "sv_ret_reward" => zh
                ? "我昨天和其他人清理了一台旧的装卸机。\n我悄悄把拆出来的零件带出来了。\n这种核心不常见，也卖不掉。\n所以我想把它送给你作为回礼。"
                : "We cleaned out an old loader yesterday. I managed to sneak some parts out.\nYou don't see these cores very often. I can't sell it, either.\nSo I'd like you to have it, as a thank you.",
            "sv_ret_take" => zh ? "收下模组" : "Take the module.",
            "sv_ret_accepted" => zh ? "我很高兴你能用得上它。再见。" : "I'm glad you can use it. Goodbye.",
            "sv_ret_keep" => zh ? "留着吧，米娅。" : "Keep it, Mia.",
            "sv_ret_kept" => zh ? "好吧。那么，至少让我再说一次谢谢。" : "All right. At least let me thank you again.",
            "sv_ret_later" => zh ? "那我改天再来看看吧。" : "I'll try again another day.",
            "sv_ret_retry" => zh ? "我改天再拿来。" : "I'll bring it back another day.",
            _ => null
        };
    }
}
