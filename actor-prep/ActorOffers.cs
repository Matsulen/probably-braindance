using System;
using System.Linq;

namespace BraindanceExpansion
{
    internal static partial class ActorAppointments
    {
        private static string ContractKey(ActorTier tier) => tier == ActorTier.Upper ? "actor_upper_contract_v1" : "actor_dark_contract_v1";
        private static ActorContract? Read(ActorTier tier) =>
            ActorContract.Read(ModHelper.GetModData(ExpansionMod.Id, ContractKey(tier), ""), ConfirmedThemeCatalog.Find);
        private static void Write(ActorContract contract) =>
            ModHelper.SetModData(ExpansionMod.Id, ContractKey(contract.Tier), contract.Encode());

        internal static bool TryDrawThemes(ActorTier tier, Func<int, int> roll, out PrimaryDefinition[] rows)
        {
            if (tier == ActorTier.Dark)
                return ConfirmedThemeRules.TrySelectDistinct(ConfirmedThemeCatalog.Black(), 3, roll, out rows);

            var exclusive = ConfirmedThemeCatalog.UpperExclusive();
            var pool = ConfirmedThemeCatalog.Ordinary().Concat(exclusive).ToArray();
            if (!ConfirmedThemeRules.TrySelectDistinct(pool, 3, roll, out rows) || exclusive.Length == 0) return false;
            if (rows.Any(row => ConfirmedThemeCatalog.IsUpperExclusive(row.Id))) return true;
            // Replace a random slot only if all three draws were ordinary.
            int slot = roll(rows.Length), pick = roll(exclusive.Length);
            if (slot < 0 || slot >= rows.Length || pick < 0 || pick >= exclusive.Length) return false;
            rows[slot] = exclusive[pick];
            return true;
        }

        internal static void AddRecordingChoices(Dialogue first, StoreClient client, ActorContract contract)
        {
            string chooseTheme = contract.Sponsored ? "actor_first_select" : "actor_select_quote";
            var groups = contract.Options.SelectMany((option, index) =>
                ThemeClassification.ForTheme(option.Theme).Select(category => (category, index)))
                .GroupBy(offer => offer.category, StringComparer.Ordinal)
                .Select(group => (Category: group.Key, Indices: group.Select(offer => offer.index).Distinct().ToArray()))
                .ToArray();
            // Retain access to pre-update bookings if their theme has no configured classification.
            if (groups.Length == 0 || groups.SelectMany(group => group.Indices).Distinct().Count() != contract.Options.Count)
            {
                var menu = DialoguePages.Append(first.NextDialogue(), client.displayName, ExpansionMod.L(chooseTheme));
                for (int i = 0; i < contract.Options.Count; i++) AddThemeChoice(menu, client, contract, i);
                AddDecline(menu, client, contract);
                return;
            }

            const int categoriesPerPage = 2;
            var roots = new Dialogue[(groups.Length + categoriesPerPage - 1) / categoriesPerPage];
            roots[0] = first.NextDialogue();
            for (int i = 1; i < roots.Length; i++) roots[i] = new Dialogue();
            for (int i = 0; i < roots.Length; i++)
            {
                int pageIndex = i;
                var menu = DialoguePages.Append(roots[i], client.displayName, ExpansionMod.L("actor_category_prompt"));
                foreach (var group in groups.Skip(i * categoriesPerPage).Take(categoriesPerPage))
                {
                    AddLink(menu, ThemeClassification.Label(group.Category), () =>
                    {
                        var start = new Dialogue();
                        var themeMenu = DialoguePages.Append(start, client.displayName, ExpansionMod.L(chooseTheme));
                        foreach (int choice in group.Indices) AddThemeChoice(themeMenu, client, contract, choice);
                        AddLink(themeMenu, ExpansionMod.L("actor_category_back"), () => roots[pageIndex]);
                        return start;
                    });
                }
                if (i == 0)
                    AddDecline(menu, client, contract);
                else
                    AddLink(menu, ExpansionMod.L("actor_category_previous"), () => roots[pageIndex - 1]);
                if (i + 1 < roots.Length)
                    AddLink(menu, ExpansionMod.L("actor_category_next"), () => roots[pageIndex + 1]);
            }
        }

        private static void AddThemeChoice(Dialogue menu, StoreClient client, ActorContract contract, int choice)
        {
            var option = contract.Options[choice];
            var row = ConfirmedThemeCatalog.Find(option.Theme);
            string theme = row == null ? option.Theme : ExpansionMod.L("primary_theme_" + row.Id);
            var automatic = contract.PlanExtras(choice, row?.IsBlack == true);
            if (contract.Sponsored || contract.Tier != ActorTier.Upper || row == null || row.IsBlack)
            {
                int quote = contract.Quote(choice, automatic);
                AddPayment(menu, client, contract, choice, automatic, quote,
                    contract.Sponsored ? ExpansionMod.L("actor_first_theme", theme) :
                        ExpansionMod.L("actor_quote_line", theme, option.RolledBase, quote));
                return;
            }

            // Separate seed so the existing automatic plan and Unity's random stream stay intact.
            var random = new Random(unchecked(contract.Id.GetHashCode() * 397 ^ choice ^ 0x53B1A7D));
            var plans = SupplyBalance.UpperPlans(automatic, random.Next);
            var key = ConfirmedThemeCatalog.IsUpperExclusive(row.Id) ? "actor_upper_special" : "actor_upper_theme";
            string label = ExpansionMod.L(key, theme, plans.Min(plan => contract.Quote(choice, plan)));
            AddLink(menu, label, () => RequestPage(menu, client, contract, choice, theme, plans));
        }

