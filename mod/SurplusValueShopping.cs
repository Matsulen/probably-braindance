using System;

namespace BraindanceExpansion
{
    internal static class SurplusValueShopping
    {
        internal static void Configure(StoreClient client, int scene, Action complete)
        {
            bool household = scene == 2;
            client.clientFaction = StoreClient.FACTION_LOWER;
            client.CanReturn = client.CanReturnAsBuyer = false;
            bool dismissed = false;
            client.OnDismiss += () =>
            {
                if (dismissed) return;
                dismissed = true;
                complete();
            };

            if (scene == 20)
            {
                client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
                client.dismissable = false;
                client.mainDialogue.SetPriority(Dialogue.IMPORTANT_PRIORITY);
                client.mainDialogue.Append(client.displayName, SurplusValueText.L("sv_shop_20_ask"))
                    .NextDialogue().Append(client.displayName, SurplusValueText.L("sv_shop_20_sister"))
                    .NextDialogue().Append(client.displayName, SurplusValueText.L("sv_shop_20_message"))
                    .NextDialogue().Append(client.displayName, SurplusValueText.L("sv_shop_20_thanks"))
                    .SetEndAction(() => Leave(client));
                return;
            }

            client.clientIntent = StoreClient.ClientIntent.BUY;
            client.dismissable = true;
            client.clientBuyingTagList.Add(household ? TypeHelper.HOUSEHOLD_GOOD : TypeHelper.FOOD);
            if (household) client.SetVariety();

            // Mia has a per-visit base budget. Her sister keeps the usual food buyer scaling.
            if (scene == 22)
                client.SetBudget(RNG.GetRandomInt(35, 50) + StoreStation.GetDayCounter() * 2);
            else
                client.SetBudget(scene == 1 ? 150 : 300);

            client.AddBasicDialog();
            string key = "sv_shop_" + scene;
            if (scene == 7) client.mainDialogue.SetPriority(Dialogue.IMPORTANT_PRIORITY);
            string greeting = scene == 3 ? SurplusValueText.L(key + "_a", client.GetBudget()) : SurplusValueText.L(key + "_a");
            var first = client.mainDialogue.Append(client.displayName, greeting);
            var second = first.NextDialogue().Append(client.displayName, SurplusValueText.L(key + "_b"));
            if (scene == 7)
            {
                JobOffer(client, second.NextDialogue().Append(client.displayName, SurplusValueText.L("sv_shop_7_c")));
                return;
            }
            Farewell(client, key, scene == 3, scene == 22);
        }

        private static bool Current(StoreClient client) => PlayerStore.HasInstance &&
            ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client);

        private static void Leave(StoreClient client)
        {
            if (Current(client)) PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
        }

        private static void JobOffer(StoreClient client, Dialogue menu)
        {
            client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
            client.dismissable = false;
            void StartShopping()
            {
                if (!Current(client)) return;
                client.clientIntent = StoreClient.ClientIntent.BUY;
                client.dismissable = true;
                NegociationUIManager.Instance.RefreshUI();
            }
            void Choice(string key, string reply)
            {
                string label = SurplusValueText.L(key);
                var spoken = new Dialogue().SetText("PLAYER", label);
                spoken.SetPriority(Dialogue.IMPORTANT_PRIORITY);
                spoken.NextDialogue().Append(client.displayName, SurplusValueText.L(reply))
                    .NextDialogue().Append(client.displayName, SurplusValueText.L("sv_shop_7_food"))
                    .SetEndAction(StartShopping);
                menu.AddChoice(DirectoryMaster.Item("$", true), label, "", spoken, null, () => Current(client));
            }
            Choice("sv_shop_7_ask", "sv_shop_7_job");
            Choice("sv_shop_7_luck", "sv_shop_7_dinner");
        }

        // Native BUY uses allDoneDialogue when the budget runs out. A buyer sent away
        // with money left takes the same exit through TryPlayerDismissCurrentClient.
        internal static void Farewell(StoreClient client, string key, bool twoMeals = false, bool sister = false)
        {
            int portions = 0;
            var goodbye = new Dialogue();
            string result = key + "_none";
            goodbye.SetPriority(Dialogue.IMPORTANT_PRIORITY);
            goodbye.ResolveOnStart(client.displayName, SurplusValueText.L(result), () =>
            {
                if (Current(client))
                {
                    client.dismissable = false;
                    client.tryInterceptDismiss = null;
                    client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
                    NegociationUIManager.Instance.RefreshUI();
                }
                return SurplusValueText.L(result);
            }, end =>
            {
                if (sister)
                {
                    end = end.NextDialogue().Append(client.displayName, SurplusValueText.L("sv_shop_22_ask"));
                    end = end.NextDialogue().Append(client.displayName, SurplusValueText.L("sv_shop_22_mia"));
                    end = end.NextDialogue().Append(client.displayName, SurplusValueText.L("sv_shop_22_missing"));
                }
                end.SetEndAction(() => Leave(client));
            });

            client.allDoneDialogue = goodbye;
            client.onItemBought += (item, price) =>
            {
                // The second argument is the sale price. Stacks count by units.
                if (portions >= (twoMeals ? 2 : 1)) return;
                portions += Math.Max(1, item.unitCount);
                result = twoMeals && portions == 1 ? "sv_shop_3_one" : key + "_yes";
            };
            client.tryInterceptDismiss = () => Current(client) && !client.reported &&
                DialogUIManager.Instance.StartDialogue(goodbye, true);
        }

