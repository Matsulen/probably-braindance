using BraindanceExpansion;

internal static class UpperActorChecks
{
    internal static void Run(Action<bool,string> check)
    {
        Balance.Load(null);
        check(ConfirmedThemeCatalog.Load(new ModLog()), "load professional actor catalog");
        var special = ConfirmedThemeCatalog.UpperExclusive();
        var ordinary = ConfirmedThemeCatalog.Ordinary();
        var random = new Random(7329);
        var seen = new HashSet<string>();
        var validDraws = true;
        for (int i = 0; i < 1000; i++)
        {
            validDraws &= ActorAppointments.TryDrawThemes(ActorTier.Upper, random.Next, out var upper) &&
                upper.Length == 3 && upper.Distinct().Count() == 3 && upper.All(t => t.LegalOrdinary) &&
                upper.Any(special.Contains) && upper.All(t => special.Contains(t) || ordinary.Contains(t));
            foreach (var topic in upper.Where(special.Contains)) seen.Add(topic.Id);
            validDraws &= ActorAppointments.TryDrawThemes(ActorTier.Dark, random.Next, out var dark) &&
                dark.Length == 3 && dark.Distinct().Count() == 3 && dark.All(t => t.IsBlack);
        }
        check(validDraws && seen.Count == 10 &&
            ActorAppointments.TryDrawThemes(ActorTier.Upper, _ => 0, out var forced) &&
            forced.Count(special.Contains) == 1 &&
            ActorAppointments.TryDrawThemes(ActorTier.Upper, n => n-1, out var all) && all.All(special.Contains),
            "1000 bookings per tier: at least one exclusive, all ten reachable, no dark crossover");
        foreach (var topic in special)
        {
            var raw = topic.CreateRaw(Guid.NewGuid(), 3, topic.FixedBase)!;
            var disc = Tape.Edit(raw, EditKind.RoughCut, Guid.NewGuid())!;
            var rental = Tape.Edit(disc, EditKind.Rental, Guid.NewGuid())!;
            check(topic.LegalOrdinary && !disc.Content.IsEffectivelyContraband &&
                TapeMarketRules.MayBuy(disc, false, false) && !TapeMarketRules.MayVisitForBlackTape(disc) &&
                ConfirmedThemeCatalog.SignDisc(raw, topic, _ => 0) == null &&
                !ConfirmedThemeCatalog.OrdinaryDemand(new[] { disc }).Contains(topic) &&
                !ConfirmedThemeCatalog.OrdinaryDemand(new[] { raw, rental }, true).Contains(topic) &&
                ConfirmedThemeCatalog.OrdinaryDemand(new[] { disc, disc }, true).Count(t => t == topic) == 1,
                topic.Id + " legal disc only adds one displayed upper request, never generic stock");
        }

        var validPlans = true;
        foreach (int count in new[] { 3, 4 })
        for (int i = 0; i < 500; i++)
        {
            var automatic = SupplyBalance.RollActorExtras(false, false, count, random.Next);
            var original = automatic.ToArray();
            var plans = SupplyBalance.UpperPlans(automatic, random.Next);
            validPlans &= plans.Length == 4 && plans.Last().SequenceEqual(original) &&
                plans.Select(p => p.Last()).Distinct().Count() == 4 &&
                plans.All(p => p.Length == count && p.Distinct().Count() == count &&
                    p.Take(count-1).SequenceEqual(original.Take(count-1)) &&
                    !p.Contains("heavy-gore") && !p.Contains("clear-audio") &&
                    !(p.Contains("single-pov") && p.Contains("dual-pov")));
        }
        check(validPlans, "three distinct compatible requests replace one slot at either configured extra count");

        var prior = (PlayerStore.Instance, ModHelper.Data, ModHelper.Failing, StoreStation.Day);
        try
        {
            var store = PlayerStore.Instance = new PlayerStore();
            ModHelper.Failing = false;
            var id = Guid.Parse("576bd7a6-0dd9-4e1f-951d-7ab8ddac680f");
            ActorContract Book(ActorTier tier, IEnumerable<PrimaryDefinition> topics, int portrait = 1) =>
                (portrait == ActorPortrait.LegacyVariant ? ActorContract.Start(id, tier, 10, -1, 9999, true, true, false,
                    topics.Take(3).Select(t => new ActorOption(t.Id, t.SampleBase(0))).ToArray(), portrait)
                : ActorContract.StartNew(id, tier, 10, -1, 9999, true, true, false,
                    topics.Take(3).Select(t => new ActorOption(t.Id, t.SampleBase(0))).ToArray(), portrait))!;
            ActorContract Reload() => ActorContract.Read(ModHelper.Data, ConfirmedThemeCatalog.Find)!;
            Dialogue Visit(ActorContract booking)
            {
                ModHelper.Data = booking.Encode();
                StoreStation.Day = booking.Due;
                store.Cash = 9999;
                store.Charges = 0;
                var client = store.currentClientInstance = new StoreClient();
                var page = new Dialogue();
                ActorAppointments.AddRecordingChoices(page, client, Reload());
                while (page.Next != null) page = page.Next;
                return page;
            }
            string speech="";
            Dialogue Follow(Dialogue page, int index)
            {
                var selected = page.Choices[index];
                if (!selected.Available()) throw new Exception("option unavailable: " + selected.Label);
                selected.Select();
                speech=selected.Page.Next!.Speech;
                return selected.Page.Next.LastPage;
            }

            (Dialogue Categories, Dialogue Themes, int Choice) FindTopic(Dialogue root, ActorContract contract, int index,
                int classificationIndex = 0)
            {
                var ids = contract.Options.SelectMany(option => ThemeClassification.ForTheme(option.Theme)).Distinct().ToArray();
                var category = ThemeClassification.ForTheme(contract.Options[index].Theme)[classificationIndex];
                int ordinal = Array.IndexOf(ids, category);
                var categories = root;
                for (int i = 0; i < ordinal / 2; ++i)
                {
                    if (categories.Choices.Count > 4) throw new Exception("category page exceeds native bubble limit");
                    categories = Follow(categories, categories.Choices.Count - 1);
                }
                var themes = Follow(categories, ordinal % 2);
                int slot = contract.Options.Take(index).Count(option => ThemeClassification.ForTheme(option.Theme).Contains(category));
                return (categories, themes, slot);
            }
            Dialogue Details(Dialogue root, ActorContract contract, int index)
            {
                var (_, themes, choice) = FindTopic(root, contract, index);
                return Follow(themes, choice);
            }

            var order = Book(ActorTier.Upper, special.Take(1).Concat(ordinary));
            var menu = Visit(order);
            var (categories, themeMenu, slot) = FindTopic(menu, order, 0);
            var details = Follow(themeMenu, slot);
            var first = Follow(details, 0);
            var quotes = details.Choices.Select(c => c.Label).ToArray();
            var (otherCategories, otherThemes, otherSlot) = FindTopic(menu, order, 0, 1);
            check(menu.Choices.Count <= 4 && themeMenu.Choices.Count <= 4 &&
                otherCategories.Choices.Count <= 4 && otherThemes.Choices.Count <= 4 &&
                details.Choices.Count == 4 && first.Choices.Count == 4 &&
                Follow(themeMenu, themeMenu.Choices.Count-1) == categories &&
                Follow(otherThemes, otherThemes.Choices.Count-1) == otherCategories &&
                Follow(first, 1) == details && Follow(first, 2) == themeMenu && Details(menu, order, 0) == details &&
                Follow(otherThemes, otherSlot).Choices.Select(c => c.Label).SequenceEqual(quotes) &&
                store.Charges == 0 && ModHelper.Data == order.Encode(),
                "overlapping actor categories navigate within four bubbles and preserve the same offer without charging");
            first.Choices[3].Select();
            check(Reload().State == ActorContractState.Declined && store.Charges == 0 && !first.Choices[0].Available(),
                "decline from confirmation closes the unpaid offer");
            var retry = Follow(Details(Visit(order), order, 0), 1);
            var attempt = retry.Choices[0];
            store.Cash = 0;
            attempt.Select();
            check(!attempt.Available() && retry.Choices[3].Available() && store.Charges == 0 &&
                ModHelper.Data == order.Encode(), "insufficient cash still allows declining and prevents late payment");
            store.Cash = 9999;
            ModHelper.Failing = true;
            attempt.Select();
            ModHelper.Failing = false;
            check(store.Charges == 0 && ModHelper.Data == order.Encode(), "a failed actor contract write never charges cash");

            for (int pick = 0; pick < 4; pick++)
            {
                var options = Details(Visit(order), order, 0);
                var confirm = Follow(options, pick);
                var pay = confirm.Choices[0];
                attempt.Select();
                check(options.Choices.Select(c => c.Label).SequenceEqual(quotes) && store.Charges == 0,
                    "reloading keeps upper offers stable and ignores stale callbacks " + pick);
                pay.Select();
                var saved = ModHelper.Data;
                pay.Select();
                var paid = Reload();
                var automatic = order.PlanExtras(0, false);
                var raw = paid.BuildDelivery(paid.Due, special[0], 3, false)!;
                var finished = Tape.Edit(Tape.Read(raw.Encode())!, EditKind.RoughCut, Guid.NewGuid())!;
                int noisyValue = TapeMarketRules.CommissionValue(paid.Selected!.RolledBase, paid.ExtraIds);
                int fee = (noisyValue * 60 + 50) / 100;
                string request = pick == 3 ? ExpansionMod.L("actor_upper_auto") :
                    ExpansionMod.L("content_" + paid.ExtraIds.Last());
                check(store.Charges == 1 && store.Cash == 9999-fee &&
                    quotes[pick] == ExpansionMod.L("actor_upper_trait", request, fee) &&
                    pay.Label == ExpansionMod.L("actor_upper_pay", fee) && speech.Contains(fee.ToString()) &&
                    (pick == 3 || speech.Contains(request)) && ModHelper.Data == saved && !pay.Available() &&
                    paid.Encode() == saved && paid.PortraitVariant == 1 && paid.SelectedIndex == 0 &&
                    paid.ExtraIds.Count == 3 && paid.ExtraIds.Take(2).SequenceEqual(automatic.Take(2)) &&
                    paid.ExtraIds.SequenceEqual(automatic) == (pick == 3) &&
                    raw.Content.ExtraContent.SequenceEqual(paid.ExtraIds) && !raw.Content.HasNoise &&
                    TapeMarketRules.Baseline(finished) > noisyValue && paid.Encode().StartsWith("4|") &&
                    raw.Content.PrimaryTheme == special[0].Id && paid.BuildDelivery(paid.Due-1, special[0], 3, false) == null,
                    "confirmed upper request " + pick + " charges the shown 60% of the old value once and delivers a clean master");
            }

            Balance.Load("theme.space-yacht.base_price=900\nactors.upper_extra_count=4\nactors.upper_quote_percent=45");
            check(ConfirmedThemeCatalog.Load(new ModLog()) &&
                ConfirmedThemeCatalog.Find("space-yacht")!.FixedBase == 900, "exclusive base price is configurable");
            var oldPaid = Reload();
            var recorded = oldPaid.BuildDelivery(oldPaid.Due, ConfirmedThemeCatalog.Find("space-yacht")!, 3, false)!;
            check(recorded.Content.RecordedPrimaryBase == 500 && recorded.Content.ExtraContent.Count == 3 &&
                recorded.Content.ExtraContent.SequenceEqual(oldPaid.ExtraIds) && !recorded.Content.HasNoise &&
                oldPaid.Quote(0, oldPaid.ExtraIds) == (TapeMarketRules.CommissionValue(500, oldPaid.ExtraIds) * 60 + 50) / 100,
                "paid orders keep their booked price and extras after a config change");
            var updated = Book(ActorTier.Upper, ConfirmedThemeCatalog.UpperExclusive());
            Follow(Details(Visit(updated), updated, 0), 2).Choices[0].Select();
            check(Reload().Selected!.RolledBase == 900 && Reload().ExtraIds.Count == 4 && Reload().Quote(0, Reload().ExtraIds) ==
                    (TapeMarketRules.CommissionValue(900, Reload().ExtraIds) * 45 + 50) / 100,
                "new offers honor configured prices and four slots without adding a fifth");
            Balance.Load(null);
            ConfirmedThemeCatalog.Load(new ModLog());

            var legacy = Book(ActorTier.Upper, ordinary, ActorPortrait.LegacyVariant);
            var oldMenu = Visit(legacy);
            Follow(Details(oldMenu, legacy, 2), 3).Choices[0].Select();
            check(ModHelper.Data.StartsWith("1|") && Reload().ExtraIds.SequenceEqual(legacy.PlanExtras(2, false)) &&
                Reload().Options.Select(o => o.Theme).SequenceEqual(legacy.Options.Select(o => o.Theme)) &&
                !Reload().CleanMaster && Reload().BuildDelivery(Reload().Due, ConfirmedThemeCatalog.Find(Reload().Selected!.Theme)!, 3, false)!.Content.HasNoise,
                "v1 unpaid offers keep their three original themes and automatic traits");
            var darkOrder = Book(ActorTier.Dark, ConfirmedThemeCatalog.Black());
            var darkMenu = Visit(darkOrder);
            var (_, darkThemes, darkSlot) = FindTopic(darkMenu, darkOrder, 1);
            darkThemes.Choices[darkSlot].Select();
            check(darkMenu.Choices.Count <= 4 && darkThemes.Choices.Count <= 4 && store.Charges == 1 && Reload().State == ActorContractState.AwaitingDelivery &&
                Reload().ExtraIds.SequenceEqual(darkOrder.PlanExtras(1, true)) && !Reload().CleanMaster &&
                Reload().BuildDelivery(Reload().Due, ConfirmedThemeCatalog.Find(Reload().Selected!.Theme)!, 3, false)!.Content.HasNoise &&
                store.Cash == 9999 - (TapeMarketRules.CommissionValue(Reload().Selected!.RolledBase, Reload().ExtraIds) * 75 + 50) / 100,
                "dark actor pays directly from the selected category without changing its original terms");
        }
        finally
        {
            (PlayerStore.Instance, ModHelper.Data, ModHelper.Failing, StoreStation.Day) = prior;
        }
    }
}