        private static Dialogue RequestPage(Dialogue menu, StoreClient client, ActorContract contract,
            int choice, string theme, string[][] plans)
        {
            var start = new Dialogue();
            var page = start.Append(client.displayName, ExpansionMod.L("actor_upper_request", theme));
            for (int i = 0; i < plans.Length; i++)
            {
                var plan = plans[i];
                int quote = contract.Quote(choice, plan);
                bool automatic = i == plans.Length - 1;
                string request = automatic ? ExpansionMod.L("actor_upper_auto") :
                    ExpansionMod.L("content_" + plan[plan.Length - 1]);
                AddLink(page, ExpansionMod.L("actor_upper_trait", request, quote), () =>
                {
                    var reply = new Dialogue();
                    var confirmation = reply.Append(client.displayName,
                        automatic ? ExpansionMod.L("actor_upper_confirm_auto", theme, quote) :
                            ExpansionMod.L("actor_upper_confirm", theme, request, quote));
                    AddPayment(confirmation, client, contract, choice, plan, quote, ExpansionMod.L("actor_upper_pay", quote));
                    AddLink(confirmation, ExpansionMod.L("actor_upper_repick"), () => start);
                    AddLink(confirmation, ExpansionMod.L("actor_upper_retheme"), () => menu);
                    AddDecline(confirmation, client, contract);
                    return reply;
                });
            }
            return start;
        }

        // Some native scenes have just four choice bubbles. Build only the selected
        // branch and return to the same pages on a change of mind.
        private static void AddLink(Dialogue from, string label, Func<Dialogue> destination)
        {
            var spoken = new Dialogue().SetText("PLAYER", label);
            Dialogue? next = null;
            from.AddChoice(DirectoryMaster.Item("$", true), label, "", spoken,
                () => spoken.SetNextDialogue(next ??= destination()), () => true);
        }

        private static void AddPayment(Dialogue page, StoreClient client, ActorContract contract,
            int choice, string[] picked, int quote, string label)
        {
            var spoken = new Dialogue().SetText("PLAYER", label);
            var finance = spoken.NextDialogue().SetText(client.displayName, "");
            page.AddChoice(DirectoryMaster.Item("$", true), label, "", spoken, () =>
            {
                bool ok = TryChoose(client, contract, choice, picked, quote);
                if (ok && contract.Sponsored && Read(contract.Tier) is { } accepted)
                {
                    var handover = DialoguePages.Append(finance, client.displayName, ExpansionMod.L("actor_first_confirmed"));
                    AddDeliveryDialogue(handover, client, accepted);
                    client.OnIntroduced();
                    return;
                }
                LeaveAfterFinalPage(DialoguePages.Append(finance, client.displayName,
                    ExpansionMod.L(ok ? "actor_quote_confirmed" :
                        contract.Sponsored ? "actor_first_unavailable" : "actor_quote_no_charge")), client);
                if (ok) client.OnIntroduced();
            }, () => CanChoose(client, contract, choice, quote));
        }

        private static void AddDecline(Dialogue menu, StoreClient client, ActorContract contract)
        {
            var goodbye = new Dialogue().SetText("PLAYER", ExpansionMod.L("actor_decline"));
            LeaveAfterFinalPage(DialoguePages.Append(goodbye.NextDialogue(), client.displayName,
                ExpansionMod.L("actor_quote_declined")), client);
            menu.AddChoice(DirectoryMaster.Item("$", true), ExpansionMod.L("actor_decline"), "", goodbye,
                () => Decline(client, contract), () => IsCurrent(client, contract, ActorContractState.AwaitingChoice));
        }

        private static bool IsCurrent(StoreClient client, ActorContract expected, ActorContractState state)
        {
            if (!Active || transacting || !Unlocked(expected.Tier) ||
                !ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client)) return false;
            var actual = Read(expected.Tier);
            return actual?.Id == expected.Id && actual.Sponsored == expected.Sponsored &&
                actual.State == state && StoreStation.GetDayCounter() >= actual.Due;
        }

        private static bool CanChoose(StoreClient client, ActorContract contract, int choice, int quote) =>
            choice >= 0 && choice < contract.Options.Count && IsCurrent(client, contract, ActorContractState.AwaitingChoice) &&
            (contract.Sponsored ? quote == 0 : PlayerStore.Instance.CanPay(quote));

        private static bool TryChoose(StoreClient client, ActorContract contract, int choice, string[] picked, int quote)
        {
            if (!CanChoose(client, contract, choice, quote) || contract.Quote(choice, picked) != quote) return false;
            var store = PlayerStore.Instance;
            var selectedTheme = ConfirmedThemeCatalog.Find(contract.Options[choice].Theme);
            if (selectedTheme == null) return false;

            var final = contract.Choose(choice, StoreStation.GetDayCounter(), store.GetCash(), true, picked);
            if (final == null) return false;
            transacting = true;
            try
            {
                if (!contract.Sponsored)
                    return CashCommit.TryPay(store, quote, (ContractKey(final.Tier), final.Encode()));
                Write(final);
                return Read(final.Tier)?.Encode() == final.Encode();
            }
            finally { transacting = false; }
        }

        private static void Decline(StoreClient client, ActorContract contract)
        {
            if (!IsCurrent(client, contract, ActorContractState.AwaitingChoice)) return;
            var final = contract.Decline(StoreStation.GetDayCounter());
            if (final != null) Write(final);
            client.OnIntroduced();
        }
    }
}
