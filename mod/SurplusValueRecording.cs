using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class SurplusValueRecording
    {
        private const string Light = "tower-cleaning";
        private const string Gravity = "gravity-test";

        // The story owns this single record. It must never enter sign_recordings_v1.
        // reserve stages the paid visit and debits its price in one CashCommit.
        internal static void Configure(StoreClient client, int scene, string order,
            Func<string, bool> reserve, Func<bool> complete)
        {
            var first = client.mainDialogue = new Dialogue();
            var menu = first;
            bool answered = false;
            bool Current() => PlayerStore.HasInstance &&
                ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client);
            void Leave()
            {
                if (Current()) PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
            }
            void Choice(string label, string yes, string no, Func<bool> commit, int fee = 0)
            {
                var spoken = new Dialogue().SetText("PLAYER", label);
                var reply = spoken.NextDialogue();
                menu.AddChoice(DirectoryMaster.Item("$", true), label, "", spoken, () =>
                {
                    if (answered || !Current()) return;
                    answered = true;
                    bool ok = commit();
                    reply.Append(client.displayName, SurplusValueText.L(ok ? yes : no)).SetEndAction(Leave);
                }, () => !answered && Current() && (fee == 0 || PlayerStore.Instance.CanPay(fee)));
            }

            if (scene == 4)
            {
                menu = DialoguePages.Append(first, client.displayName, SurplusValueText.L("sv_rec_offer"));
#if BRAINDANCE_ACTORS
                void Offer(string id, string response)
                {
                    var theme = ConfirmedThemeCatalog.Find(id);
                    if (theme == null || !ConfirmedThemeCatalog.IsStreet(theme)) return;
                    string extra = StreetOrder.RollExtra(ConfirmedThemeCatalog.StreetExtras(id),
                        max => UnityEngine.Random.Range(0, max));
                    int fee = StreetOrder.Fee(theme.FixedBase, extra);
                    string label = SurplusValueText.L("sv_rec_quote", ExpansionMod.L("primary_theme_" + id), fee);
                    Choice(label, response, "sv_rec_failed", () =>
                    {
                        var accepted = StreetOrder.Accept(Guid.NewGuid(), StoreStation.GetDayCounter(), theme,
                            client.spriteName, PlayerStore.Instance.GetCash(), fee, extra);
                        return accepted != null && reserve(StreetOrder.Write(new List<StreetOrder> { accepted }));
                    }, fee);
                }
                Offer(Light, "sv_rec_light_yes");
                Offer(Gravity, "sv_rec_gravity_yes");
#endif
                Choice(SurplusValueText.L("sv_rec_decline"), "sv_rec_no", "sv_rec_failed", complete);
            }
#if BRAINDANCE_ACTORS
            else if (scene == 5 && Read(order) is StreetOrder paid)
            {
                var handover = first.Append(client.displayName,
                    SurplusValueText.L(paid.Theme == Light ? "sv_rec_light_done" : "sv_rec_gravity_done")).NextDialogue();
                string thanks = SurplusValueText.L("sv_rec_thanks");
                handover.ResolveOnStart(client.displayName, thanks, () =>
                {
                    if (!Current() || StoreStation.GetDayCounter() < paid.Due) return SurplusValueText.L("sv_rec_full");
                    var result = ActorAppointments.PlacePaidMaster(paid.Id,
                        () => paid.BuildDelivery(StoreStation.GetDayCounter(),
                            ConfirmedThemeCatalog.Find(paid.Theme), TrialTuning.StarterComplexity),
                        () => SurplusValueStory.CollectMaster(order), storyDelivery: true);
                    return result == ActorAppointments.Delivery.Ready || result == ActorAppointments.Delivery.Collected
                        ? thanks : SurplusValueText.L("sv_rec_full");
                }, last => last.SetEndAction(Leave));
            }
#endif
            else first.Append(client.displayName, SurplusValueText.L("sv_rec_full")).SetEndAction(Leave);
            client.AddBasicDialog();
        }

        internal static bool ValidOrder(string order)
        {
#if BRAINDANCE_ACTORS
            return Read(order) != null;
#else
            return false;
#endif
        }

        internal static bool TryGetFee(string order, out int fee)
        {
#if BRAINDANCE_ACTORS
            if (Read(order) is StreetOrder paid)
            {
                fee = StreetOrder.Fee(paid.BasePrice, paid.Extra);
                return true;
            }
#endif
            fee = 0;
            return false;
        }

#if BRAINDANCE_ACTORS
        private static StreetOrder? Read(string encoded)
        {
            if (!StreetOrder.TryRead(encoded, out var orders) || orders.Count != 1) return null;
            var paid = orders[0];
            return paid.Theme == Light || paid.Theme == Gravity ? paid : null;
        }
#endif

        internal static string? Text(string key, bool zh)
        {
            switch (key)
            {
                case "sv_rec_offer": return zh
                    ? "我一直想问你一件事。你收普通人自己录的超梦吗？\n明天我要出舱，也许能看到一些不平常的体验。\n或者，我可以去参加新重力舱的测试。他们还需要一个人。\n不过有一个小问题。\n租用录制器需要押金。你能先付我钱吗？"
                    : "I've been meaning to ask you something. Do you buy braindances that ordinary people record themselves?\nI'm going outside the station tomorrow. I might see something unusual.\nOr I could try out the new gravity chamber. They still need one more person.\nThere's just one problem. I have to put down a deposit to rent the recorder. Could you pay me in advance?";
                case "sv_rec_quote": return zh ? "{0}　预付 {1}" : "{0} — Pay {1} credits in advance";
                case "sv_rec_light_yes": return zh ? "第一次录还是有点紧张。" : "It's my first recording. I'm a little nervous.";
                case "sv_rec_gravity_yes": return zh ? "太好了，不过我觉得我最好不要吃早餐。" : "Great. I think I'd better skip breakfast, though.";
                case "sv_rec_decline": return zh ? "我只收已经录好的母带" : "I only buy completed master recordings.";
                case "sv_rec_no": return zh ? "好吧。如果我有钱租录制器，\n我想我也就不需要这份工作了。" : "All right. I suppose if I could afford to rent the recorder, I wouldn't need the job.";
                case "sv_rec_failed": return zh ? "我改天再来吧。" : "I'll come back another day.";
                case "sv_rec_light_done": return zh ? "录的时候还挺惊险的，这部超梦应该可以卖个好价钱" : "That was quite a close call. You should get a good price for this one.";
                case "sv_rec_gravity_done": return zh ? "里面应该有一段黑漆漆的，对吧？\n其实是我快累睡着了，抱歉。" : "It goes dark for a while, doesn't it? I was so tired I almost fell asleep. Sorry.";
                case "sv_rec_take": return zh ? "收下母带" : "Take the master recording.";
                case "sv_rec_thanks": return zh ? "谢谢你。" : "Thank you.";
                case "sv_rec_full": return zh ? "我明天再拿来。" : "I'll bring it back tomorrow.";
                default: return null;
            }
        }
    }
}
