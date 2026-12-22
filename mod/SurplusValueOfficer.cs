using System;

namespace BraindanceExpansion
{
    internal static class SurplusValueOfficer
    {
        internal static StoreClient Create(string id, Func<GameItem, bool> fromSeller,
            Func<GameItem, bool> recognized, Action<bool> complete)
        {
            // Includes AddBasicCheck, the original purchase categories and budget,
            // CompleteClientCreation and CompleteSecClient. Do not register these twice.
            var client = StoreClientListStory.CreateOffDutyOfficier();
            client.identifier = id;
            client.CanReturn = client.CanReturnAsBuyer = false;
            client.mainDialogue = new Dialogue();
            client.mainDialogue.Append(client.displayName, ExpansionMod.L("sv_sec_case_greeting"));
            SurplusValueShopping.Farewell(client, "sv_sec");

            bool disclosed = false, answered = false, dismissed = false;
            bool Current() => !dismissed && PlayerStore.HasInstance &&
                ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client);
            client.OnDismiss += () =>
            {
                if (dismissed) return;
                dismissed = true;
                complete(disclosed);
            };

            void QuestionStarted()
            {
                if (!Current()) return;
                client.dismissable = false;
                client.tryInterceptDismiss = null;
                client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
                NegociationUIManager.Instance.RefreshUI();
            }
            void Answer(bool namedSeller)
            {
                if (answered || !Current()) return;
                answered = true;
                disclosed = namedSeller;
                if (namedSeller)
                {
                    PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
                    return;
                }

                // Same handoff as SecurityDialogOnContrabandOnCounter. Only the
                // original game decides what it seizes and how the customer leaves.
                client.clientIntent = StoreClient.ClientIntent.BUY;
                ContrabandHelper.StartInspection(0, true);
            }
            Dialogue Question(GameItem disc)
            {
                var start = new Dialogue();
                start.SetPriority(Dialogue.IMPORTANT_PRIORITY);
                start.SetStartAction(QuestionStarted);
                var menu = start.Append(client.displayName, SurplusValueText.L("sv_sec_disc"))
                    .NextDialogue().Append(client.displayName, SurplusValueText.L("sv_sec_source"));
                AddAnswers(menu, recognized(disc));
                return start;
            }
            Dialogue Choice(Dialogue menu, string key)
            {
                string label = SurplusValueText.L(key);
                var spoken = new Dialogue().SetText("PLAYER", label);
                spoken.SetPriority(Dialogue.IMPORTANT_PRIORITY);
                menu.AddChoice(DirectoryMaster.Item("$", true), label, "", spoken, null, Current);
                return spoken;
            }
            void AddAnswers(Dialogue menu, bool knowsVoice)
            {
                Choice(menu, "sv_sec_nails")
                    .NextDialogue().Append(client.displayName, SurplusValueText.L("sv_sec_before"))
                    .NextDialogue().Append("PLAYER", SurplusValueText.L("sv_sec_twice"))
                    .NextDialogue().Append(client.displayName, SurplusValueText.L("sv_sec_counter"))
                    .NextDialogue().Append(client.displayName, SurplusValueText.L("sv_sec_alarm"))
                    .SetEndAction(() => Answer(true));
                if (knowsVoice)
                {
                    var again = Choice(menu, "sv_sec_voice")
                        .NextDialogue().Append(client.displayName, SurplusValueText.L("sv_sec_name"))
                        .NextDialogue().Append("PLAYER", SurplusValueText.L("sv_sec_mia"))
                        .NextDialogue().Append(client.displayName, SurplusValueText.L("sv_sec_again"));
                    AddAnswers(again, false);
                }
                Choice(menu, "sv_sec_refuse")
                    .NextDialogue().Append(client.displayName, SurplusValueText.L("sv_sec_right"))
                    .NextDialogue().Append(client.displayName, SurplusValueText.L("sv_sec_inspect"))
                    .SetEndAction(() => Answer(false));
            }

