using BraindanceExpansion;

internal static class BuyerRequestChecks
{
    // Substitute only the native price API. This shelf has no retail flag or temporary features.
    internal static long GetCurrentValue(this GameItem item, bool useMarkup, bool children, bool events,
        bool forceMarkup, long extraMarketMod)
    {
        if (useMarkup || !children || !events) throw new InvalidOperationException("unexpected counter price flags");
        return (long)Math.Round(250m * (100 + (forceMarkup ? 15 : 0) + extraMarketMod) / 100m);
    }

    internal static void Run(Action<bool,string> check)
    {
        Balance.Load(null);
        check(ConfirmedThemeCatalog.Load(new ModLog()), "load display request catalog");
        var street = ConfirmedThemeCatalog.Street()[0];
        var exclusive = ConfirmedThemeCatalog.UpperExclusive()[0];
        var general = ConfirmedThemeCatalog.Ordinary();
        var black = ConfirmedThemeCatalog.Black()[0];
        Tape Raw(PrimaryDefinition theme, string tag = "") =>
            theme.CreateRaw(Guid.NewGuid(), 2, theme.SampleBase(0), tag)!;
        Tape Finish(PrimaryDefinition theme, string tag = "") =>
            Tape.Edit(Raw(theme, tag), EditKind.RoughCut, Guid.NewGuid())!;
        var local = Finish(street, "vertigo");
        var premium = Finish(exclusive, "eva");
        var common = Finish(general[0]);
        var censored = Tape.Edit(Finish(black), EditKind.Mosaic, Guid.NewGuid())!;
        var blocked = new[] { Raw(street), Tape.Blank(Guid.NewGuid()), Finish(black) };
        var rng = new Random(9275);
        foreach (bool upper in new[] { false, true })
        {
            bool good = true;
            for (int i = 0; i < 500; i++)
            {
                var demand = BuyerRequest.Draw(blocked.Append(local).Append(local).Append(premium).ToArray(), upper, rng.Next);
                var fallback = BuyerRequest.Draw(blocked, upper, rng.Next);
                good &= ThemeClassification.ForTheme(street.Id).Concat(ThemeClassification.ForTheme(exclusive.Id)).Contains(demand.Classification) &&
                    (!ThemeClassification.ForTheme(demand.Theme).Contains(demand.Classification)) &&
                    (demand.Theme != exclusive.Id || upper) && SupplyBalance.IsOrdinaryRequestExtra(demand.Extra) &&
                    general.Any(t => t.Id == fallback.Theme) && fallback.Classification.Length > 0;
            }
            check(good, "500 draws prioritize visible classifications, then widen the demand with one subject: upper=" + upper);
        }
        check(BuyerRequest.Draw(new[]{local,local,local,common},false,n=>n-1) ==
              BuyerRequest.Draw(new[]{local,common},false,n=>n-1),
            "duplicates do not alter the classification or extra selection");
        check(ThemeClassification.ForTheme(black.Id).Contains(BuyerRequest.Draw(new[]{censored},false,_=>0).Classification),
            "a legally censored black tape can seed the visible classification");
        check(Enumerable.Range(0,100).Count(i=>BuyerRequest.Draw(new[]{local},false,n=>n==100?i:0).Extra=="vertigo")==25,
            "25 percent targeted trait rolls, with independent normal pool otherwise");

        var localCategory = ThemeClassification.ForTheme(street.Id)[0];
        var missingCategory = ThemeClassification.ForTheme(general[0].Id).First(c=>!ThemeClassification.ForTheme(street.Id).Contains(c));
        check(BuyerRequest.Match(local,false,localCategory,"unrelated","vertigo",false)==BuyerMatch.Full &&
            BuyerRequest.Match(local,false,missingCategory,street.Id,"vertigo",false)==BuyerMatch.Full &&
            BuyerRequest.Match(local,false,localCategory,street.Id,"",false)==BuyerMatch.Full &&
            BuyerRequest.Match(local,false,localCategory,street.Id,"eva",false)==BuyerMatch.Partial &&
            BuyerRequest.Match(local,false,missingCategory,street.Id,"eva",false)==BuyerMatch.Partial &&
            BuyerRequest.Match(local,false,missingCategory,"unrelated","vertigo",false)==BuyerMatch.None &&
            BuyerRequest.Match(local,false,"","","vertigo",false)==BuyerMatch.None,
            "heart requires a requested category or subject, then the bonus only if requested");
        var illegal = Finish(black,"vertigo");
        check(BuyerRequest.Match(illegal,true,"","","vertigo",true)==BuyerMatch.Full &&
            BuyerRequest.Match(illegal,true,"","","eva",true)==BuyerMatch.None &&
            BuyerRequest.Match(illegal,true,"","","",true)==BuyerMatch.None &&
            BuyerRequest.Match(illegal,false,"",black.Id,"vertigo",true)==BuyerMatch.None &&
            BuyerRequest.Match(local,false,localCategory,street.Id,"vertigo",true)==BuyerMatch.None &&
            BuyerRequest.Match(local,true,"","","vertigo",false)==BuyerMatch.None &&
            BuyerRequest.Match(censored,false,"",black.Id,"",false)==BuyerMatch.Full &&
            blocked.All(t=>BuyerRequest.Match(t,false,"",t.Content.PrimaryTheme,"",false)==BuyerMatch.None) &&
            BuyerRequest.Match(null,false,localCategory,street.Id,"",false)==BuyerMatch.None,
            "black buyer's only preference, sale eligibility, censored, raw, blank and unreadable discs");
        check(BuyerRequest.Delta(local,false,localCategory,"unrelated","vertigo")==30 &&
            BuyerRequest.Delta(local,false,missingCategory,street.Id,"vertigo")==30 &&
            BuyerRequest.Delta(local,false,localCategory,street.Id,"vertigo")==30 &&
            BuyerRequest.Delta(local,false,localCategory,"unrelated","")==15 &&
            BuyerRequest.Delta(local,false,missingCategory,"unrelated","vertigo")==-10,
            "category-only, subject-only and both qualify with one premium; an extra alone does not erase the discount");
        check(ShowcaseRanking.OrdinaryBudget(0,_=>0)==250 && ShowcaseRanking.OrdinaryBudget(0,n=>n-1)==400 &&
            ShowcaseRanking.OrdinaryBudget(13,n=>n-1)==403 && ShowcaseRanking.OrdinaryBudget(16,_=>0)==254,
            "ordinary buyer budget rolls 250 to 400 inclusive plus one per four days");
        var shelf = new GameItem("braindance_carrier");
        check(BuyerRequest.CounterPrice(shelf, true, 0)==288 && BuyerRequest.CounterPrice(shelf, false, 0)==250 &&
            BuyerRequest.CounterPrice(shelf, true, 15)==325 && BuyerRequest.CounterPrice(shelf)==250,
            "a 270-credit buyer can request a 250-credit disc only without retail markup or added market costs");
        var variants = Enumerable.Range(0,4).Select(i=>BuyerRequest.GreetingSuffix(_=>i)).ToArray();
        var titles = new[]{"category","subject","extra"};
        check(variants.Distinct().Count()==4 && variants.All(k=>
            ExpansionMod.L("buyer_regular_greet"+k).Length>0 &&
            titles.All(title => ExpansionMod.L("buyer_regular_request_extra"+k,titles[0],titles[1],titles[2]).Contains(title))),
            "original greeting plus three paired requests accept the formatted list");
        try
        {
            Balance.Load("buyers.ordinary.themePricePercent=107\nbuyers.ordinary.themeExtraPricePercent=122\n" +
                "buyers.match.finalPricePercent=110\nbuyers.ordinary.budget_base=275\nbuyers.ordinary.budget_bonus=0\n" +
                "buyers.ordinary.display_extra_chance=0\nsupply.buyback_single_discount_percent=5");
            check(BuyerRequest.Delta(local,false,localCategory,"unrelated","vertigo")==22 &&
                BuyerRequest.Delta(local,false,missingCategory,street.Id,"eva")==7 &&
                BuyerRequest.Delta(Finish(black,"vertigo"),true,"","unrelated","vertigo")==10 &&
                ShowcaseRanking.OrdinaryBudget(0,n=>n-1)==275 &&
                BuyerRequest.Draw(new[]{local},false,_=>0).Extra!="vertigo" && BuybackRules.SingleDiscount==5,
                "ordinary pricing, black tips, budget, extra targeting and single purchase configuration are separate");
        }
        finally { Balance.Load(null); }
    }
}
