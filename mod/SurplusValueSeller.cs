using System;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class SurplusValueSeller
    {
        internal static void Configure(StoreClient client, int scene, bool informed, bool discount,
            Action<bool> leave, Action captured, bool stopped, Action onStopped)
        {
            client.clientIntent = StoreClient.ClientIntent.SELL;
            client.dismissable = true;
            client.arrestable = false;
            client.AddBasicDialog();
            bool resolved = false, attempted = false, listed = false, accepted = false;
            bool Current() => !resolved && PlayerStore.HasInstance &&
                ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client);
            void Dismiss()
            {
                if (Current()) PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
            }

            // The arrest callback precedes the ordinary dismissal. Only one of the
            // two outcomes may advance the visit, even when the alarm is interrupted.
            client.onCaptureAction += () =>
            {
                if (!Current()) return;
                resolved = true;
                if (scene == 12 && stopped)
                {
                    // Preserve the native officer's reply and arrest completion action.
                    client.customOnArrestDialogue = StoreClientDialogList.ClientArrestDialogCriminal()
                        .SetText("CLIENT", SurplusValueText.L("sv_nail_arrest"));
                }
                captured();
            };
            client.OnDismiss += () =>
            {
                if (resolved) return;
                resolved = true;
                if (!listed && (attempted || scene == 8 || scene == 9)) return;
                // The shutter also invokes OnDismiss, after EndDay closes the shop.
                // Preserve the second alarm without offering the deal again.
                if (PlayerStore.HasInstance && PlayerStore.Instance.storeState == PlayerStore.StoreState.CLOSED &&
                    (!listed || (scene == 12 && stopped && !accepted && !client.reported))) return;
                leave(accepted);
            };

            void ListStock()
            {
                if (attempted || !Current() || client.reported) return;
                attempted = true;
                int off = scene == 9 ? 30 : scene == 21 && discount ? 50 : 0;
                listed = PlaceBatch(client, scene, off);
                client.arrestable = listed;
            }
            void OpenSale()
            {
                ListStock();
                if (!Current() || client.reported) return;
                // Dismiss only at the end of a page. The native dialogue manager
                // still needs its current page after a start action returns.
                if (listed) client.OnIntroduced();
                else Dismiss();
            }

            var first = client.mainDialogue;
            if (scene == 8 || scene == 9 || scene == 21)
                SetFarewell(client, scene, Current, Dismiss);
            switch (scene)
            {
                case 8:
                    first.Append(SurplusValueText.L("sv_nail_gang"), SurplusValueText.L("sv_nail_8"))
                        .SetEndAction(OpenSale);
                    break;
                case 9:
                    var hand = first.Append(client.displayName, SurplusValueText.L("sv_nail_9")).NextDialogue();
                    hand.SetStartAction(ListStock);
                    hand.Append(client.displayName, SurplusValueText.L("sv_nail_hand")).SetEndAction(OpenSale);
                    break;
                case 12:
                    var offer = DialoguePages.Append(first, client.displayName, SurplusValueText.L("sv_nail_12"));
                    if (informed && !stopped)
                        offer = DialoguePages.Append(offer.NextDialogue(), "PLAYER", SurplusValueText.L("sv_nail_remember"));
                    offer.SetEndAction(OpenSale);
                    if (stopped) break;

                    // PlayerStore consumes this callback before calling it. Let the
                    // second press run the original alarm, evidence and arrest checks.
                    client.tryInterceptReport = () =>
                    {
                        if (!Current() || !listed || !client.IsSellingContraband()) return false;
                        var talk = new Dialogue();
                        talk.SetPriority(Dialogue.IMPORTANT_PRIORITY);
                        var terms = DialoguePages.Append(talk, client.displayName, SurplusValueText.L("sv_nail_wait"));
                        AddChoice(terms, "sv_nail_accept", Current).NextDialogue()
                            .Append(client.displayName, SurplusValueText.L("sv_nail_promise"))
                            .SetEndAction(() =>
                            {
                                if (!Current() || client.reported) return;
                                accepted = true;
                                Dismiss();
                            });
                        AddChoice(terms, "sv_nail_continue", Current);
                        if (!DialogUIManager.Instance.StartDialogue(talk, true)) return false;
                        stopped = true;
                        onStopped();
                        return true;
                    };
                    break;
                case 21:
                    DialoguePages.Append(first, client.displayName, SurplusValueText.L(discount ? "sv_nail_half" : "sv_nail_21"))
                        .SetEndAction(OpenSale);
                    break;
                case 23:
                    first.Append(client.displayName, SurplusValueText.L("sv_nail_23")).SetEndAction(OpenSale);
                    break;
            }
        }

        private static Dialogue AddChoice(Dialogue menu, string key, Func<bool> current)
        {
            string label = SurplusValueText.L(key);
            var spoken = new Dialogue().SetText("PLAYER", label);
            menu.AddChoice(DirectoryMaster.Item("$", true), label, "", spoken, null, current);
            return spoken;
        }

        private static void SetFarewell(StoreClient client, int scene, Func<bool> current, Action dismiss)
        {
            string key = "sv_nail_" + scene;
            var goodbye = new Dialogue();
            goodbye.SetPriority(Dialogue.IMPORTANT_PRIORITY);
            goodbye.Append(client.displayName, SurplusValueText.L(key + "_none")).SetEndAction(dismiss);
            goodbye.SetStartAction(() =>
            {
                client.dismissable = false;
                client.tryInterceptDismiss = null;
            });
            client.allDoneDialogue = goodbye;
            bool sold = false;
            client.onItemSold += (item, price) =>
            {
                if (sold) return;
                sold = true;
                Offers.Remove(client);
                client.isOfferWholesale = false;
                var sale = new Dialogue();
                sale.SetPriority(Dialogue.IMPORTANT_PRIORITY);
                DialoguePages.Append(sale, client.displayName, SurplusValueText.L(key + "_yes")).SetEndAction(dismiss);
                sale.SetStartAction(goodbye.startAction);
                client.allDoneDialogue = sale;
            };
            client.tryInterceptDismiss = () => current() && !client.reported &&
                DialogUIManager.Instance.StartDialogue(client.allDoneDialogue, true);
        }

        private static int Roll(int count) => UnityEngine.Random.Range(0, count);

        internal static GameItem? Disc(PrimaryDefinition? theme)
        {
            if (theme == null) return null;
            var item = ModHelper.SpawnItem(ExpansionMod.MasterId);
            if (item == null) return null;
            var raw = ExpansionMod.ReadTape(item);
            if (raw?.Role == TapeRole.Raw)
            {
                var tape = theme.CreateFinished(raw.Instance, Guid.NewGuid(), raw.Complexity,
                    theme.SampleBase(Roll(theme.SamplingCount)), SupplyBalance.RollTraits(FinishedSupplier.BlackLamp, Roll, StoreStation.GetDayCounter()));
                if (tape != null && BlackLampRules.IsBlackOffer(tape))
                {
                    ExpansionMod.WriteTape(item, tape);
                    if (ContrabandHelper.IsContraband(item)) return item;
                }
            }
            item.Destroy();
            return null;
        }

        private static PrimaryDefinition FirstTheme(int scene, PrimaryDefinition[] pool, Func<int, int> roll)
        {
            if (scene != 12) return pool[roll(pool.Length)];
            var evidence = pool.Where(t => t.OriginalContrabandLevel >= 2).ToArray();
            if (evidence.Length > 0) return evidence[roll(evidence.Length)];

            // StoreClient.IsSellingContraband only recognizes serious contraband.
            // A player may configure every black theme as minor. Raise just this
            // recording to the minimum reportable level, never the shared catalog.
            SurplusValueStory.WarnEvidenceFallback();
            var t = pool[roll(pool.Length)];
            return new PrimaryDefinition(t.Id, t.LabelZh, t.IsBlack, 2, t.FixedBase, t.Min, t.Max, t.Step);
        }

        private static GameItem[] Pair(int scene)
        {
            var pool = ConfirmedThemeCatalog.Black().Where(t => t.OriginalContrabandLevel > 0 &&
                (scene != 8 || t.Id != "torture" && t.Id != "near-death-experience")).ToArray();
            if (pool.Length == 0) return Array.Empty<GameItem>();
            var first = FirstTheme(scene, pool, Roll);
            var others = pool.Length == 1 ? pool : pool.Where(t => t.Id != first.Id).ToArray();
            var a = Disc(first);
            if (a == null) return Array.Empty<GameItem>();
            var b = Disc(others[Roll(others.Length)]);
            if (b != null) return new[] { a, b };
            a.Destroy();
            return Array.Empty<GameItem>();
        }

        private static bool PlaceBatch(StoreClient client, int scene, int off)
        {
            var items = scene == 9 ? SurplusValueStory.SecondBatch() : Pair(scene);
            if (items.Length != (scene == 9 ? 3 : 2))
            {
                foreach (var item in items) item?.Destroy();
                return false;
            }
            for (int i = 0; i < items.Length; i++)
            {
                if (PlayerStore.Instance.TryAddDirectSellingItemToTable(items[i], isOwend: false, isStolen: false)) continue;
                // The game destroys the rejected item. The rest have not been submitted.
                for (int j = i + 1; j < items.Length; j++) items[j].Destroy();
                return false;
            }
            if (scene == 12 && !client.IsSellingContraband()) return false;
            if (scene == 8 || scene == 9) SurplusValueStory.CommitBatch(scene, items);
            if (off > 0)
            {
                Offers.Add(client, new Offer(items, off));
                RefreshOffer(client);
            }
            return true;
        }

        private sealed class Offer
        {
            internal readonly GameItem[] Items;
            internal readonly int Discount;
            internal Offer(GameItem[] items, int discount) { Items = items; Discount = discount; }
        }

        private static readonly ConditionalWeakTable<StoreClient, Offer> Offers = new ConditionalWeakTable<StoreClient, Offer>();

        // Native wholesale totals both customer grids but not held stock. Never
        // discount a partial batch or a different set of items at confirmation.
        private static bool RefreshOffer(StoreClient? client)
        {
            if (client == null || !Offers.TryGetValue(client, out var offer)) return true;
            client.isOfferWholesale = false;
            var basket = EmporiumEntry.Instance?.GetAllNonOwnedItem();
            if (basket == null || basket.Count != offer.Items.Length || StockPageHelper.HasHeldStock(client)) return false;
            foreach (var item in offer.Items)
                if (item.unitCount != 1 || !basket.Exists(entry => ReferenceEquals(entry, item))) return false;
            client.SetWholesale(offer.Discount);
            return true;
        }

        [HarmonyPatch(typeof(NegociationUIManager), "ResolveMode")]
        private static class RefreshMode
        {
            private static void Prefix(StoreClient __0) => RefreshOffer(__0);
        }

        [HarmonyPatch(typeof(NegociationUIManager), nameof(NegociationUIManager.OnWholesaleClick))]
        private static class ConfirmBatch
        {
            private static bool Prefix() => !PlayerStore.HasInstance ||
                RefreshOffer(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint());
        }

        internal static string? Text(string key, bool zh) => key switch
        {
            "sv_nail_gang" => zh ? "帮派成员" : "Gang Member",
            "sv_nail_8" => zh ? "我听说你收超梦。那黑超梦呢？\n你可以叫我钉子。这是我今天带来的货。" : "I hear you buy braindances. How about black braindances?\nCall me Nails. Here's what I brought you today.",
            "sv_nail_look" => zh ? "看看货" : "Let's see what you have.",
            "sv_nail_pass" => zh ? "我不感兴趣" : "I'm not interested.",
            "sv_nail_8_yes" => zh ? "我还有一些更好的东西。\n我的供应商不喜欢和陌生人做生意。\n如果你喜欢这种东西，我可以再来。" : "I've got better stuff. My supplier doesn't like doing business with strangers.\nIf this is your kind of thing, I can come back.",
            "sv_nail_8_none" => zh ? "那么，也许下一批你会感兴趣。" : "Well, maybe you'll like the next batch.",
            "sv_nail_9" => zh ? "这些东西还没有在别处拿出来过。\n你是我的第一位顾客。" : "Nobody else has seen these yet. You're my first customer.",
            "sv_nail_hand" => zh ? "顺便帮我看看这只机械手？这只手还可以用。" : "Would you take a look at this prosthetic hand while you're at it? It still works.",
            "sv_nail_9_yes" => zh ? "数目正好。下次见。" : "That's the right amount. See you next time.",
            "sv_nail_9_none" => zh ? "行吧。" : "Fine.",
            "sv_nail_12" => zh ? "我的一位顾客付了定金，却没有来取货。\n我想你会对他订的东西感兴趣。" : "One of my customers paid a deposit and never came to collect.\nI thought you might be interested in his order.",
            "sv_nail_remember" => zh ? "如果他再来，确保他带来的东西还留在柜台上。\n然后按下柜台下面的报警按钮。" : "If he comes back, make sure the goods he brings are still on the counter.\nThen press the alarm button under the counter.",
            "sv_nail_wait" => zh ? "等一下。不要按那个按钮。\n你知道那些卖给你黑超梦的人是从谁那里进货的吗？\n让我走。以后我每两个星期来一次。\n你可以先挑最好的，剩下的我再拿给他们。\n我可以给你更好的折扣。" : "Wait. Don't press that button.\nWho do you think supplies the people who sell you black braindances?\nLet me go. I'll come by every two weeks. You get first pick. They get what's left. I can give you a better discount.",
            "sv_nail_accept" => zh ? "我接受你的条件。" : "I accept your terms.",
            "sv_nail_promise" => zh ? "很好。下星期我会带来第一批货。" : "Good. I'll bring the first batch next week.",
            "sv_nail_continue" => zh ? "继续报警" : "Go ahead with the alarm",
            "sv_nail_arrest" => zh ? "你一定会后悔的。" : "You're going to regret this.",
            "sv_nail_half" => zh ? "新鲜出炉的超梦。像我答应过你的那样。\n我可以以半价出给你。" : "Fresh braindances. Just like I promised.\nYou can have them for half price.",
            "sv_nail_21" => zh ? "另外，我这里还有两张。你要看看吗？" : "I've got two more here. Want a look?",
            "sv_nail_21_yes" => zh ? "我知道你会感兴趣的。" : "I knew you'd be interested.",
            "sv_nail_21_none" => zh ? "没关系。我还有其他顾客。" : "That's all right. I've got other customers.",
            "sv_nail_23" => zh ? "我又有新货了。你感兴趣吗？" : "I've got another batch. Interested?",
            _ => null
        };
    }
}
