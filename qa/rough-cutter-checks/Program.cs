using BraindanceExpansion;

// Game/Unity boundaries are simulated. This invokes the real cutter's registered
// button and panel callbacks, recording codec, edit rules and three-track puzzle.
static partial class Program
{
    static int count;
    static void Check(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException(message);
        count++;
    }

    sealed class Rig
    {
        public readonly GameItem Machine=RoughCutter.Create();
        public readonly GameItem Cell=new("cell");
        public int Required => RoughCutter.Cost(RoughCutSession.GradeFor(TapeComplexity.Score(Raw)));
        public readonly GameItem Chip;
        public readonly GameItem Disc=new(ExpansionMod.MasterId);
        public readonly GameInventory Bench=new(1);
        public readonly GameSlotInventory Battery,ChipSlot,Work;
        public readonly GameGridInventory Output;
        public readonly MachineryButton Start;
        public readonly MachineryText Energy;
        public readonly Tape Raw;
        public Rig(bool loaded=true,bool automatic=false)
        {
            Chip=new(automatic ? EditorCommerceRules.AutoRoughCutChipId : EditorCommerceRules.RoughCutChipId);
            if(RoughCutPanel.Current!=null)throw new Exception("Panel leaked from previous case");
            T Part<T>(string role)=>(T)Machine.contentWindow.Panels.Single(p=>p.Role==role).Body;
            Battery=Part<GameSlotInventory>("power");
            ChipSlot=Part<GameSlotInventory>("edit_chip");
            Work=Part<GameSlotInventory>("work");
            Output=Part<GameGridInventory>("eject");
            var controls=Part<MachineryStack>("controls");
            Start=controls.Button;
            Energy=controls.Label;
            var content=RecordingContent.Read("body-horror","single-pov,heavy-gore","noise,rough-cut",
                EditKind.None,true,true,1500,3) ?? throw new Exception("Invalid fixture");
            Raw=Tape.Raw(Guid.NewGuid(),3,content);
            Cell.Energy=Required;
            ExpansionMod.WriteTape(Disc,Raw);
            Put(Bench,Machine);
            if(loaded){Put(Battery,Cell);Put(ChipSlot,Chip);Put(Work,Disc);}
        }
        public GameItem Finished()=>new(ExpansionMod.MasterId){
            TapeData=Tape.Edit(Tape.Raw(Guid.NewGuid(),3),EditKind.RoughCut,Guid.NewGuid())!.Encode()};
        public void Fill()
        {
            // Saved items bypass player-facing admission rules during restoration.
            if(!Output.UncheckedAccept(Finished()) || !Output.UncheckedAccept(Finished()))
                throw new Exception("Failed to populate output grid");
        }
        public void Blocked(string reason)
        {
            Machine.contentWindow.openCallback?.Invoke();
            Check(Start.Disabled,reason+" must disable button");
            Start.Click(); // Simulate an old UI event dispatched after the state changed.
            Check(RoughCutPanel.Current==null && Cell.DrawAttempts==0,reason+" must reject start");
        }
        public PanelSession Begin()
        {
            if(Start.Disabled)throw new Exception("No active start button");
            Start.Click();
            return RoughCutPanel.Current ?? throw new Exception("Panel not opened");
        }
        public void Unchanged(string reason)
        {
            Check(Work.childItem==Disc && Disc.parentInventory==Work && Disc.TapeData==Raw.Encode() &&
                Output.childItems.Count==0 && ChipSlot.childItem==Chip && Battery.childItem==Cell &&
                Cell.Energy==Required && Cell.Draws==0,reason);
        }
    }

    static void Put(GameInventory inventory,GameItem item)
    {
        if(inventory.TryFindOneValidInventorySlot(item)?.TryAcceptOnce(1)!=1)
            throw new Exception("Failed to insert "+item.identifier);
    }

