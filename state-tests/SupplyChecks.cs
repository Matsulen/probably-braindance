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
                if(traits.Edit!=EditKind.None) edits++;
            }
            check(valid && seen.Contains("single-pov") && seen.Contains("clear-audio") && seen.Contains("heavy-gore")==black,
                "20,000 seeded supplier stocks with valid exclusive traits, no ads or mosaic: "+origin);
            bool Within(int found,int percent)=>Math.Abs(found-percent*200)<=360;
            check(counts[0]==0 && (company ? counts[1]==0 && Within(counts[2],80) && Within(counts[3],20) :
                black ? counts[1]==20_000 : counts[3]==0 && Within(counts[2],25)) &&
                Within(faults,company?0:black?65:45) && Within(edits,company?25:15),
                "source trait count guarantees and fault/edit profile rates: "+origin);
        }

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
