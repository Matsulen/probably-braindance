using BraindanceExpansion;

internal static class StreetOrderChecks
{
    internal static void Run(Action<bool,string> check)
    {
        Balance.Load(null);
        check(ConfirmedThemeCatalog.Load(new ModLog()),"load packaged primary topics and street catalog");
        CinemaChecks.Run(check);
        var pool=ConfirmedThemeCatalog.Street();
        check(pool.Length==12 && pool.Select(x=>x.Id).Distinct().Count()==pool.Length &&
            pool.All(t=>t.LegalOrdinary && ConfirmedThemeCatalog.Ordinary().All(r=>r.Id!=t.Id) &&
                ConfirmedThemeCatalog.Black().All(r=>r.Id!=t.Id)),"dedicated topics only available by commission");
        check(Enumerable.Range(0,100).Count(r=>StreetOrder.IsCommission(r))==75,"conditional street/stock ratio 75/25");
        foreach (var (day, chance) in new[]{(1,75),(14,75),(15,65),(39,65),(40,55),(74,55),(75,45),(178,45)})
            check(Enumerable.Range(0,100).Count(r=>StreetOrder.IsCommission(r,day))==chance, "street commission taper day "+day);
        foreach (int slots in new[]{0,1,2,3})
        {
            int attempts=0;
            bool pair=BuybackRules.ListPair(index=>index==attempts && ++attempts<=slots);
            check(attempts==Math.Min(2,slots+1) && pair==(slots>=2) && BuybackRules.WholesaleDiscount==25,
                "two stock discs required for native 25% wholesale, slots="+slots);
        }
        foreach(var t in pool)
        {
            int fee=StreetOrder.Fee(t.FixedBase,"");
            var extras=ConfirmedThemeCatalog.StreetExtras(t.Id);
            StreetOrder? Accept(int cash,int roll,int i=0)
            {
                var extra=StreetOrder.RollExtra(extras,max=>max==100?roll:i);
                return StreetOrder.Accept(Guid.NewGuid(),5,t,"maleLower3",cash,StreetOrder.Fee(t.FixedBase,extra),extra);
            }
            check(Accept(fee-1,50)==null && Accept(fee,50)!.Extra=="" &&
                StreetOrder.Accept(Guid.NewGuid(),5,t,"maleLower3",fee,fee-1,"")==null,t.Id+" exact cash gate and no extra");
            for(int i=0;i<extras.Length;i++)
            {
                int quoted=StreetOrder.Fee(t.FixedBase,extras[i]);
                var o=Accept(quoted,49,i)!;
                string raw=StreetOrder.Write(new(){o});
                if(!StreetOrder.TryRead(raw,out var list)) throw new Exception("read paid recording");
                var order=list.Single();
                var tape=order.BuildDelivery(6,t,3)!;
                var disc=Tape.Edit(tape,EditKind.RoughCut,Guid.NewGuid())!;
                check((TapeMarketRules.Baseline(disc)+1)/2==quoted &&
                    TapeMarketRules.Baseline(tape)==TapeMarketRules.Percent(TapeMarketRules.Baseline(disc),50),
                    t.Id+" street fee and master price use the delivered traits "+extras[i]);
                check(!ConfirmedThemeCatalog.OrdinaryDemand(new[]{tape}).Contains(t) &&
                    ConfirmedThemeCatalog.OrdinaryDemand(new[]{disc,disc}).Count(row=>row.Id==t.Id)==1 &&
                    BuyerRequest.Delta(disc,false,"",t.Id,extras[i])>0,
                    t.Id+" displayed disc qualifies for matching demand and tip, with no duplicate weighting");
                check(StreetOrder.Write(list)==raw && o.Id==tape.Instance && order.BuildDelivery(5,t,3)==null &&
                    tape.Content.ExtraContent.SequenceEqual(new[]{extras[i]}) && tape.Content.PrimaryTheme==t.Id &&
                    tape.Role==TapeRole.Raw && tape.Content.RecordedPrimaryBase==t.FixedBase && tape.Content.HasNoise &&
                    disc.Role==TapeRole.Finished && TapeMarketRules.MayBuy(disc,false,false) &&
                    Tape.Read(disc.Encode())!.Content.PrimaryTheme==t.Id,t.Id+" persist, deliver, rough-cut and resell "+extras[i]);
            }
        }

        var store=PlayerStore.Instance;
        var shop=EmporiumEntry.Instance;
        var front=shop.frontInvinvElement;
        var manager=new StoreClientManager();
        StoreStation.Day=7;
        StreetRecordings.Enable(new ModLog());
        StoreClient Visit()
        {
            var client=StreetRecordings.Offer() ?? throw new Exception("no resident");
            store.currentClientInstance=client;
            return client;
        }
        void Generate()=>ModHook.OnGenerateCustomerVeryLate!.Invoke(manager);
        void NextDay(int day)
        {
            store.currentClientInstance=null;manager.GetClientStack().Clear();StoreStation.Day=day;
        }
        StoreClient Deliver()
        {
            Generate();Generate();
            var client=manager.GetClientStack().Single();
            store.currentClientInstance=client;
            var handover=client.mainDialogue.LastPage;
            handover.Start!();
            handover.Start!();
            return client;
        }
        try
        {
            UnityEngine.Random.Next=75;
            check(StreetRecordings.Offer()==null,"stock caller kept at split boundary");
            var menu=Visit().mainDialogue.LastPage;
            check(menu.Choices.Count==4 && menu.Choices.Take(3).Select(c=>c.Label).Distinct().Count()==3 &&
                menu.Text.Contains("先支付酬劳") && ModHelper.Data=="","segmented pitch, three quotes, decline, no charge on offer");
            menu.Choices[3].Select();menu.Choices[0].Select();
            check(store.Charges==0 && ModHelper.Data=="","decline blocks stale select");
            store.Cash=0;
            var broke=Visit().mainDialogue.LastPage.Choices;
            check(!broke[0].Available() && broke[3].Available(),"no cash can still decline");
            broke[0].Select();
            store.Cash=1000;
            var stale=Visit().mainDialogue.LastPage.Choices[0];store.currentClientInstance=null;stale.Select();
            ModHelper.Failing=true;Visit().mainDialogue.LastPage.Choices[0].Select();ModHelper.Failing=false;
            check(store.Charges==0 && ModHelper.Data=="","stale, insolvent and failed save do not debit");
            ModHelper.Data="previous";
            check(!CashCommit.TryPay(store,100,("booking","new"),("blocked-day","9")) &&
                ModHelper.Data=="previous" && store.Charges==0,"second write failure restores first value before charging");
            ModHelper.Data="";
            store.Failure=1;
            Visit().mainDialogue.LastPage.Choices[0].Select();
            check(store.Charges==0 && ModHelper.Data=="" && store.Cash==1000,"failed native debit rolls back staged order");
            store.Failure=2;
            EmporiumAudioPlayer.Instance!.Fail=true;
            Balance.Load("supply.buyback_commission_fee_percent=60");
            var seller=Visit();
            var chosen=seller.mainDialogue.LastPage.Choices[1];chosen.Select();chosen.Select();
            store.Failure=0;
            EmporiumAudioPlayer.Instance.Fail=false;
            check(store.Charges==1 && ModHelper.Data!="","exception after debit and sound failure keep exactly one paid order");
            string paid=ModHelper.Data;
            StreetOrder.TryRead(paid,out var first);
            var order=first.Single();
            check(store.Charges==1 && store.Cash==1000-StreetOrder.Fee(order.BasePrice,order.Extra) &&
                chosen.Label.Contains(ExpansionMod.L("primary_theme_"+order.Theme)) &&
                seller.Faction=="Lower" && seller.attractedItemId==BuybackRules.SignId &&
                StreetRecordings.Offer()==null,"same-day commission debits selected fee once");
            int oldFee=StreetOrder.Fee(order.BasePrice,order.Extra);
            Balance.Load(null);
            int finished=TapeMarketRules.CommissionValue(order.BasePrice,
                order.Extra.Length==0 ? Array.Empty<string>() : new[]{order.Extra});
            check(oldFee==(finished*60+50)/100 && StreetOrder.Fee(order.BasePrice,order.Extra)==(finished+1)/2 &&
                ModHelper.Data==paid && store.Cash==1000-oldFee,
                "60% paid street order survives the 50% default without a refund or a second debit");
            Generate();
            check(manager.GetClientStack().Count==0,"no delivery before due date");
            NextDay(8);
            ModHook.OnGameLoadedInit!.Invoke();
            front.Full=true;
            var blocked=Deliver();
            check(blocked.spriteName==seller.spriteName && ModHelper.Data==paid && front.Items.Count==0,
                "full counter preserves commission after loading without the sign");
            Visit().mainDialogue.LastPage.Choices[0].Select();
            check(StreetOrder.TryRead(ModHelper.Data,out var two) && two.Count==2 && two[0].Id==order.Id,
                "second order can coexist with overdue master");
            NextDay(9);front.Full=false;Deliver();
            var original=front.Items.Single();
            check(ExpansionMod.ReadTape(original)!.Instance==order.Id && store.Charges==2,
                "oldest order has priority and one master on repeated start");
            NextDay(10);Deliver();
            check(front.Items.Single()==original,"outside counter never duplicates existing physical disc");
            front.Items.Clear();
            NextDay(11);ModHook.OnGameLoadedInit!();Deliver();
            var retry=front.Items.Single();
            check(retry.Data==original.Data,"unsaved counter regenerates the same master after reload");
            int otherMoves=0;
            Action<GameItem,GameInventory,SlotMarker> otherListener=(_,_,_)=>otherMoves++;
            check(retry.onSlotAddItemFunc!=null,"paid delivery stays subscribed while it awaits pickup");
            retry.onSlotAddItemFunc+=otherListener;
            shop.Bag.Add(retry);
            check(retry.onSlotAddItemFunc==otherListener && otherMoves==1,
                "actual pickup removes only the order listener after a retry");
            retry.onSlotAddItemFunc-=otherListener;
            check(StreetOrder.TryRead(ModHelper.Data,out var one) && one.Count==1 && one[0].Id!=order.Id,
                "collection settles only the matching commission");
            NextDay(12);Deliver();shop.Bag.Add(front.Items.Single());
            NextDay(13);Generate();
            check(manager.GetClientStack().Count==0 && ModHelper.Data=="" && store.Charges==2 && shop.Bag.Items.Count==2,
                "two paid commissions settled once each and no duplicate return");
            // An order written in 0.10.108 keeps its recorded price, topic, extra and
            // sprite. Its disc can still draw demand but the topic is never offered again.
            int day=14;
            foreach (var (oldId,oldTitle,newId,originalBase,points,tag,art) in new[]{
                ("mine-blast","矿井爆破","pressure-loss-test",175,6,"restricted-breathing","action"),
                ("furnace-shift","熔炉出钢","tear-gas",150,4,"temperature-sensation","tech"),
                ("live-grid","带电抢修","awake-surgery",200,7,"real-pain","tech"),
                ("courier-run","高架送货竞速","loan-shark-chase",125,4,"vertigo","action")})
            {
                var prior=ConfirmedThemeCatalog.Find(oldId)!;
                var next=pool.Single(t=>t.Id==newId);
                check(!ConfirmedThemeCatalog.IsStreet(prior) && !pool.Contains(prior) &&
                    !ConfirmedThemeCatalog.Ordinary().Contains(prior) && !ConfirmedThemeCatalog.Black().Contains(prior) &&
                    prior.LabelZh==oldTitle && ExpansionMod.L("primary_theme_"+oldId)==oldTitle &&
                    prior.FixedBase==originalBase && next.FixedBase==originalBase &&
                    TapeComplexity.Theme(oldId,originalBase,1)==points && TapeComplexity.Theme(newId,originalBase,1)==points,
                    oldId+" retired from new rolls without price or complexity changes");
                NextDay(day++);
                var physical=Guid.NewGuid();
                string saved=$"1;{physical:N}|14|{oldId}|{originalBase}|{tag}|maleLower4";
                ModHelper.Data=saved;
                ModHook.OnGameLoadedInit!();
                var returning=Deliver();
                var media=front.Items.Single();
                var raw=ExpansionMod.ReadTape(media)!;
                check(returning.spriteName=="maleLower4" && returning.mainDialogue.Text.Contains(oldTitle) &&
                    raw.Instance==physical && raw.Content.PrimaryTheme==oldId &&
                    raw.Content.RecordedPrimaryBase==originalBase && raw.Content.ExtraContent.SequenceEqual(new[]{tag}) &&
                    ModHelper.Data==saved && store.Charges==2,oldId+" old paid order returns unchanged without new payment");
                shop.Bag.Add(media);
                var disc=Tape.Read(Tape.Edit(raw,EditKind.RoughCut,Guid.NewGuid())!.Encode())!;
                check(ModHelper.Data=="" && disc.Content.PrimaryTheme==oldId &&
                    SpriteKeys.Tape(disc.Role,true,disc.Content)=="chip-b-theme-"+art &&
                    !ConfirmedThemeCatalog.OrdinaryDemand(Array.Empty<Tape>()).Contains(prior) &&
                    ConfirmedThemeCatalog.OrdinaryDemand(new[]{disc,disc}).Count(t=>t.Id==oldId)==1 &&
                    BuyerRequest.Delta(disc,false,"",oldId,tag)>0,oldId+" old master still edits, displays, and attracts a matching buyer");
            }
            ModHelper.Data="2;unknown";
            check(StreetRecordings.Offer()==null && ModHelper.Data=="2;unknown","future data is preserved");
        }
        finally {StreetRecordings.Disable();ModHelper.Data="";Balance.Load(null);}
    }
}
