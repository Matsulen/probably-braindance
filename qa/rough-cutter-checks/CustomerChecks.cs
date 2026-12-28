using BraindanceExpansion;

static partial class Program
{
    static void CustomerTests()
    {
        const string id=BuybackRules.CutClientId;
        var registry=StoreClientListDict.storeClientDict;
        var rows=new List<(string ClientId,int Chance,string AttractedItemId)>();
        BuybackRules.AppendForecast(rows,BuybackRules.Chances(true,true));
        BuybackRules.AppendForecast(rows,BuybackRules.Chances(true,true));
        Check(rows.Count==2 && rows[0]==(id,50,"") && rows[1]==(BuybackRules.SupplierId,50,BuybackRules.SignId),
            "Preview shows both shares without duplicating the sign");
        rows.Clear();
        BuybackRules.AppendForecast(rows,BuybackRules.Chances(true,false));
        Check(rows.Count==1 && rows[0]==(id,50,""),"An unavailable supplier cannot claim the cut client's slot");
        Balance.Load("supply.cut_client_chance=0\nsupply.cut_client_fee_3=332");
        rows.Clear();
        BuybackRules.AppendForecast(rows,BuybackRules.Chances(true,false));
        Check(rows.Count==0 && BuybackRules.CutFee(2)==332, "Independent cut chance and service fees");
        Balance.Load(null);
        int[] Spread(int day) => Enumerable.Range(0, 100).Select(roll => BuybackRules.CutGrade(day, roll))
            .GroupBy(grade => grade).OrderBy(g => g.Key).Select(g => g.Count()).ToArray();
        Check(Spread(14).SequenceEqual(new[]{25,25,25,25}) && Spread(15).SequenceEqual(new[]{10,35,35,20}) &&
              Spread(39).SequenceEqual(Spread(15)) && Spread(40).SequenceEqual(new[]{5,20,45,30}) &&
              Spread(74).SequenceEqual(Spread(40)) && Spread(75).SequenceEqual(new[]{10,40,50}),
              "Day boundaries apply the approved weighted grades");
        Check(BuybackRules.CutFee(0,1)==100 && BuybackRules.CutFee(0,2)==102 && BuybackRules.CutFee(1,1)==125 && BuybackRules.CutFee(2,1)==180 &&
              BuybackRules.CutFee(3,75)==398, "Ordinary pay increases by two credits per additional day");
        Check(BuybackRules.FactionCutChance(200,14,0,true)==0 &&
              BuybackRules.FactionCutChance(200,15,0,false)==0 &&
              BuybackRules.FactionCutChance(19,60,0,true)==0 &&
              BuybackRules.FactionCutChance(20,15,0,true)==5 &&
              BuybackRules.FactionCutChance(30,20,0,true)==10, "Service, day and reputation admission");
        Check(BuybackRules.FactionCutChance(200,15,0,true)==10 &&
              BuybackRules.FactionCutChance(200,29,0,true)==10 &&
              BuybackRules.FactionCutChance(200,30,0,true)==20 &&
              BuybackRules.FactionCutChance(200,59,0,true)==20 &&
              BuybackRules.FactionCutChance(200,60,0,true)==30, "15/30/60 day upper bounds");
        Check(BuybackRules.FactionCutChance(60,60,60,true)==0 &&
              BuybackRules.FactionCutChance(60,61,60,true)==0 &&
              BuybackRules.FactionCutChance(60,62,60,true)==25 &&
              BuybackRules.FactionCutChance(60,61,0,true)==25, "Two-day interval and independent cooldown");
        int[] outcomes = Enumerable.Range(0,100).Select(i => BuybackRules.PickFactionCut(15,25,i)).ToArray();
        Check(outcomes.Count(x=>x==0)==60 && outcomes.Count(x=>x==1)==15 && outcomes.Count(x=>x==2)==25 &&
              BuybackRules.PickFactionCut(0,25,0)==2, "Single roll gives mutually exclusive faction visits, including no visit");
        Check(BuybackRules.FactionCutFee(false,1200)==600 && BuybackRules.FactionCutFee(true,1000)==600,
              "Faction pay uses its fixed base plus percentage");
        Func<StoreClient> foreign=()=>new();
        registry[id]=foreign;
        Check(!CustomerRoughCut.Register(),"Refuse foreign cut client id");
        CustomerRoughCut.Unregister();
        Check(registry[id]==foreign,"Respect foreign registration during unload");
        registry.Clear();
        Check(CustomerRoughCut.Register() && CustomerRoughCut.Register() && registry.Count==1,
            "Idempotent customer registration");
        var create=registry[id];
        var blocked = new Dialogue();
        var blockedMenu = CustomerRoughCut.AppendOffer(blocked,"customer","request\nfee","fit chip\ncharge cell");
        Check(blocked.Speaker=="customer" && blocked.Text=="request" &&
            blocked.Next is { Speaker:"PLAYER", Text:"fit chip", Next:{ Speaker:"PLAYER", Text:"charge cell" } } &&
            blocked.Next.Next.Next==blockedMenu && blockedMenu.Speaker=="customer" && blockedMenu.Text=="fee" &&
            blockedMenu.Next==null, "setup pages finish before the customer quote and never own the choices");
        var shortOffer = new Dialogue();
        var shortMenu = CustomerRoughCut.AppendOffer(shortOffer,"customer","one page","check machine");
        Check(shortOffer.Speaker=="PLAYER" && shortOffer.Next==shortMenu && shortMenu.Speaker=="customer" &&
            shortMenu.Text=="one page" && shortMenu.Next==null,"one-page offers keep all text without duplicate prompts");
        var normal = new Dialogue();
        var normalMenu = CustomerRoughCut.AppendOffer(normal,"customer","request\nfee",null);
        Check(normal.Speaker=="customer" && normal.Text=="request" && normal.Next==normalMenu &&
            normalMenu.Speaker=="customer" && normalMenu.Text=="fee" && normalMenu.Next==null,
            "ready cutter adds no setup prompt or duplicate fee");
        var preview=create();
        Check(preview.identifier==id && UnityEngine.Random.Draws==0 && RoughCutPanel.Current==null,
            "Preview does not start work or consume a grade roll");

        StoreClient Arrive(int grade)
        {
            UnityEngine.Random.Grade=grade;
            var client=create();
            PlayerStore.Instance.currentClientInstance=new(client);
            client.OnArrival!.Invoke();
            return client;
        }

        var store=PlayerStore.Instance;
        var shop=EmporiumEntry.Instance;
        for(int grade=0;grade<4;grade++)
        {
            shop.Items.Clear();
            var busy=new Rig();
            var r=new Rig(false);
            shop.Items.Add(r.Machine);
            r.Machine.Owned=false;
            Check(!CustomerRoughCut.HasCutter(),"Unpaid machine cannot draw the service");
            r.Machine.Owned=true;
            Check(CustomerRoughCut.HasCutter(),"Owned machine qualifies without preinstalling the chip");
            shop.Items.Insert(0,busy.Machine);
            int before=store.Cash, cost=RoughCutter.Cost(grade);
            int fee=new[]{100,125,180,250}[grade];
            var client=Arrive(grade);
            var offer=client.mainDialogue;
            bool Acceptable()=>offer.Menu.Choices[0].Enabled();
            int scans=shop.Scans;
            Check(!Acceptable() && offer.Menu.Choices[1].Enabled(),"Decline available with no power or chip");
            Check(offer.Speaker=="PLAYER" && offer.Choices.Count==0 && offer.Menu.Speaker==client.displayName &&
                offer.Menu.Choices.Count==2, "only the customer page owns accept and decline after the reminder");
            r.Cell.Energy=cost-1;
            Put(r.Battery,r.Cell);Put(r.ChipSlot,r.Chip);
            Check(!Acceptable(),"One unit short");
            r.Cell.Energy=cost;
            r.Chip.Owned=false;
            Check(!Acceptable(),"Unpaid chip cannot authorize service");
            r.Chip.Owned=true;
            Check(Acceptable() && shop.Scans==scans,"Refresh choice without scanning the entire store");
            offer.Select(0);
            var old=RoughCutPanel.Current!;
            Check(old.Owner==r.Machine && old.Grade==grade && old.Cost==cost,"Use the free cutter and normal grade cost");
            RoughCutPanel.Close(r.Machine);
            Check(!old.Commit() && store.Cash==before && r.Cell.Draws==0 && client.mainDialogue!=offer,
                "Cancel without debit or reward, present a new prompt");
            client.mainDialogue.Select(0);
            var live=RoughCutPanel.Current!;
            Check(live.Master==old.Master && live.Grade==grade && live.Cost==cost && !old.Commit(),
                "No reroll and no stale submission");
            live.Solve();
            r.Cell.RefuseDraw=true;
            Check(!live.Commit() && live.Valid() && store.Cash==before && r.Cell.Draws==0,"No payment if power draw fails");
            r.Cell.RefuseDraw=false;
            store.ThrowAfterCredit=grade==2;
            r.Cell.BeforeDraw=()=>Check(!live.Commit(),"Guard against reentrant draw");
            Check(live.Commit() && !live.Commit() && r.Cell.Draws==1 && r.Cell.Energy==0 &&
                store.Cash==before+fee && r.Work.childItem==null && r.Output.childItems.Count==0,
                "Single reward, one energy draw, no customer disc left in the shop");
            store.ThrowAfterCredit=false;
            RoughCutPanel.Close(r.Machine);
            Check(!Acceptable() && DialogUIManager.Instance.Current?.Text=="cut_client_paid","Finished sale cannot be retried");
            DialogUIManager.Instance.Current!.OnEnd!();
            Check(store.currentClientInstance==null,"Client leaves after receipt");
            busy.Unchanged("Second customer's work must not touch the occupied machine");
        }
        // The auto chip adds one route; both share the same visit and charge/reward commitment.
        {
            shop.Items.Clear();
            var auto=new Rig(false,automatic:true);
            var manual=new Rig(false);
            shop.Items.Add(manual.Machine);shop.Items.Add(auto.Machine);
            auto.Cell.Energy=manual.Cell.Energy=100;
            Put(auto.Battery,auto.Cell);Put(auto.ChipSlot,auto.Chip);
            Put(manual.Battery,manual.Cell);Put(manual.ChipSlot,manual.Chip);
            var client=Arrive(2);
            var offer=client.mainDialogue;
            int before=store.Cash,cost=RoughCutter.Cost(2);
            Check(offer.Menu.Choices.Count==3 && offer.Menu.Choices[0].Enabled() && offer.Menu.Choices[1].Enabled(),
                "Installed auto chip adds an independently available automatic option");
            auto.Cell.Energy=cost-1;
            Check(offer.Menu.Choices[0].Enabled() && !offer.Menu.Choices[1].Enabled(),"Only auto option blocked by its own low power");
            auto.Cell.Energy=cost;
            auto.ChipSlot.Expel(auto.Chip);
            Check(!offer.Menu.Choices[1].Enabled(),"Removed auto chip invalidates existing choice");
            Put(auto.ChipSlot,auto.Chip);
            auto.Cell.RefuseDraw=true;
            offer.Select(1);
            Check(store.Cash==before && auto.Cell.Draws==0 && RoughCutPanel.Current==null && client.mainDialogue!=offer,
                "Automatic draw failure pays nothing and returns to the offer");
            auto.Cell.RefuseDraw=false;
            var retry=client.mainDialogue;
            auto.Cell.BeforeDraw=()=>Check(!retry.Menu.Choices[0].Enabled()&&!retry.Menu.Choices[1].Enabled(),
                "Automatic commit blocks both routes during debit");
            retry.Select(1);
            Check(store.Cash==before+180 && auto.Cell.Draws==1 && auto.Cell.Energy==0 && manual.Cell.Draws==0 &&
                  RoughCutPanel.Current==null && auto.Work.childItem==null && auto.Output.childItems.Count==0 &&
                  auto.ChipSlot.childItem==auto.Chip && DialogUIManager.Instance.Current?.Text=="cut_client_paid",
                "Automatic completion uses installed auto chip, skips puzzle, pays once and leaves no disc");
            Check(!offer.Menu.Choices[0].Enabled()&&!retry.Menu.Choices[1].Enabled(),"Both stale choices disabled after payment");
            DialogUIManager.Instance.Current!.OnEnd!();
            shop.Items.Clear();shop.Items.Add(auto.Machine);
            auto.Cell.BeforeDraw=null;auto.Cell.Energy=100;
            client=Arrive(0);before=store.Cash;
            client.mainDialogue.Select(0);
            var puzzle=RoughCutPanel.Current!;
            Check(puzzle.Owner==auto.Machine,"Manual cut still opens the puzzle with auto chip installed");
            puzzle.Solve();Check(puzzle.Commit()&&store.Cash==before+100,"Manual route retains the same payment rules");
            RoughCutPanel.Close(auto.Machine);DialogUIManager.Instance.Current!.OnEnd!();
            var specialAuto=CustomerRoughCut.CreateVisitClient("test.black","black","portrait",
                c=>c.clientFaction="black","cut_client_black_offer",_=>(3,600,"sample",1200));
            store.currentClientInstance=new(specialAuto);specialAuto.OnArrival!.Invoke();before=store.Cash;
            specialAuto.mainDialogue.Select(1);
            Check(store.Cash==before+600&&RoughCutPanel.Current==null,"Faction commissions also support automatic cut for quoted fee");
            DialogUIManager.Instance.Current!.OnEnd!();
        }
        int balance=store.Cash;
        var ready=new Rig(false);
        shop.Items.Clear();shop.Items.Add(ready.Machine);
        ready.Cell.Energy=100;
        Put(ready.Battery,ready.Cell);Put(ready.ChipSlot,ready.Chip);
        Arrive(0).mainDialogue.Select(1);
        Check(store.currentClientInstance==null && RoughCutPanel.Current==null,"Declining ends the visit");
        Arrive(1).mainDialogue.Select(0);
        var aborted=RoughCutPanel.Current!;
        store.DismissCurrentClient(false);
        Check(RoughCutPanel.Current==null && !aborted.Commit(),"Dismissing customer invalidates the puzzle");
        var interrupted=Arrive(3);
        interrupted.mainDialogue.Select(0);
        var cancelled=RoughCutPanel.Current!;
        ready.ChipSlot.Expel(ready.Chip);
        Check(!cancelled.Commit() && RoughCutPanel.Current==null && !interrupted.mainDialogue.Menu.Choices[0].Enabled(),
            "Chip removal cancels work without losing the retry option");
        Put(ready.ChipSlot,ready.Chip);
        interrupted.mainDialogue.Select(0);
        var pending=RoughCutPanel.Current!;
        // Reuse the native customer puzzle path with the new independently quoted amount.
        RoughCutPanel.Close(ready.Machine);
        store.DismissCurrentClient(false);
        var special=CustomerRoughCut.CreateVisitClient("test.upper", "upper", "portrait",
            c=>c.clientFaction="upper", "cut_client_upper_offer", _=>(3,600,"sample",1000));
        Check(special.clientFaction=="upper","Special customer uses the supplied faction initializer");
        store.currentClientInstance=new(special);
        special.OnArrival!.Invoke();
        int specialBefore=store.Cash;
        special.mainDialogue.Select(0);
        var specialPuzzle=RoughCutPanel.Current!;
        specialPuzzle.Solve();
        Check(specialPuzzle.Commit() && !specialPuzzle.Commit() && store.Cash==specialBefore+600,
            "Special customer credits base plus tip exactly once");
        RoughCutPanel.Close(ready.Machine);
        store.DismissCurrentClient(false);
        balance = store.Cash;
        ready.Cell.Draws = 0;
        // Reopen a normal customer for the teardown assertions below.
        var teardown=Arrive(3);
        teardown.mainDialogue.Select(0);
        pending=RoughCutPanel.Current!;
        DialogUIManager.Instance.Current=null;
        RoughCutPanel.CloseAll();
        Check(DialogUIManager.Instance.Current==null && !pending.Commit(),"Teardown must not reopen the customer UI");
        store.DismissCurrentClient(false);
        var stale=Arrive(1);
        stale.mainDialogue.Select(0);
        pending=RoughCutPanel.Current!;
        PlayerStore.Instance=new PlayerStore();
        Check(!pending.Commit() && ready.Cell.Draws==0 && store.Cash==balance,"A changed store cannot claim a pending order");
        RoughCutPanel.Close(ready.Machine);
        CustomerRoughCut.Unregister();
        Check(!registry.ContainsKey(id) && !CustomerRoughCut.Registered,"Own registration removed");
    }
}