    static void Inputs()
    {
        var r=new Rig(false);
        Check(r.Machine.identifier==EditorServiceRules.RoughCutterId && r.Machine.Cost==0,"No passive drain");
        r.Blocked("empty");
        Check(r.Energy.GetText()=="耗电量 — kJ","no stale energy on empty cutter");
        foreach(var product in EditorCommerceRules.RegisteredChips)
            Check((r.ChipSlot.TryFindOneValidInventorySlot(new(product.Id))!=null)==
                (product.Edit==EditKind.RoughCut),"Chip filtering "+product.Id);
        Check(!r.ChipSlot.MayHaveValidInventorySlot(new(r.Chip.identifier){Owned=false}) &&
              !r.ChipSlot.MayHaveValidInventorySlot(new(r.Chip.identifier){unitCount=2}),"Invalid rough-cut chips");
        var blank=new GameItem(ExpansionMod.CarrierId){TapeData=Tape.Blank(Guid.NewGuid()).Encode()};
        foreach(var item in new[]{r.Finished(),blank,r.Chip,r.Cell,new GameItem(ExpansionMod.MasterId){TapeData="bad"},
            new GameItem(ExpansionMod.MasterId){TapeData=r.Disc.TapeData,Owned=false},
            new GameItem(ExpansionMod.MasterId){TapeData=r.Disc.TapeData,unitCount=2}})
            Check(!r.Work.MayHaveValidInventorySlot(item),"Rejected wrong work "+item.identifier);
        Check(!r.Output.MayHaveValidInventorySlot(r.Finished()) &&
            !r.Output.MayHaveValidInventorySlot(r.Disc),"External deposits blocked");
        Check(r.Output.Tags.Contains(HopperHelper.NO_HOPPER_INVENTORY_TAG),"Hopper bypass disabled");
        Put(r.Work,r.Disc);
        Check(r.Energy.GetText()==$"耗电量 {r.Required} kJ","cost appears with master alone");
        Put(r.Battery,r.Cell);
        r.Blocked("missing chip");
        r.Work.Expel(r.Disc);
        Check(r.Energy.GetText()=="耗电量 — kJ","cost clears on removal");
        Put(r.ChipSlot,r.Chip);
        r.Blocked("missing master");
        r.Battery.Expel(r.Cell);
        Put(r.Work,r.Disc);
        r.Blocked("missing cell");
        r.Cell.Energy=0;
        Put(r.Battery,r.Cell);
        r.Blocked("empty cell");
        r.Cell.Energy=r.Required-1;
        r.Blocked("short by one unit");
        Check(r.Energy.GetText()==$"耗电量 {r.Required} kJ","insufficient power still shows full cost");
        r.Cell.Energy=r.Required;
        r.Disc.Locked=true;
        r.Blocked("locked master");
        r.Disc.Locked=false;
        CurrentConverterHelper.isNightCycle=true;
        try{r.Blocked("overnight");}finally{CurrentConverterHelper.isNightCycle=false;}
        foreach(var item in new[]{r.Chip,r.Cell,r.Disc,r.Machine})
        {
            item.Owned=false;
            r.Blocked("unowned "+item.identifier);
            item.Owned=true;
        }
        r.Fill();
        r.Blocked("output full");
        r.Output.Expel(r.Output.childItems.First());
        Check(!r.Start.Disabled,"Output removal refreshes button");
    }

    static void Automatic()
    {
        var r=new Rig(automatic:true);
        r.Cell.Energy=r.Required-1;
        r.Blocked("automatic chip with low power");
        r.Cell.Energy=r.Required;
        r.Fill();
        r.Blocked("automatic chip with full output");
        foreach(var output in r.Output.childItems.ToArray()) r.Output.Expel(output);
        r.Cell.BeforeDraw=()=>r.Start.Click();
        r.Start.Click();
        r.Start.Click();
        var result=ExpansionMod.ReadTape(r.Output.childItems.Single())!;
        Check(RoughCutPanel.Current==null && ReferenceEquals(r.Output.childItems.Single(),r.Disc) &&
            result.Encode()==Tape.Edit(r.Raw,EditKind.RoughCut,result.Revision)!.Encode() &&
            r.Cell.Draws==1 && r.Cell.Energy==0 && r.ChipSlot.childItem==r.Chip && r.Work.childItem==null,
            "automatic chip skips the minigame, preserves content and draws power once without consuming the chip");
    }

