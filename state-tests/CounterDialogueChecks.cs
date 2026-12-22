using BraindanceExpansion;

internal static class CounterDialogueChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var labels=new[]{"义体与感官","在失压舱里坚持一分钟","真实疼痛"};
        foreach (string key in new[]{"buyer_regular_request_extra","buyer_regular_request_extra_repeat",
            "buyer_regular_request_extra_shift","buyer_regular_request_extra_payday",
            "buyer_showcase_upper_request_extra","buyer_showcase_hobbyist_request_extra"})
        {
            string text=ExpansionMod.L(key,labels.Cast<object>().ToArray());
            var pages=DialoguePages.SplitBuyerRequest(text);
            check(string.Concat(pages)==text.Replace("\n","") &&
                labels.All(t=>pages.Any(p=>p.Contains("["+t+"]"))) &&
                pages.All(p=>p.Length<=41 && !string.IsNullOrWhiteSpace(p)),
                key+" keeps classification, subject and extra labels intact across pages");
        }
        var quote=SurplusValueRecording.Text("sv_rec_offer",true)!;
        check(DialoguePages.Split(quote).SequenceEqual(quote.Split('\n')) &&
            quote.Contains("明天我要出舱，也许能看到一些不平常的体验。") &&
            quote.EndsWith("租用录制器需要押金。你能先付我钱吗？"),
            "Mia finishes describing the job and explains the deposit before the player chooses");
        var english="An order for [Humanity's Last Night], delivered intact. Please give us a call in 12 days.";
        var parts=DialoguePages.Split(english);
        check(string.Concat(parts)==english && parts.Length==2 && parts[0].EndsWith("intact. ") &&
            parts[1]=="Please give us a call in 12 days.",
            "English pages keep whole sentences, title, punctuation and spaces");
        var longClause="I'm looking for a braindance about [Spying Through Someone Else’s Eyes].";
        check(DialoguePages.Split(longClause).Single()==longClause,
            "long English phrases never break at arbitrary spaces or inside a title");
        var first=new Dialogue();
        int resolved=0,ended=0;
        first.ResolveOnStart("Mia","original",()=>{resolved++;return "柜台没有空位了。\n我明天再来。";},
            last=>last.SetEndAction(()=>ended++));
        first.Start!();
        first.Start!();
        check(resolved==1 && first.End==null && first.Next?.Text=="我明天再来。" && first.Next.Next==null,
            "replacement line is resolved once and the callback stays on the final page");
        first.LastPage.End!();
        check(ended==1,"dynamic completion fires on the last page");

        var store=PlayerStore.Instance;
        var shop=EmporiumEntry.Instance;
        var front=shop.frontInvinvElement;
        int savedDay=StoreStation.Day;
        int calls=GraphUtils.CenterCalls;
        var visitor=store.currentClientInstance;
        int charges=store.Charges;
        try
        {
            StoreStation.Day=30;
            foreach (string theme in new[]{"tower-cleaning","gravity-test"})
            {
                var row=ConfirmedThemeCatalog.Find(theme)!;
                var paid=StreetOrder.Accept(Guid.NewGuid(),29,row,"mia",9999,StreetOrder.Fee(row.FixedBase,""),"")!;
                string order=StreetOrder.Write(new(){paid});
                Dialogue Visit()
                {
                    var client=store.currentClientInstance=new StoreClient();
                    SurplusValueRecording.Configure(client,5,order,_=>throw new Exception("second payment"),
                        ()=>throw new Exception("premature completion"));
                    var handover=client.mainDialogue.LastPage;
                    for (var p=client.mainDialogue;p!=null;p=p.Next)
                        if(p.Choices.Count!=0) throw new Exception("pickup choice should be absent");
                    handover.Start!();
                    handover.Start!();
                    handover.LastPage.End!();
                    return handover;
                }

                front.Full=true;
                check(Visit().Text==SurplusValueText.L("sv_rec_full") && front.Items.Count==0 &&
                    SurplusValueStory.Pickups.Count==0 && store.currentClientInstance==null,
                    theme+" blocked counter leaves Mia's paid order pending without inventory fallback");
                front.Full=false;
                Visit();
                var item=front.Items.Single();
                check(GraphUtils.CenterCalls==calls+2 && item.Owned && ExpansionMod.ReadTape(item)?.Instance==paid.Id &&
                    !shop.Bag.Items.Contains(item) && store.currentClientInstance==null && SurplusValueStory.Pickups.Count==0,
                    theme+" owned master centered once, still available after Mia leaves");
                Visit();
                check(front.Items.Single()==item && GraphUtils.CenterCalls==calls+2,"pending story visit does not duplicate the disc");
                item.Destroy();
                Visit();
                var replacement=front.Items.Single();
                check(replacement.Data==item.Data && SurplusValueStory.Pickups.Count==0,"unsaved counter retries the same master");
                shop.Bag.Add(replacement);
                shop.Bag.Add(replacement);
                check(SurplusValueStory.Pickups.SequenceEqual(new[]{order}) && store.Charges==charges,
                    theme+" picking up after dismissal completes only the paid order and never charges twice");
                replacement.Destroy();
                SurplusValueStory.Pickups.Clear();
                calls=GraphUtils.CenterCalls;
            }
        }
        finally
        {
            front.Full=false;
            StoreStation.Day=savedDay;
            store.currentClientInstance=visitor;
        }
    }
}
