using System;

namespace BraindanceExpansion
{
    internal static class BetterFeelAdFollowup
    {
        internal const string IntroId = "braindance_expansion.betterfeel.launch_followup";
        internal const string PhoneId = "braindance_expansion.betterfeel.ad_phone_visit";
        private static readonly Func<StoreClient> IntroFactory = () => BuildClient(true);
        private static readonly Func<StoreClient> PhoneFactory = () => BuildClient(false);
        private static bool enabled;

        internal static void Enable(ModLog? logger)
        {
            enabled = true;
            BetterFeelAdMerchant.Enable(logger);
            ModHook.OnGenerateCustomerVeryLate += Generate;
            ModHook.OnGameLoadedLate += Ready;
            ModHook.OnNewGameStarted += ReadyNew;
        }

        internal static void Disable()
        {
            enabled = false;
            BetterFeelAdMerchant.Disable();
            ModHook.OnGenerateCustomerVeryLate -= Generate;
            ModHook.OnGameLoadedLate -= Ready;
            ModHook.OnNewGameStarted -= ReadyNew;
            Remove(IntroId, IntroFactory);
            Remove(PhoneId, PhoneFactory);
        }

        private static int Day => StoreStation.Instance == null ? 0 : StoreStation.GetDayCounter();
        private static void ReadyNew(string _) => Ready();
        private static void Ready()
        {
            Register(IntroId, IntroFactory);
            Register(PhoneId, PhoneFactory);
        }

        private static bool Register(string id, Func<StoreClient> factory)
        {
            var registry = StoreClientListDict.storeClientDict;
            if (!enabled || registry == null) return false;
            if (registry.TryGetValue(id, out var occupied)) return ReferenceEquals(occupied, factory);
            registry.Add(id, factory);
            return true;
        }

        private static void Remove(string id, Func<StoreClient> factory)
        {
            var registry = StoreClientListDict.storeClientDict;
            if (registry != null && registry.TryGetValue(id, out var owner) && ReferenceEquals(owner, factory))
                registry.Remove(id);
        }

        private static void Generate(StoreClientManager manager)
        {
            if (!enabled || manager == null || Day <= 0 || !PlayerStore.HasInstance || !BetterFeelSupply.HasUsableCard() ||
                !BetterFeelBatchTracking.TryRead(out var state)) return;
            var store = PlayerStore.Instance;
            int day = Day;
            if (!state.IntroEnded && state.IntroShown > 0 && state.IntroShown < day)
            {
                var closed = state.EndIntro(day);
                BetterFeelBatchTracking.Change(state, closed);
                state = closed;
            }
            if (state.MayQueueIntro(day)) Queue(store, manager, IntroId, IntroFactory);
            else if (state.MayQueuePhone(day)) Queue(store, manager, PhoneId, PhoneFactory);
        }

        private static void Queue(PlayerStore store, StoreClientManager manager, string id, Func<StoreClient> factory)
        {
            if (!Register(id, factory) || store.currentClientInstance?.GetClientBlueprint()?.identifier == id ||
                manager.GetClientStack().Exists(client => client != null && client.identifier == id)) return;
            manager.TryAddClient(factory(), noDuplicate: true);
        }

        internal static void AppendPhoneChoice(Dialogue menu, string name, StorePhoneClient contact, Action endCall)
        {
            if (!enabled || !BetterFeelBatchTracking.TryRead(out var state) || !state.IntroEnded ||
                state.Missing == BetterFeelChips.None) return;
            var line = new Dialogue().SetText("PLAYER", ExpansionMod.L("betterfeel_ad_phone_book"));
            bool CanBook() => enabled && !BetterFeelAdMerchant.HasLiveOffer && Day > 0 && BetterFeelSupply.IsCurrentContact(contact) &&
                !BetterFeelSupply.IsCoolingDown(contact) &&
                BetterFeelBatchTracking.TryRead(out var current) && current.MayBookPhone;
            menu.AddChoice(DirectoryMaster.Item("$", true), "", "", line, () =>
            {
                bool success = false;
                if (CanBook() && BetterFeelBatchTracking.TryRead(out var past))
                {
                    var picked = past.BookPhone(Day);
                    BetterFeelBatchTracking.Change(past, picked);
                    success = !ReferenceEquals(past, picked);
                }
                line.NextDialogue().Append(name, ExpansionMod.L(success ? "betterfeel_ad_phone_confirm" :
                    "betterfeel_ad_phone_pending")).SetEndAction(endCall);
            }, CanBook);
        }

        private static StoreClient BuildClient(bool introductory)
        {
            var client = new StoreClient
            {
                identifier = introductory ? IntroId : PhoneId,
                displayName = ExpansionMod.L("betterfeel_rep"),
                spriteName = BetterFeelRepresentativePortrait.KeyForIntro(),
                dismissable = true
            };
            StoreClientFactionSetup.InitScav(client);
            client.clientIntent = StoreClient.ClientIntent.SELL;
            ModHelper.SetClientSource(client, ExpansionMod.Id);

            var first = new Dialogue();
            client.mainDialogue = first;
            var previous = DialoguePages.Append(first, client.displayName, ExpansionMod.L(introductory ?
                "betterfeel_ad_followup_hello" : "betterfeel_ad_followup_phone_hello"));
            string prices = ExpansionMod.L(introductory ?
                "betterfeel_ad_followup_first_prices" : "betterfeel_ad_followup_prices");
            // The original first visit names the chips before trying to put them
            // on the counter. Only replace the price paragraph on failure. Older
            // translations use a single newline for that boundary.
            if (introductory)
            {
                int split = prices.IndexOf("\n\n", StringComparison.Ordinal);
                if (split < 0) split = prices.LastIndexOf('\n');
                if (split > 0)
                {
                    previous = previous.NextDialogue().Append(client.displayName, prices.Substring(0, split));
                    prices = prices.Substring(split + 1).TrimStart('\n');
                }
            }
            bool opened = false;
            previous.NextDialogue().ResolveOnStart(client.displayName, prices, () =>
            {
                opened = BetterFeelAdMerchant.OfferStock(client, introductory, out bool counterFull);
                return opened ? prices : ExpansionMod.L(counterFull
                    ? "betterfeel_ad_followup_no_stock" : "betterfeel_ad_followup_retry");
            }, last => last.SetEndAction(() =>
            {
                if (!BetterFeelAdMerchant.IsCurrent(client, out _)) return;
                if (opened) client.OnIntroduced();
                else DialogUIManager.Instance?.CurrentClientLeave(1f);
            }));
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }
    }
}