    static void Normal()
    {
        var r=new Rig();
        var p=r.Begin();
        Check(p.Owner==r.Machine && p.Cost==r.Required && p.Master==r.Raw.Instance &&
            p.Valid() && r.Start.Disabled,"Started with correct master and advertised cost");
        Check(!p.Puzzle.Ready && p.Puzzle.At(360,236)!=RoughCutSession.Hit.Finish,"No early finish button");
        r.Start.Click();
        Check(RoughCutPanel.Current==p,"Ignore repeated start");
        p.Solve();
        r.Unchanged("No consumption during puzzle");
        Check(r.Cell.DrawAttempts==0,"No tentative charge");
        r.Cell.BeforeDraw=()=>
        {
            Check(r.Output.childItems.Single()==r.Disc && r.Work.childItem==null &&
                ExpansionMod.ReadTape(r.Disc)?.Role==TapeRole.Finished,"Deliver before billing");
            Check(!p.Valid() && !p.Commit(),"No reentrant delivery");
        };
        Check(p.Commit(),"Finish at exact power threshold");
        var result=ExpansionMod.ReadTape(r.Output.childItems.Single())!;
        Check(result.Revision!=Guid.Empty && result.Encode()==
            Tape.Edit(r.Raw,EditKind.RoughCut,result.Revision)!.Encode(),"Identity and all recording traits retained");
        Check(!r.Output.MayHaveValidInventorySlot(r.Disc) && r.ChipSlot.childItem==r.Chip &&
            r.Battery.childItem==r.Cell,"Output cannot be reinserted and reusable chip stays");
        Check(!p.Valid() && !p.Commit() && r.Cell.Energy==0 && r.Cell.Draws==1 &&
            r.Cell.DrawAttempts==1,"Exactly one charge for repeated finish");
        RoughCutPanel.Close(r.Machine);
        Check(r.Start.Disabled,"Needs new master");
    }

    static void Restore()
    {
        var r=new Rig();
        r.Battery.Expel(r.Cell);
        var converter=new GameItem("converter"){Energy=RoughCutter.Cost(0)};
        r.Disc.TapeData=$"1|{r.Raw.Instance:N}|m|3|{Guid.Empty:N}|{Guid.Empty:N}";
        PlayerStore.Instance=null!;
        try
        {
            Put(r.Battery,converter);
            r.Machine.onLoaded!(r.Machine);
            r.Blocked("converter waiting for player load");
        }
        finally{PlayerStore.Instance=new PlayerStore();}
        r.Machine.contentWindow.openCallback!.Invoke();
        var p=r.Begin();
        p.Solve();
        Check(p.Commit() && ExpansionMod.ReadTape(r.Output.childItems.Single())?.Instance==r.Raw.Instance &&
            converter.Draws==1 && converter.Energy==0,"Converter available and v1 master retained after load");
        RoughCutPanel.Close(r.Machine);
    }

    static void Cancel()
    {
        var r=new Rig();
        var other=new Rig();
        var old=r.Begin();
        other.Start.Click();
        Check(RoughCutPanel.Current==old && !other.Start.Disabled,"Failed panel open releases second machine");
        old.Solve();
        RoughCutPanel.Close(r.Machine);
        r.Unchanged("Cancel after solving");
        var current=r.Begin();
        old.Closed();
        Check(!old.Commit() && current.Valid() && !current.Puzzle.Ready,"Delayed callback cannot affect reopened panel");
        r.Machine.contentWindow.Close();
        Check(RoughCutPanel.Current==null && !current.Commit(),"Parent window closes panel");
        r.Machine.contentWindow.Visible=true;
        var pending=r.Begin();
        r.Machine.onLoaded!(r.Machine);
        Check(!pending.Commit() && RoughCutPanel.Current==null && !r.Start.Disabled,"Loading cancels in-flight UI");
        r.Unchanged("Load retained all items");
        var moving=r.Begin();
        r.Bench.Expel(r.Machine);
        Check(!moving.Commit() && RoughCutPanel.Current==null,"Moving machine cancels");
        r.Unchanged("Machine detached");
    }

    static void Invalidate()
    {
        foreach(var slot in new[]{"work","chip","cell"})
        {
            var r=new Rig();
            var p=r.Begin();
            p.Solve();
            var source=slot=="work"?r.Work:slot=="chip"?r.ChipSlot:r.Battery;
            var item=source.childItem!;
            source.Expel(item);
            Put(source,new GameItem(item.identifier){Energy=item.Energy,TapeData=item.TapeData});
            Check(RoughCutPanel.Current==null && !p.Valid() && !p.Commit() && r.Output.childItems.Count==0 &&
                r.Cell.DrawAttempts==0 && r.Disc.TapeData==r.Raw.Encode(),"Substitution after removal "+slot);

            // Simulate a different mod replacing an item without sending native removal events.
            var fresh=r.Begin();
            fresh.Solve();
            source.childItem!.parentInventory=null;
            source.childItems[0]=new GameItem(item.identifier){Energy=item.Energy,TapeData=item.TapeData,parentInventory=source};
            Check(!fresh.Valid() && !fresh.Commit() && r.Output.childItems.Count==0,"Silent substitution "+slot);
            RoughCutPanel.Close(r.Machine);
        }
        var changes=new Dictionary<string,Action<Rig>>{
            ["lost master"]=r=>r.Disc.Owned=false, ["lost chip"]=r=>r.Chip.Owned=false,
            ["lost cell"]=r=>r.Cell.Owned=false, ["lost machine"]=r=>r.Machine.Owned=false,
            ["locked"]=r=>r.Disc.Locked=true, ["power drop"]=r=>r.Cell.Energy--,
            ["changed metadata"]=r=>r.Disc.TapeData=Tape.Raw(r.Raw.Instance,4).Encode(),
            ["output filled"]=r=>r.Fill(), ["hidden"]=r=>r.Machine.contentWindow.Visible=false,
            ["night"]=_=>CurrentConverterHelper.isNightCycle=true
        };
        foreach(var (name,change) in changes)
        {
            var r=new Rig();
            var p=r.Begin();
            p.Solve();
            change(r);
            var before=r.Disc.TapeData;
            Check(!p.Valid() && !p.Commit() && r.Cell.DrawAttempts==0 && r.Disc.TapeData==before &&
                r.Work.childItem==r.Disc && !r.Output.childItems.Contains(r.Disc),"Stale finish rejected "+name);
            CurrentConverterHelper.isNightCycle=false;
            RoughCutPanel.Close(r.Machine);
        }
    }

