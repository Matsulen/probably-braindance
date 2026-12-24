using BraindanceExpansion;

internal static class SupplyChecks
{
    internal static void Run(Action<bool,string> check)
    {
        bool[] bools = { false, true };
        var blankBase = from a in bools from b in bools select SupplyBalance.BlankStock(a,b,false,false);
        check(blankBase.SequenceEqual(new[] {1,2,2,3}) && SupplyBalance.BlankStock(false,false,true,true) == 3 &&
            SupplyBalance.BlankStock(true,true,true,true) == 5 && TrialTuning.BlankValue == 25,
            "Jackson blank batch follows native stock increments and original price");
        check(Enumerable.Range(0,100).Count(i=>SupplyBalance.PlayerFor(StockChannel.Jackson,_=>i)==PlayerCatalog.BasicId)==25 &&
            Enumerable.Range(0,100).All(i=>SupplyBalance.PlayerFor(StockChannel.Jackson,_=>i) is null or PlayerCatalog.BasicId),
            "Jackson only stocks BDD-100 with 25 percent odds");
        CountDevices(StockChannel.Scavenger,10,new[]{82,16,2});
        CountDevices(StockChannel.Thief,12,new[]{65,30,5});
        CountDevices(StockChannel.BetterFeel,100,new[]{80,18,2});

        void CountDevices(StockChannel origin, int chance, int[] tiers)
        {
            var tally = new Dictionary<string,int>();
            for (int a=0;a<100;a++)
            for (int b=0;b<100;b++)
            {
                var rolls = new Queue<int>(origin == StockChannel.BetterFeel ? new[]{b} : new[]{a,b});
                string? sku = SupplyBalance.PlayerFor(origin,_=>rolls.Dequeue());
                if (sku != null) tally[sku] = tally.GetValueOrDefault(sku)+1;
            }
            check(PlayerCatalog.All.Select(p=>tally.GetValueOrDefault(p.Id)).SequenceEqual(tiers.Select(x=>x*chance)),
                "exact offer and tier weights: "+origin);
        }

        foreach (bool black in bools)
        {
            string[] extras = Enumerable.Range(0,25).Select(i=>SupplyBalance.RequestExtra(black,n=>i%n)).Distinct().ToArray();
            check(extras.All(x=>x.Length>0 && TapeMarketRules.IsKnownTrait(x)) && extras.Contains("heavy-gore")==black,
                "mandatory visible request scoped by buyer: "+black);
        }

        foreach(var origin in Enum.GetValues<FinishedSupplier>())
        {
            bool black=origin==FinishedSupplier.BlackLamp, company=origin==FinishedSupplier.BetterFeel;
            var random=new Random(700+(int)origin);
            int[] counts=new int[4];
            int faults=0, edits=0;
            int[] faultCounts=new int[4];
            var seen=new HashSet<string>();
            bool valid=true;
            for(int i=0;i<20_000;i++)
            {
                var traits=SupplyBalance.RollTraits(origin,n=>random.Next(n));
                valid &= SupplyBalance.TraitsValid(traits,black) && !traits.Edit.HasFlag(EditKind.Mosaic) &&
                    !traits.Edit.HasFlag(EditKind.ExplicitAdvertising) && !traits.Edit.HasFlag(EditKind.HiddenAdvertising);
                string[] extras=traits.Extras.Split(',',StringSplitOptions.RemoveEmptyEntries);
                counts[extras.Length]++;
                seen.UnionWith(extras);
                if(traits.Faults.Length!=0) faults++;
                faultCounts[traits.Faults.Split(',',StringSplitOptions.RemoveEmptyEntries).Length]++;
                if(traits.Edit!=EditKind.None) edits++;
            }
            check(valid && seen.Contains("single-pov") && seen.Contains("clear-audio") && seen.Contains("heavy-gore")==black,
                "20,000 seeded supplier stocks with valid exclusive traits, no ads or mosaic: "+origin);
            bool Within(int found,int percent)=>Math.Abs(found-percent*200)<=360;
            check(counts[0]==0 && (company ? counts[1]==0 && Within(counts[2],80) && Within(counts[3],20) :
                black ? counts[1]==20_000 : counts[3]==0 && Within(counts[2],25)) &&
                Within(faults,company?0:black?90:origin==FinishedSupplier.Cheap?100:80) && Within(edits,company?25:15),
                "source trait count guarantees and fault/edit profile rates: "+origin);
        }

        foreach(var (source, day, expected) in new[]{
            (FinishedSupplier.BuybackSign,1,new[]{20,50,30,0}),
            (FinishedSupplier.BuybackSign,15,new[]{40,45,15,0}),
            (FinishedSupplier.BuybackSign,40,new[]{55,35,10,0}),
            (FinishedSupplier.BlackLamp,1,new[]{10,35,40,15}),
            (FinishedSupplier.BlackLamp,15,new[]{20,40,30,10}),
            (FinishedSupplier.BlackLamp,40,new[]{35,45,15,5}),
            (FinishedSupplier.Cheap,1,new[]{0,15,55,30})
        }) check(Enumerable.Range(0,100).GroupBy(i=>SupplyBalance.FaultCount(source,day,_=>i))
            .ToDictionary(g=>g.Key,g=>g.Count()).OrderBy(x=>x.Key).Select(x=>x.Value)
            .SequenceEqual(expected.Where(x=>x>0)), $"exact defect distribution {source} day {day}");
        foreach(var fault in FaultCatalog.All)
        {
            var clean=RecordingContent.Read("sex","single-pov","",EditKind.None,false,false,600,0)!;
            var damaged=RecordingContent.Read("sex","single-pov",fault.Id,EditKind.None,false,false,600,0)!;
            var t=Tape.Raw(Guid.NewGuid(),2,damaged);
            var disc=Tape.Edit(t,EditKind.RoughCut,Guid.NewGuid())!;
            var saved=Tape.Read(disc.Encode())!;
            var repaired=Tape.Edit(saved,fault.Repair,Guid.NewGuid())!;
            check(TapeMarketRules.TraitValue(fault.Id)==fault.Value && TapeComplexity.Trait(fault.Id)==fault.Complexity &&
                saved.Content.Faults.SequenceEqual(new[]{fault.Id}) &&
                repaired.Content.Faults.Count==0 && repaired.Content.HasEdit(fault.Repair) &&
                repaired.Content.ExtraContent.SequenceEqual(clean.ExtraContent) &&
                TapeMarketRules.Baseline(repaired)-TapeMarketRules.Baseline(saved)==-fault.Value+TapeMarketRules.EditValue(fault.Repair) &&
                Tape.Edit(repaired,fault.Repair,Guid.NewGuid())==null,
                "repair, valuation, complexity, save roundtrip and non-stacking: "+fault.Id);
        }
        var multi=RecordingContent.Read("sex","single-pov","low-picture-quality,screen-tearing,poor-quality",EditKind.None,false,false,600,0)!;
        var damagedDisc=Tape.Edit(Tape.Raw(Guid.NewGuid(),2,multi),EditKind.RoughCut,Guid.NewGuid())!;
        var editedDisc=Tape.Edit(damagedDisc,EditKind.FootageRepair,Guid.NewGuid())!;
        check(editedDisc.Content.Faults.SequenceEqual(new[]{"poor-quality"}) &&
            editedDisc.Content.HasEdit(EditKind.FootageRepair) &&
            TapeMarketRules.Baseline(editedDisc)-TapeMarketRules.Baseline(damagedDisc)==350 &&
            TapeComplexity.Score(damagedDisc)==1 && TapeComplexity.Score(editedDisc)>1,
            "one repair clears only its two mapped faults without losing other traits");
        var legacyClean=Tape.Edit(Tape.Edit(Tape.Raw(Guid.NewGuid(),2,RecordingContent.Read("sex","single-pov","",EditKind.None,false,false,600,0)!),EditKind.RoughCut,Guid.NewGuid()),EditKind.FootageRepair,Guid.NewGuid())!;
        var legacyFields=legacyClean.Encode().Split('|');
        legacyFields[10]="low-picture-quality";
        var legacyDisc=Tape.Read(string.Join("|",legacyFields))!;
        var fixedLegacy=Tape.Edit(legacyDisc,EditKind.FootageRepair,Guid.NewGuid())!;
        check(fixedLegacy.Content.Edits==legacyDisc.Content.Edits && fixedLegacy.Content.Faults.Count==0 &&
            TapeMarketRules.Baseline(fixedLegacy)-TapeMarketRules.Baseline(legacyDisc)==100,
            "old discs with a preexisting repair edit can clear a conflicting fault once without doubling the edit");
        var race=Tape.Edit(Tape.Raw(Guid.NewGuid(),2,RecordingContent.Read("racing","dual-pov,celebrity-recording","noise,low-picture-quality",EditKind.None,false,false,250,0)!),EditKind.RoughCut,Guid.NewGuid())!;
        var repairJob=EditorJob.Start(Guid.NewGuid(),race,10,EditKind.Denoise)!;
        var repairedRace=Tape.Edit(race,EditKind.Denoise,Guid.NewGuid())!;
        check(TapeComplexity.Score(race)==6 && repairJob.Workload==15 && EditorTuning.Remaining(0,repairJob.Workload,EditorTuning.BaseSpeed)==1 &&
            TapeComplexity.Score(repairedRace)==9 && repairedRace.Content.Faults.SequenceEqual(new[]{"low-picture-quality"}),
            "damaged race recording repairs in one night and retains unrelated fault");
        var oldTarget=repairJob.AdvanceNight().Encode().Split('|');oldTarget[8]="20";
        var oldJob=EditorJob.Read(string.Join("|",oldTarget))!;
        check(oldJob.Workload==20 && oldJob.Matches(race,10,EditKind.Denoise),"in-flight old job retains prior workload");
        var floorDisc=Tape.Edit(Tape.Raw(Guid.NewGuid(),2,RecordingContent.Read("racing","","screen-shake",EditKind.None,false,false,150,0)!),EditKind.RoughCut,Guid.NewGuid())!;
        check(TapeMarketRules.Baseline(floorDisc)==100 && TapeMarketRules.Baseline(Tape.Edit(floorDisc,EditKind.Stabilization,Guid.NewGuid())!)==250,
            "fault discount respects the 100-credit value floor and repair restores true value");
        var actorRandom=new Random(1219);
        foreach(bool dark in bools)
        {
            bool valid=true,sawGore=false;
            foreach(int setting in new[]{-100,1,2,3,4,100})
            for(int i=0;i<200;i++)
            {
                var rows=SupplyBalance.RollActorExtras(dark,dark,setting,max=>actorRandom.Next(max));
                sawGore |= rows.Contains("heavy-gore");
                valid &= !rows.Contains("clear-audio") && rows.Length==Math.Clamp(setting,dark?2:3,4) && rows.Distinct().Count()==rows.Length &&
                    !(rows.Contains("single-pov") && rows.Contains("dual-pov"));
            }
            check(valid && sawGore==dark,"actor tier minimum/cap, compatible traits, gore limited to black: "+dark);
        }

        var food=new PrimaryDefinition("food","Food",false,0,250,0,0,0);
        var deluxeRaw = food.CreateRaw(Guid.NewGuid(), 2, 250, TapeMarketRules.LuxuryTrait);
        var deluxe = Tape.FromRecordedSupplier(deluxeRaw, Guid.NewGuid())!;
        var deluxeReload = Tape.Read(deluxe.Encode());
        var blank = Tape.Blank(Guid.NewGuid())!;
        var luxuryCopyJob = CopyJob.Start(Guid.NewGuid(), deluxe, blank)!;
        var deluxeCopy = Tape.Finish(luxuryCopyJob, deluxe, blank);
        var plain = food.CreateFinished(Guid.NewGuid(), Guid.NewGuid(), 2, 250)!;
        check(TapeMarketRules.HasLuxuryType(deluxe) && TapeMarketRules.HasLuxuryType(deluxeReload) &&
            TapeMarketRules.HasLuxuryType(deluxeCopy) && !TapeMarketRules.HasLuxuryType(plain) &&
            !TapeMarketRules.HasLuxuryType(blank) && !TapeMarketRules.HasLuxuryType(deluxeRaw) &&
            TapeMarketRules.Baseline(deluxe) == TapeMarketRules.Baseline(plain),
            "luxury category follows the saved extra on finished originals and copies without an invented credit bonus");
        check(SupplyBalance.TraitsValid(new SuppliedTraits(TapeMarketRules.LuxuryTrait, "", EditKind.None), false) &&
            BuyerRequest.Delta(deluxe, false, "", "food", TapeMarketRules.LuxuryTrait) == 30,
            "luxury is a valid supply trait and can satisfy ordinary requested extras");
        var prior=food.CreateFinished(Guid.NewGuid(),Guid.NewGuid(),2,250)!;
        var current=food.CreateFinished(Guid.NewGuid(),Guid.NewGuid(),2,250,
            new SuppliedTraits("clear-audio,well-known","low-picture-quality",EditKind.PremiumEdit))!;
        var reload=Tape.Read(current.Encode());
        check(prior.Content.Faults.Count==0 && prior.Content.ExtraContent.Count==0 &&
            reload?.Content.ExtraContent.SequenceEqual(new[]{"clear-audio","well-known"})==true &&
            reload.Content.Faults.SequenceEqual(new[]{"low-picture-quality"}) &&
            reload.Content.Edits==EditKind.PremiumEdit && TapeMarketRules.Baseline(reload)==600,
            "unmodified stock and current traits round-trip without duplicate perk");
        foreach(var incompatible in new[]{
            new SuppliedTraits("single-pov,dual-pov","",EditKind.None),
            new SuppliedTraits("single-pov,clear-audio,dual-pov","",EditKind.None),
            new SuppliedTraits("high-picture-quality","low-picture-quality",EditKind.None),
            new SuppliedTraits("","rough-cut",EditKind.PremiumEdit),
            new SuppliedTraits("","noise",EditKind.Dolby),
            new SuppliedTraits("","",EditKind.HiddenAdvertising)})
            check(food.CreateFinished(Guid.NewGuid(),Guid.NewGuid(),2,250,incompatible)==null,
                "reject invalid traits, faults or edits: "+incompatible.Extras+incompatible.Faults+incompatible.Edit);
        var blackTopic=new PrimaryDefinition("murder","Black",true,3,1500,0,0,0);
        var suppliedBlack=blackTopic.CreateFinished(Guid.NewGuid(),Guid.NewGuid(),2,1500,
            new SuppliedTraits("heavy-gore","noise",EditKind.Stabilization))!;
        var masked=Tape.Edit(suppliedBlack,EditKind.Mosaic,Guid.NewGuid())!;
        check(suppliedBlack.Content.HasSpecialTag && suppliedBlack.Content.EffectiveContrabandLevel==3 &&
            suppliedBlack.Content.HasNoise && TapeMarketRules.Baseline(suppliedBlack)==1800 &&
            masked.Content.IsBlack && masked.Content.EffectiveContrabandLevel==0 &&
            masked.Content.ExtraContent.Contains("heavy-gore") && TapeMarketRules.Baseline(masked)==1500,
            "black seller status and applicable special premium survive except where mosaic explicitly masks");
        var copyJob=CopyJob.Start(Guid.NewGuid(),current,Tape.Blank(Guid.NewGuid()))!;
        var copy=Tape.Finish(copyJob,current,Tape.Blank(copyJob.CarrierId))!;
        check(copy.Content.ExtraContent.SequenceEqual(current.Content.ExtraContent) &&
            copy.Content.Faults.SequenceEqual(current.Content.Faults) && copy.Content.Edits==current.Content.Edits &&
            copy.Instance!=current.Instance,"copy preserves seller traits without reroll");
    }
}
