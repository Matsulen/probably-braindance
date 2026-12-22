using BraindanceExpansion;

internal static class CinemaChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var ordinary = ConfirmedThemeCatalog.Ordinary();
        var source = Enumerable.Range(1,512).ToArray();
        var vertical = SpriteKeys.LegacyCinemaPixels(source,true);
        var square = SpriteKeys.LegacyCinemaPixels(source,false);
        check(vertical.Length==512 && vertical.Distinct().Count()==512 && vertical[0]==32 && vertical[511]==481 &&
            square.Length==256 && square.Count(x=>x!=0)==128 && square[64]==2 && square[191]==480,
            "legacy vertical and centered square sprite geometry");
        var titles = new HashSet<string>();
        var art = new HashSet<string>();
        check(Enumerable.Range(0,100).Count(CinemaRelease.SignOffersFilm) == 60, "60 percent cinema per stock slot");
        foreach (var theme in ordinary)
        {
            var raw = Tape.Raw(Guid.NewGuid(), 3);
            var tape = ConfirmedThemeCatalog.SignDisc(raw, theme, _=>0)!;
            var film = tape.Content.Release!;
            check(film != null && titles.Add(film.Id) && film.Theme == theme.Id && BuybackRules.IsOrdinaryFinished(tape)
                && SupplyBalance.TraitsValid(film.Traits, false) && tape.Content.ExtraContent.Single() == film.Extra
                && TapeMarketRules.MayBuy(tape,false,false),theme.Id+" legal film with a distinct title and matching tag");
            var loaded = Tape.Read(tape.Encode())!;
            string key = SpriteKeys.TapeForFootprint(loaded.Role,true,false,loaded.Content);
            art.Add(key);
            check(loaded.Encode() == tape.Encode() && loaded.Content.Release == film &&
                key == "bd-cinema-film-"+film!.Id && TapeMarketRules.Baseline(tape)==TapeMarketRules.Baseline(loaded),
                theme.Id+" roundtrip identity, art and price");
            var blank = Tape.Blank(Guid.NewGuid());
            var job = CopyJob.Start(Guid.NewGuid(),loaded,blank)!;
            var copy = Tape.Read(Tape.Finish(CopyJob.Read(job.Encode())!,loaded,blank)!.Encode())!;
            check(copy.Content.Release == film && copy.Recording == tape.Recording && copy.Instance == blank.Instance &&
                copy.Source == tape.Instance && copy.Revision == tape.Revision &&
                TapeMarketRules.Baseline(copy) == TapeMarketRules.Percent(TapeMarketRules.Baseline(tape), 80) &&
                SpriteKeys.TapeForFootprint(copy.Role,true,false,copy.Content)==key &&
                SpriteKeys.TapeForFootprint(copy.Role,false,true,copy.Content)==key+"-vertical" &&
                SpriteKeys.TapeForFootprint(copy.Role,false,false,copy.Content)==key+"-square",
                theme.Id+" copier keeps read-only edition after a mid-job save");
            check(new[]{tape,loaded,copy}.All(disc => Enum.GetValues<EditKind>().Where(RecordingContent.IsEditorOperation)
                .All(op=>Tape.GetEditStatus(disc,op) == EditStatus.ReadOnly && disc.Content.Apply(op)==null &&
                EditorJob.Start(Guid.NewGuid(),disc,1,op)==null && Tape.Edit(disc,op,Guid.NewGuid())==null)),
                theme.Id+" all chips blocked, including advertising and rental, on original and copy");
            var parts=tape.Encode().Split('|');
            parts[16]="unknown";
            check(Tape.Read(string.Join("|",parts))==null && Tape.Read(tape.Encode().Replace("|f|","|r|"))==null,
                theme.Id+" malformed cinema recording rejected");
            var forced=ConfirmedThemeCatalog.SignDisc(raw,theme,_=>0,forceOrdinary:true)!;
            check(forced.Content.Release==null && BuybackRules.IsOrdinaryFinished(forced),theme.Id+" guaranteed ordinary disc even when cinema roll would succeed");
            var normal=ConfirmedThemeCatalog.SignDisc(raw,theme,n=>n==100?60:0)!;
            check(normal.Content.Release==null && normal.Encode().StartsWith("4|") &&
                Tape.Edit(normal,EditKind.Rental,Guid.NewGuid())!=null,theme.Id+" ordinary stock retains editable v4");
        }
        check(titles.Count==22 && art.SetEquals(titles.Select(x=>"bd-cinema-film-"+x)),
            "full cinema catalog with one distinct sprite per release");
        CheckGoldEdition(check);
        var rng=new Random(111);
        for (int count=4;count<=6;count++)
        foreach (int desired in new[]{1,2})
        {
            for (int round=0;round<100;round++)
            {
                if (!ConfirmedThemeRules.TrySelectDistinct(ordinary,count,rng.Next,out var chosen)) throw new Exception("order");
                var plan=CinemaRelease.PlanDelivery(chosen.Select(x=>x.Id),desired);
                if (plan.Length!=count || plan.Where(f=>f!=null).Distinct().Count()!=desired ||
                    plan.Count(f=>f!=null)!=desired || !plan.Select((f,i)=>f==null || f.Theme==chosen[i].Id).All(x=>x))
                    throw new Exception("cinema count/identity");
            }
            check(true,$"100 orders of {count} regular slots, exactly {desired} releases");
        }

        foreach (var tier in new[]{ActorTier.Upper,ActorTier.Dark})
        {
            var options = (tier==ActorTier.Dark? ConfirmedThemeCatalog.Black():ordinary)
                .Take(3).Select(t=>new ActorOption(t.Id,t.SampleBase(0))).ToArray();
            var contract=ActorContract.Start(Guid.NewGuid(),tier,10,0,10000,true,true,false,options)!;
            var reload=ActorContract.Read(contract.Encode(),ConfirmedThemeCatalog.Find)!;
            for (int i=0;i<3;i++)
            {
                var theme=ConfirmedThemeCatalog.Find(options[i].Theme)!;
                var extras=contract.PlanExtras(i,theme.IsBlack);
                int quote=options[i].QuoteFor(extras);
                var paid=reload.Choose(i,reload.Due,quote,true,extras)!;
                var raw=ActorContract.Read(paid.Encode(),ConfirmedThemeCatalog.Find)!.BuildDelivery(paid.Due,theme,3,false)!;
                var value=TapeMarketRules.Baseline(Tape.Edit(raw,EditKind.RoughCut,Guid.NewGuid())!);
                check(reload.PlanExtras(i,theme.IsBlack).SequenceEqual(extras) &&
                    reload.Choose(i,reload.Due,quote-1,true,extras)==null &&
                    raw.Content.ExtraContent.SequenceEqual(extras) && TapeMarketRules.Baseline(raw)==TapeMarketRules.Percent(value,50)
                    && quote==(value*75+50)/100,tier+" exact quote, insufficient funds and delivery "+i);
            }
        }
    }

    private static void CheckGoldEdition(Action<bool,string> check)
    {
        var film = CinemaRelease.Gold;
        var regular = CinemaRelease.Find("restore");
        check(film.Id=="ultimate-romance" && film.Theme=="romance" && film.Sprite=="bd-cinema-gold" &&
            CinemaRelease.Catalog.Count==22 && CinemaRelease.Catalog.All(f=>f.Id!=film.Id) &&
            CinemaRelease.Find(film.Id)==null && CinemaRelease.ForTheme(film.Id)==null &&
            regular!=null && CinemaRelease.ForTheme(film.Theme)==regular &&
            CinemaRelease.PlanDelivery(new[]{film.Theme},1).Single()==regular,
            "gold edition stays out of the collection, sign stock and delivery pool without replacing the romance release");

        var physical = Guid.NewGuid();
        var recording = Guid.NewGuid();
        var original = Tape.GoldEdition(physical,recording,3);
        var encoded = original.Encode();
        var loaded = Tape.Read(encoded)!;
        check(encoded.StartsWith("7|") && encoded.EndsWith("|ultimate-romance") &&
            loaded!=null && loaded.Encode()==encoded && loaded.Instance==physical && loaded.Recording==recording &&
            loaded.Complexity==3 && loaded.Source==Guid.Empty && loaded.Role==TapeRole.Finished &&
            loaded.Content.Release==film && loaded.Content.PrimaryTheme==film.Theme &&
            SpriteKeys.TapeForFootprint(loaded.Role,true,false,loaded.Content)==film.Sprite,
            "gold edition preserves original identity, artwork and theme in v7");

        var blank = Tape.Blank(Guid.NewGuid());
        foreach (var (disc,stage) in new[]{(original,"original"),(loaded!,"reloaded")})
        {
            check(!disc.Content.IsBlack && !disc.Content.IsEffectivelyContraband &&
                TapeMarketRules.MayBuy(disc,false,false) && !TapeMarketRules.MayBuy(disc,true,false) &&
                TapeMarketRules.PrimaryContribution(disc)==5000 && TapeMarketRules.Baseline(disc)==5000 &&
                BuyerRequest.Delta(disc,false,"life",disc.Content.PrimaryTheme,"well-known")==0 &&
                BuyerRequest.Delta(disc,false,"unknown","unrelated","")==0,
                stage+" gold edition sells separately for 5000 with no theme premium or off-theme discount");
            check(disc.IsCopyProtected && CopyJob.Start(Guid.NewGuid(),disc,blank)==null &&
                Enum.GetValues<EditKind>().Where(RecordingContent.IsEditorOperation).All(op=>
                    Tape.GetEditStatus(disc,op)==EditStatus.ReadOnly && disc.Content.Apply(op)==null &&
                    EditorJob.Start(Guid.NewGuid(),disc,1,op)==null && Tape.Edit(disc,op,Guid.NewGuid())==null),
                stage+" gold edition blocks copying, editing and rental chips");
        }

        // The job and forged copy otherwise have valid IDs, including the original recording and revision.
        var jobId = Guid.NewGuid();
        var job = CopyJob.Read($"3|{jobId:N}|{physical:N}|{blank.Instance:N}|{recording:N}|3|20|{original.Revision:N}");
        check(job!=null && !job.Matches(loaded,blank) && Tape.Finish(job,loaded,blank)==null,
            "a restored copy job cannot bypass gold edition copy protection");
        var forged = encoded.Split('|');
        forged[1] = blank.Instance.ToString("N");
        forged[5] = physical.ToString("N");
        forged[6] = jobId.ToString("N");
        check(Tape.Read(string.Join("|",forged))==null,"gold edition rejects a forged v7 copy");
        foreach (var (field,value,label) in new[]{(7,Guid.NewGuid().ToString("N"),"revision"),(9,"well-known","extra"),
            (10,"noise","fault"),(14,"4999","value")})
        {
            var altered = encoded.Split('|');
            altered[field] = value;
            check(Tape.Read(string.Join("|",altered))==null,"gold edition rejects altered v7 "+label);
        }
    }
}
