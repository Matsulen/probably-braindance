using BraindanceExpansion;

internal static class ActorPortraitChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var themes = new[]
        {
            new PrimaryDefinition("food","Food",false,0,250,0,0,0),
            new PrimaryDefinition("dream","Dream",false,0,150,0,0,0),
            new PrimaryDefinition("fashion","Fashion",false,0,100,0,0,0),
        };
        PrimaryDefinition? Lookup(string id) => themes.FirstOrDefault(row=>row.Id==id);
        var options = themes.Select(theme=>new ActorOption(theme.Id,theme.FixedBase)).ToArray();
        ActorContract Contract(ActorTier tier, int index) => ActorContract.Start(Guid.NewGuid(),tier,7,-1,2000,true,true,false,options,index)!;
        var old = Contract(ActorTier.Upper,ActorPortrait.LegacyVariant);
        var dark = Contract(ActorTier.Dark,ActorPortrait.LegacyVariant);
        check(old.Encode().StartsWith("1|") && ActorContract.Read(old.Encode(),Lookup)?.PortraitKey == "femaleUpper1" &&
              dark.Encode().StartsWith("1|") && ActorContract.Read(dark.Encode(),Lookup)?.PortraitKey == "maleBM3" &&
              ActorContract.Read(dark.Encode(),Lookup)?.Encode() == dark.Encode(), "both active legacy routes keep the original encoding and sprite aliases");
        var aliases = new HashSet<string>();
        var assets = new HashSet<string>();
        foreach (ActorTier tier in Enum.GetValues<ActorTier>())
        {
            int rolls = 0;
            int[] candidates = Enumerable.Range(0, tier == ActorTier.Dark ? 10 : 9).Where(i=>tier!=ActorTier.Upper || i!=5).ToArray();
            int Roll(int n) { rolls++; if (n != candidates.Length) throw new ArgumentOutOfRangeException(nameof(n)); return n - 1; }
            check(ActorPortrait.PickForBooking(tier,_=>false,Roll) == ActorPortrait.LegacyVariant && rolls == 0,
                "no available portraits falls back safely: " + tier);
            check(ActorPortrait.PickForBooking(tier,_=>true,Roll) == candidates[^1] && rolls == 1 &&
                Enumerable.Range(0,candidates.Length).Select(i=>ActorPortrait.PickForBooking(tier,_=>true,_=>i)).SequenceEqual(candidates),
                "one uniform draw exposes all portraits for the selected route: " + tier);
            check(ActorPortrait.PickForBooking(tier,_=>true,_=>-1) == ActorPortrait.LegacyVariant &&
                ActorPortrait.PickForBooking(tier,_=>true,n=>n) == ActorPortrait.LegacyVariant,
                "out-of-range draw cannot alias a valid current portrait: " + tier);
            check(ActorPortrait.PickForBooking(tier,i=>i!=2,_=>0,0,1)==3 &&
                ActorPortrait.PickForBooking(tier,i=>i==2,_=>0,2,2)==2 &&
                ActorPortrait.PickForBooking(tier,i=>i<2,_=>0,0,1)==1, "partial pool remains usable: "+tier);
            foreach (int last in candidates)
                check(Enumerable.Range(0,candidates.Length-1).Select(i=>
                    ActorPortrait.PickForBooking(tier,_=>true,_=>i,last,last)).SequenceEqual(candidates.Where(i=>i!=last))
                    && ActorPortrait.PickForBooking(tier,_=>true,_=>0,-1,last)!=last,
                    "new orders skip the last confirmed portrait, including a pre-booking reload: "+tier+"/"+last);
            foreach (int i in candidates)
            {
                var reserved = Contract(tier,i);
                var fresh = ActorContract.Read(reserved.Encode(),Lookup)!;
                var accepted = fresh.Choose(0,8,500,true,new[]{"clear-audio"})!;
                var reloaded = ActorContract.Read(accepted.Encode(),Lookup)!;
                var afterDelivery = reloaded.MarkDelivered(true);
                var declined = fresh.Decline(8)!;
                check(reserved.Encode().StartsWith("2|") && fresh.PortraitVariant == i && accepted.PortraitKey == reserved.PortraitKey &&
                    reloaded.PortraitKey == reserved.PortraitKey && afterDelivery.PortraitKey == reserved.PortraitKey &&
                    declined.PortraitKey == reserved.PortraitKey && aliases.Add(reserved.PortraitKey) &&
                    assets.Add(ActorPortrait.AssetKey(tier,i)),
                    "fixed, route-distinct portrait persists through reload, acceptance, return and decline: " + tier + "/" + (i+1));
            }
            var v2Tokens = Contract(tier,0).Encode().Split('|');
            v2Tokens[^1] = ActorPortrait.VariantCount(tier).ToString();
            check(ActorContract.Read(string.Join("|",v2Tokens),Lookup) == null,
                "not a valid index for either route: " + tier);
        }
        var historical = Contract(ActorTier.Dark, ActorPortrait.RetiredEditorVariant);
        var historicalReload = ActorContract.Read(historical.Encode(),Lookup);
        check(historicalReload?.PortraitVariant == 3 && historicalReload.PortraitKey == "braindance_expansion.actor.dark.4" &&
            ActorPortrait.AssetKey(ActorTier.Dark, ActorPortrait.RetiredEditorVariant) == "bd-dark-actor-4" &&
            ActorPortrait.IsBookable(ActorTier.Dark, 3) && ActorPortrait.IsBookable(ActorTier.Upper, 3),
            "historical dark #04 keeps its index, now mapped to a bookable replacement");
        var former = Contract(ActorTier.Upper,5);
        var restored = ActorContract.Read(former.Encode(),Lookup)!;
        check(restored.PortraitVariant == 5 && restored.Encode() == former.Encode() && restored.PortraitKey == former.PortraitKey &&
            restored.PortraitKey != "braindance_expansion.actor.upper.6" && aliases.Contains(restored.PortraitKey) &&
            !assets.Contains("bd-upper-actor-6") && ActorPortrait.IsBookable(ActorTier.Dark,5),
            "former upper #06 gets a stable replacement without rewriting the reservation or sharing the sister portrait");
        check(aliases.Count == 18 && assets.Count == 18 &&
            ActorPortrait.ForTier(ActorTier.Upper,0) == "braindance_expansion.actor.upper.1" &&
            ActorPortrait.ForTier(ActorTier.Dark,0) == "braindance_expansion.actor.dark.1" &&
            ActorPortrait.AssetKey(ActorTier.Upper,4) == "bd-upper-actor-5" &&
            ActorPortrait.AssetKey(ActorTier.Dark,4) == "bd-dark-actor-5",
            "no alias or resource crossover across identical saved indexes");
    }
}
