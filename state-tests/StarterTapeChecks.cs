using BraindanceExpansion;

internal static class StarterTapeChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var themes = new[] {
            new PrimaryDefinition("interview", "访谈", false, 0, 100, 0, 0, 0),
            new PrimaryDefinition("vacation", "度假", false, 0, 0, 100, 500, 25),
            new PrimaryDefinition("rescue", "救援", false, 0, 200, 0, 0, 0),
            new PrimaryDefinition("contraband", "黑超梦", true, 3, 100, 0, 0, 0)
        };
        var eligible = themes.Append(new PrimaryDefinition("racing", "赛车", false, 0, 250, 0, 0, 0))
            .Append(new PrimaryDefinition("sex", "高级", false, 0, 250, 0, 0, 0)).ToArray();
        int choices=1;
        var masters = new List<Tape>();
        for(int i=0;i<choices;i++)
        {
            int choice=i;
            var raw=StarterTapeRules.ChooseRaw(eligible,Guid.NewGuid(),2,n=>{choices=n;return choice;})!;
            masters.Add(Tape.Read(raw.Encode())!);
        }
        check(masters.Count>=2 && masters.All(t=>t.Role==TapeRole.Raw && !t.Content.IsBlack &&
                t.Content.HasNoise && TapeComplexity.Score(t)<6 && t.Source==Guid.Empty &&
                t.Recording==Guid.Empty && t.Content.Edits==EditKind.None),
            "shop and apprentice give ordinary first-grade raw masters without prior edits");
        check(masters.All(t=>{
            var edited=Tape.Edit(t,EditKind.RoughCut,Guid.NewGuid())!;
            int value=TapeMarketRules.Baseline(edited);
            return value>=125 && value<=150 && TapeMarketRules.Baseline(t)==TapeMarketRules.Percent(value,50);
        }),"starter master price follows normal rough cutting and raw valuation");
        check(StarterTapeRules.ChooseRaw(themes.Where(t=>t.IsBlack),Guid.NewGuid(),2,_=>0)==null &&
            StarterTapeRules.ChooseRaw(eligible,Guid.NewGuid(),2,n=>n)==null,
            "empty and invalid starter draws never generate contraband or dummy items");
        var tapes = new List<Tape>();
        int count = 1;
        for (int i = 0; i < count; i++)
        {
            int index = i;
            tapes.Add(StarterTapeRules.Choose(themes, Guid.NewGuid(), Guid.NewGuid(), 2, n =>
            {
                count = n;
                return index;
            })!);
        }
        check(tapes.Count > 2 && tapes.Select(t => t.Content.PrimaryTheme).Distinct().Count() > 1 &&
              tapes.All(t => t.Role == TapeRole.Finished && !t.Content.IsBlack &&
                  t.Content.ExtraContent.Count == 1 && t.Content.Faults.Count == 1 &&
                  TapeMarketRules.Baseline(t) == TapeMarketRules.MinimumPrice),
              "every default starter roll yields an ordinary finished tape at the shared minimum");
        check(tapes.All(t => {
            var source = Tape.Read(t.Encode())!;
            var blank = Tape.Blank(Guid.NewGuid());
            var copy = Tape.Finish(CopyJob.Start(Guid.NewGuid(), source, blank)!, source, blank)!;
            return TapeMarketRules.Baseline(copy)==TapeMarketRules.Percent(TapeMarketRules.Baseline(source),80);
        }), "legacy starter prices survive saves and new copies get the normal 80 percent valuation");
        Balance.Load("tape.price.minimum=275");
        try
        {
            var raised = StarterTapeRules.Choose(themes, Guid.NewGuid(), Guid.NewGuid(), 2, _ => 0)!;
            check(TapeMarketRules.Baseline(raised) == 275, "starter uses configured ordinary minimum");
            var fallback=StarterTapeRules.ChooseRaw(eligible,Guid.NewGuid(),2,_=>0)!;
            check(TapeMarketRules.Baseline(Tape.Edit(fallback,EditKind.RoughCut,Guid.NewGuid())!)==275,
                  "custom price floors never prevent a legal low-complexity master grant");
        }
        finally { Balance.Load(null); }
    }
}