    static void Rollback()
    {
        var r=new Rig();
        var p=r.Begin();
        p.Solve();
        var shape=r.Disc.modifiedShape;
        r.Output.FailNextAccept=true;
        Check(!p.Commit() && p.Valid() && r.Cell.DrawAttempts==0,"Failed transfer is retryable");
        Check(r.Disc.modifiedShape==shape,"Failed transfer restores physical orientation");
        r.Unchanged("Acceptance failure restored detached master");
        r.Output.onSlotAddItemEndFunc+=(_,_,_)=>r.Chip.Owned=false;
        Check(!p.Commit() && r.Cell.DrawAttempts==0,"Ownership rechecked after transfer");
        r.Unchanged("Lost ownership rolled back before draw");
        r.Output.onSlotAddItemEndFunc=null;
        r.Chip.Owned=true;
        r.Cell.RefuseDraw=true;
        Check(!p.Commit() && p.Valid() && r.Cell.DrawAttempts==1,"Refused draw is retryable");
        r.Unchanged("Payment refusal restored raw state");
        r.Cell.RefuseDraw=false;
        r.Cell.BeforeDraw=()=>throw new IOException("stub power outage");
        try{p.Commit();}catch(IOException){}
        Check(p.Valid() && r.Cell.DrawAttempts==2 && r.Disc.modifiedShape==shape,"Power exception releases transaction");
        r.Unchanged("Draw exception restored raw state");
        r.Cell.BeforeDraw=null;
        Check(p.Commit() && r.Cell.Draws==1 && r.Cell.Energy==0 && r.Output.childItems.Single()==r.Disc,
            "Retry delivers once");
        RoughCutPanel.Close(r.Machine);
    }

    static void Main()
    {
        foreach(var (points,grade,cost) in new[]{(1,0,10),(5,0,10),(6,1,14),(11,1,14),(12,2,18),(19,2,18),(20,3,22),(32,3,22)})
        {
            var rig=new Rig();
            // A physical tape's persisted legacy rating is 1..10. Its displayed
            // complexity is derived from the recorded primary theme and traits.
            string subject=points%2==0?"real-meat-feast":"food";
            Balance.Load("complexity.theme."+subject+"="+points);
            var content=RecordingContent.Read(subject,"","",EditKind.None,false,false,300,0)!;
            rig.Disc.TapeData=Tape.Raw(Guid.NewGuid(),3,content).Encode();
            rig.Cell.Energy=cost-1;
            rig.Blocked("below cost for complexity "+points);
            Check(rig.Energy.GetText()==$"耗电量 {cost} kJ","slot price at complexity "+points);
            rig.Cell.Energy=cost;
            rig.Machine.contentWindow.openCallback!.Invoke();
            var panel=rig.Begin();
            Check(panel.Grade==grade && panel.Cost==cost,"correct grade at boundary "+points);
            panel.Solve();
            Check(panel.Commit() && rig.Cell.Energy==0 && rig.Cell.Draws==1,"correct bill at "+points);
            Check(rig.Energy.GetText()=="耗电量 — kJ","price cleared after output at "+points);
            RoughCutPanel.Close(rig.Machine);
        }
        Balance.Load(null);
        Inputs(); Normal(); Automatic(); Restore(); Cancel(); Invalidate(); Rollback();
        CustomerTests();
        Console.WriteLine($"Rough cutter regression tests passed: {count} checks (simulated game inventory, power and windows).");
    }
}