        internal static string? Text(string key, bool zh) => key switch
        {
            "sv_shop_1_a" => zh ? "你好。我想买点吃的。" : "Hello. I'd like to buy something to eat.",
            "sv_shop_1_b" => zh ? "我刚上完十二个小时的班。\n快要饿死了。活着也太苦了" : "I just finished a twelve-hour shift. I'm starving. It's hard work just staying alive.",
            "sv_shop_1_yes" => zh ? "谢谢。我想我可以在回去的路上吃掉它。" : "Thank you. I think I'll eat it on the way home.",
            "sv_shop_1_none" => zh ? "好吧...没关系。我想配给站应该还开着。" : "Oh... That's all right. I think the ration station is still open.",
            "sv_shop_2_a" => zh ? "你这里有便宜一点的日用品吗？" : "Do you have any inexpensive household supplies?",
            "sv_shop_2_b" => zh ? "以前都是我姐姐买这些东西。\n自从我搬出来，我才知道一瓶洗涤剂要花多少钱。" : "My sister used to buy all these things. I had no idea how much a bottle of detergent cost until I moved out.",
            "sv_shop_2_yes" => zh ? "我叫米娅。谢谢你。我想我以后会经常来这里。" : "My name's Mia. Thank you. I think I'll be coming here often.",
            "sv_shop_2_none" => zh ? "如果你碰巧进了一些便宜的货，请替我留意一下。我叫米娅。" : "Please keep me in mind if you get anything cheaper. My name's Mia.",
            "sv_shop_3_a" => zh ? "我有{0}信用点。够买两份食物吗？\n我的同事杜安昨晚替我值了班。" : "I have {0} credits. Is that enough for two meals? My coworker Duan covered my shift last night.",
            "sv_shop_3_b" => zh ? "我答应请他吃午餐。现在我希望他不会太饿。" : "I promised to buy him lunch. Now I hope he's not too hungry.",
            "sv_shop_3_yes" => zh ? "这份给杜安。真有意思。\n我们出一次舱的津贴刚好够买两份午餐。" : "This one's for Duan. Funny. Our allowance for one spacewalk pays for exactly two lunches.",
            "sv_shop_3_one" => zh ? "这份给杜安。我想我可以等到下班再吃。" : "This one's for Duan. I think I can wait until the end of my shift.",
            "sv_shop_3_none" => zh ? "我应该先问过价钱再邀请他的。" : "I should have asked about the price before I invited him.",
            "sv_shop_7_a" => zh ? "我有个好消息。至少对我来说是个好消息。\n我不用卖掉我的机械手了。" : "I have good news. Well, good news for me. I don't have to sell my mechanical hand.",
            "sv_shop_7_b" => zh ? "我找到了一份录制超梦的工作。\n一次就能有1200信用点的报酬。" : "I got a job recording a braindance. They're paying 1,200 credits for just one session.",
            "sv_shop_7_c" => zh ? "杜安今天早上已经去了。\n他们给我安排了下午的时间。" : "Duan went this morning. They've scheduled me for this afternoon.",
            "sv_shop_7_ask" => zh ? "他们要你做什么？" : "What do they want you to do?",
            "sv_shop_7_job" => zh ? "好像只需要躺在一张床上。只要一个小时。\n真不可思议？我站着工作一个月也赚不到那么多。" : "Apparently, all I have to do is lie on a bed. Just for an hour. Can you believe it? I don't earn that much in a month on my feet.",
            "sv_shop_7_luck" => zh ? "祝你好运" : "Good luck.",
            "sv_shop_7_dinner" => zh ? "谢谢。我想我可以给自己买一顿真正的晚餐了。" : "Thank you. I think I can afford a proper dinner now.",
            "sv_shop_7_food" => zh
                ? "哦，对了，我忘了告诉你。我想多买点吃的，什么都可以。\n等杜安回来，我们得一起庆祝一下。我们都找到好工作了！"
                : "Oh, I almost forgot. I'd like some extra food. Anything will do.\nWhen Duan gets back, we'll celebrate. We both got good jobs!",
            "sv_shop_20_ask" => zh ? "你好。请问米娅今天来过吗？" : "Hello. Has Mia been here today?",
            "sv_shop_20_sister" => zh ? "我是她姐姐。我们约好在你店里见面，一起买些吃的。\n可是她没有来。" : "I'm her sister. We were supposed to meet here at your shop to buy some food together. But she didn't show up.",
            "sv_shop_20_message" => zh ? "她说她常来这里买东西。\n如果你见到她，请转告她，我在家里等她。" : "She told me she shops here often. If you see her, please tell her I'll be waiting for her at home.",
            "sv_shop_20_thanks" => zh ? "谢谢你。" : "Thank you.",
            "sv_shop_22_a" => zh ? "你好。你有吃的吗？" : "Hello. Do you have anything to eat?",
            "sv_shop_22_b" => zh ? "我想买两份。最好是可以放一段时间的那种。" : "I'd like two portions. Preferably something that will keep for a while.",
            "sv_shop_22_yes" => zh ? "谢谢你。" : "Thank you.",
            "sv_shop_22_none" => zh ? "没关系。我再去别的地方看看。" : "That's all right. I'll try somewhere else.",
            "sv_shop_22_ask" => zh ? "对了，上次我来找过我妹妹。" : "By the way, I was here looking for my little sister last time.",
            "sv_shop_22_mia" => zh ? "米娅。自从那天以后，你见过她吗？" : "Mia. Have you seen her since then?",
            "sv_shop_22_missing" => zh ? "她已经失踪很久了。" : "She's been missing for a long time.",
            _ => null
        };
    }
}