            // CompleteSecClient appends the security check after ordinary item
            // callbacks (e.g. the scale). Keep those callbacks even for the story disc.
            Action<GameItem> Wrap(Action<GameItem> original)
            {
                var list = original.GetInvocationList();
                var security = (Action<GameItem>)list[list.Length - 1];
                void Check(GameItem item)
                {
                    if (!fromSeller(item))
                    {
                        security(item);
                        return;
                    }
                    if (Current() && client.dismissable)
                        DialogUIManager.Instance.StartDialogue(Question(item), false);
                }
                return (original - security) + Check;
            }
            client.onItemAddedToClient = Wrap(client.onItemAddedToClient);
            client.onItemAddedToWeighted = Wrap(client.onItemAddedToWeighted);
            client.OnItemAddedToShowcase = Wrap(client.OnItemAddedToShowcase);

            var arrival = client.OnArrival;
            client.OnArrival = () =>
            {
                // Run the native scan once, including its stolen-item rolls. It
                // prepares mainDialogue before StoreUIManager starts the greeting.
                arrival();
                if (client.dismissable || !Current()) return;
                var disc = ArrivalDisc(fromSeller);
                if (disc != null) client.mainDialogue = Question(disc);
            };
            return client;
        }

        private static GameItem? ArrivalDisc(Func<GameItem, bool> fromSeller)
        {
            GameItem? first = null;
            bool Check(GameGridInventory inventory)
            {
                foreach (var item in inventory.childItems)
                {
                    if (ContrabandHelper.IsContraband(item))
                    {
                        if (!fromSeller(item)) return false;
                        first ??= item;
                    }
                    else if (StolenHelper.IsStolenItem(item) && StolenHelper.GetFoundChance(item) >= 100)
                    {
                        // SecurityCheckCounter/DisplayCase set detected stolen goods to 100.
                        return false;
                    }
                }
                return true;
            }

            // Mixed violations retain the original inspection. Follow the same
            // front/back/showcase order as the officer when several discs qualify.
            var store = EmporiumEntry.Instance;
            return Check(store.frontInvinvElement) && Check(store.backInvinvElement) &&
                Check(store.showcaseElement) ? first : null;
        }

        internal static string? Text(string key, bool zh) => key switch
        {
            "sv_sec_yes" => zh ? "谢谢。祝你度过愉快的一天。" : "Thank you. Have a nice day.",
            "sv_sec_none" => zh ? "我想别的商店应该还开着。" : "I think the other shops are still open.",
            "sv_sec_disc" => zh ? "等一下。这张超梦盘有问题，给我看看。" : "Wait a minute. Something's wrong with that braindance. Let me see it.",
            "sv_sec_source" => zh ? "这是一张黑超梦。你从哪里得到的？" : "This is a black braindance. Where did you get it?",
            "sv_sec_nails" => zh ? "一个叫钉子的人卖给我的。" : "A man called Nails sold it to me.",
            "sv_sec_before" => zh ? "他以前来过吗？" : "Has he been here before?",
            "sv_sec_voice" => zh ? "我好像认识录制这个超梦的女人。" : "I think I know the woman who recorded this braindance.",
            "sv_sec_name" => zh ? "她叫什么名字？" : "What's her name?",
            "sv_sec_mia" => zh ? "米娅。她以前常来这里买东西。" : "Mia. She used to shop here quite often.",
            "sv_sec_again" => zh ? "我会记下这个名字。\n现在，告诉我是谁把盘卖给你的。" : "I'll write that down. Now tell me who sold you the disc.",
            "sv_sec_refuse" => zh ? "我不想回答。" : "I'd rather not answer.",
            "sv_sec_right" => zh ? "你有权不回答。" : "You have the right to remain silent.",
            "sv_sec_twice" => zh ? "来过两次。我想他还会再来。" : "Twice. I think he'll be back.",
            "sv_sec_counter" => zh ? "如果他再来，确保他带来的东西还留在柜台上。" : "If he comes back, make sure whatever he brings stays on the counter.",
            "sv_sec_alarm" => zh ? "然后按下柜台下面的报警按钮。" : "Then press the alarm button under the counter.",
            "sv_sec_inspect" => zh ? "现在请让开。我要进行全面检查。" : "Now step aside, please. I'm going to carry out a full inspection.",
            _ => null
        };
    }
}
