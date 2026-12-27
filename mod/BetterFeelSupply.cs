using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;

namespace BraindanceExpansion
{
    internal static class BetterFeelSupply
    {
        internal static long PhoneNumber => Balance.Int("betterfeel.phone_number", 85331, 10000, 99999, "拨打倍感联系人使用的五位号码；固定贴图上的印刷号码需另换图");
        private static int CooldownDays => Balance.Int("betterfeel.phone_cooldown_days", 4, 1, 365, "倍感电话在成功预约超梦送货后冷却的游戏天数。");
        private const string DeliveryDiscountFeature = "braindance_expansion.betterfeel_delivery_discount";
        internal const string CardId = "braindance_expansion_betterfeel_card";
        internal const string CardSprite = "betterfeel-card";
        internal const string CardBook = "betterfeel_card_view";
        private const string CardCloseButton = "betterfeel_card_close";
        private const string CardCloseGlyph = "betterfeel_card_close_glyph";
        internal const string ContactId = "braindance_expansion.betterfeel.contact";
        private const string SalesRepId = "braindance_expansion.betterfeel.rep";
        private const string SupplierId = "braindance_expansion.betterfeel.supplier";
        private const string IntroDueKey = "betterfeel_intro_due";
        private const string IntroPriorityMigrationKey = "betterfeel_intro_priority_v1";
        private const string CardDeliveredKey = "betterfeel_card_delivered";
        private const string OrderKey = "betterfeel_order_v1";
        private const string BackupPrefix = "betterfeel_order_backup_v1_";
        private static bool warnedOrder;
        private static readonly Func<StorePhoneClient, Dialogue> PhoneFactory = BuildPhone;
        private static readonly Func<StoreClient> RepFactory = () => MakeClient(false);
        private static readonly Func<StoreClient> SupplierFactory = () => MakeClient(true);
        private static int repQueued = -1, supplierQueued = -1;
        private static bool enabled;
        private static bool busy;
        private static bool warnedCollision;
        private static ModLog? log;
        private static PaperUI? openedCard;
#if BRAINDANCE_REP_PORTRAIT_QA
        private static bool qaReplayIntro;
        internal static bool ArmPortraitReplay()
        {
            if (!enabled || !PlayerStore.HasInstance || PlayerStore.Instance.saveSlotId != 18 ||
                StoreStation.Instance == null || PlayerStore.Instance.storeState != PlayerStore.StoreState.MORNING ||
                GetInt(CardDeliveredKey) != 1 || !NumberUsable()) return false;
            qaReplayIntro = true;
            return true;
        }
#endif

        internal static void Enable(ModLog? modLog)
        {
            log = modLog;
            BetterFeelClientName.Enable(modLog);
            BetterFeelRepresentativePortrait.Enable(modLog);
            BetterFeelBatchTracking.Enable(modLog);
            BetterFeelAdFollowup.Enable(modLog);
            enabled = true; busy = false; warnedCollision = false;
            ModHook.OnGameLoadedLate += PrepareLoadedRun;
            ModHook.OnGameLoadedInit += CloseCardView;
            ModHook.OnNewGameStarted += PrepareNewRun;
            ModHook.OnGenerateCustomerEarly += QueueIntroduction;
            ModHook.OnGenerateCustomerVeryLate += Generate;
            ModHook.OnModAssetsLoaded += LoadCatalog;
        }

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnGameLoadedLate -= PrepareLoadedRun;
            ModHook.OnGameLoadedInit -= CloseCardView;
            CloseCardView();
            ModHook.OnNewGameStarted -= PrepareNewRun;
            ModHook.OnGenerateCustomerEarly -= QueueIntroduction;
            ModHook.OnGenerateCustomerVeryLate -= Generate;
            ModHook.OnModAssetsLoaded -= LoadCatalog;
            var table = PhoneClientList.DialogFuncs;
            if (table != null && table.TryGetValue(ContactId, out var p) && ReferenceEquals(p, PhoneFactory))
                table.Remove(ContactId);
            RemoveFactory(SalesRepId, RepFactory);
            RemoveFactory(SupplierId, SupplierFactory);
            BetterFeelClientName.Disable();
            BetterFeelAdFollowup.Disable();
            BetterFeelBatchTracking.Disable();
            BetterFeelRepresentativePortrait.Disable();
            log = null;
        }

        private static void LoadCatalog(LoadedMod mod)
        {
            if (mod.Manifest.ID != ExpansionMod.Id) return;
            ConfirmedThemeCatalog.Load(log);
            BetterFeelRepresentativePortrait.ReadAssets(mod);
        }

        private static void PrepareNewRun(string scenario) => PrepareRun(existingSave: false);
        private static void PrepareLoadedRun() => PrepareRun(existingSave: true);

        private static void PrepareRun(bool existingSave)
        {
            warnedOrder = false;
            repQueued = supplierQueued = -1;
#if BRAINDANCE_REP_PORTRAIT_QA
            qaReplayIntro = false;
#endif
            if (!enabled || !PlayerStore.HasInstance || StoreStation.Instance == null) return;
            if (ConfirmedThemeCatalog.Ordinary().Length == 0) ConfirmedThemeCatalog.Load(log);
            int today = StoreStation.GetDayCounter();
            int previousDue = GetInt(IntroDueKey);
            bool migrated = GetInt(IntroPriorityMigrationKey) == 1;
            int due = BetterFeelIntroRules.DueOnEntry(today, previousDue, existingSave, migrated,
                GetInt(CardDeliveredKey) == 1);
            if (due != previousDue) SetInt(IntroDueKey, due);
            if (!migrated) SetInt(IntroPriorityMigrationKey, 1);
            if (existingSave) RetireBlankOnlyRemainder();
            if (!EnsureRegistration()) return;
            if (GetInt(CardDeliveredKey) == 1) MakeContact();
            else ReconcileCardInCustody();
        }

        private static bool EnsureRegistration()
        {
            var phones = PhoneClientList.DialogFuncs;
            var directory = StoreClientListDict.storeClientDict;
            if (phones == null || directory == null) return false;
            if (phones.TryGetValue(ContactId, out var phoneFn) && !ReferenceEquals(phoneFn, PhoneFactory)) return false;
            if (directory.TryGetValue(SalesRepId, out var rep) && !ReferenceEquals(rep, RepFactory)) return false;
            if (directory.TryGetValue(SupplierId, out var vendor) && !ReferenceEquals(vendor, SupplierFactory)) return false;
            phones[ContactId] = PhoneFactory;
            directory[SalesRepId] = RepFactory;
            directory[SupplierId] = SupplierFactory;
            return NumberUsable();
        }

        private static void RemoveFactory(string id, Func<StoreClient> owner)
        {
            var directory = StoreClientListDict.storeClientDict;
            if (directory != null && directory.TryGetValue(id, out var found) && ReferenceEquals(found, owner))
                directory.Remove(id);
        }

        private static bool NumberUsable()
        {
            if (!PlayerStore.HasInstance) return false;
            var numbers = PlayerStore.Instance.PhoneClientDict;
            if (numbers == null) return false;
            if (!numbers.TryGetValue(PhoneNumber, out var existing) || NativeSaveCompatibility.Owns(existing)) return true;
            if (!warnedCollision)
            {
                warnedCollision = true;
                log?.Warning($"BetterFeel in-game number {PhoneNumber} is already occupied. No number replaced.");
            }
            return false;
        }

        private static bool MakeContact()
        {
            if (!NumberUsable() || !BetterFeelClientName.Ensure()) return false;
            var numbers = PlayerStore.Instance.PhoneClientDict;
            var contact = NativeSaveCompatibility.MigrateContact(numbers, PhoneNumber);
            if (contact == null)
            {
                contact = new StorePhoneClient
                {
                    locID = BetterFeelClientName.Key, dialogFuncId = ContactId,
                    phoneState = StorePhoneClient.PhoneState.Regular, cooldownDuration = CooldownDays
                };
                NativeSaveCompatibility.ReadPhone(contact);
                numbers.Add(PhoneNumber, contact);
            }
            contact.displayName = ExpansionMod.L("betterfeel");
            return true;
        }

        internal static GameItem CreateCard()
        {
            var item = ItemDirectory.CreateEmptyItem(CardId);
            item.name = ExpansionMod.L("betterfeel_card");
            item.shortDescription = ExpansionMod.L("betterfeel_card_desc", PhoneNumber);
            item.SetSpriteAndShapeFromMod(ExpansionMod.Id, CardSprite);
            InventoryArt.SetNewFootprint(item, 2, 1);
            item.SetGameItemType(TypeHelper.DOCUMENT);
            item.EnableTag(GeneralHelper.IMPORTANT_TAG);
            item.EnableTag(TypeHelper.DOCUMENT);
            item.EnableTag("GUIDE_PAPER_TAG");
            BookHelper.InitPaperGuide(item);
            item.canActivateSlotItemFunc = (card, inventory, marker) => CanReadCard(card);
            item.mayActivateSlotItemFunc = (card, inventory, marker) => CanReadCard(card);
            item.onActivateSlotItemFunc = (card, inventory, marker) => OpenCard(card);
            return item;
        }

        private static bool CanReadCard(GameItem card) =>
            enabled && card != null && card.identifier == CardId &&
            GeneralHelper.IsItemOwned(card) && HealthData.CanRead();

        private static void OpenCard(GameItem card)
        {
            if (!CanReadCard(card)) return;
            BetterFeelPaperArt.UseCard(log);
            var paper = ModHelper.OpenPaper(ExpansionMod.Id, CardBook);
            if (paper == null) return;
            if (openedCard != null && !ReferenceEquals(openedCard, paper))
                openedCard.Rebuilt -= RefreshCardCloseChrome;
            openedCard = paper;
            paper.Rebuilt -= RefreshCardCloseChrome;
            paper.Rebuilt += RefreshCardCloseChrome;
            RefreshCardCloseChrome(paper);
        }

        private static void RefreshCardCloseChrome(PaperUI paper)
        {
            var control = paper.Get(CardCloseButton);
            var image = control?.image;
            var glyph = paper.Get(CardCloseGlyph)?.text;
            if (image == null) return;
            // Read the exact source art from Joe's existing scene button, but change only our own
            // Button/Image. Nothing from the native scene is copied into the package.
            var nativeClose = PaperUIManager.Instance?.JoeWildBusinessCard?.transform.Find("CloseButton");
            var nativeImage = nativeClose?.GetComponent<Image>();
            if (nativeImage != null && nativeImage.sprite != null)
            {
                image.sprite = nativeImage.sprite;
                image.type = nativeImage.type;
                image.color = nativeImage.color;
                var nativeButton = nativeClose?.GetComponent<Button>();
                if (control?.button != null && nativeButton != null)
                {
                    control.button.spriteState = nativeButton.spriteState;
                    control.button.transition = nativeButton.transition;
                }
            }
            var hasNativeArt = image.sprite != null && image.sprite.name == PaperAssets.SPRITE_CLOSE;
            if (glyph != null) glyph.enabled = !hasNativeArt;
            if (hasNativeArt) return;
            // Installed builds can omit the sprite from PaperAssets. Keep the real close button and
            // its native action, but suppress its blue fallback quad so the underlying X stays visible.
            image.canvasRenderer.cullTransparentMesh = false;
            image.color = Color.clear;
        }

        private static void CloseCardView()
        {
            var paper = openedCard;
            openedCard = null;
            if (paper == null) return;
            paper.Rebuilt -= RefreshCardCloseChrome;
            paper.Close();
        }

        private static Dialogue BuildPhone(StorePhoneClient contact)
        {
            var name = ExpansionMod.L("betterfeel");
            if (IsCoolingDown(contact))
                return DialoguePages.Line(name, ExpansionMod.L("betterfeel_phone_cooldown", contact.currentCooldown), EndPhoneCall);
            var intro = new Dialogue();
            var prompt = intro.Append(name, ExpansionMod.L("betterfeel_phone_intro")).NextDialogue();
            string saved = StoredOrder();
            bool unreadable = saved.Length > 0 && ReadPending(saved) == null;
            var menu = prompt.Append(name, ExpansionMod.L(unreadable ?
                "betterfeel_phone_unreadable" : "betterfeel_phone_menu"));
            var goodbye = new Dialogue().SetText("PLAYER", ExpansionMod.L("betterfeel_phone_end"));

            // The original supplier phone UI displays the succeeding dialogue's plainText.
            // A null choice token would cause Dialogue.AddChoice to drop the whole option.
            if (unreadable) AddRecoveryChoice(menu, name, contact, saved);
            else
            {
                var request = new Dialogue().SetText("PLAYER", ExpansionMod.L("betterfeel_phone_order"));
                menu.AddChoice(DirectoryMaster.Item("$", true), "", "", request, () =>
                {
                    bool booked = CreateOrder(contact);
                    request.SetNextDialogue(null);
                    DialoguePages.Append(request.NextDialogue(), name,
                        ExpansionMod.L(booked ? "betterfeel_phone_booked" : "betterfeel_phone_failed"))
                        .SetEndAction(EndPhoneCall);
                }, () => CanOrder(contact));
            }
            BetterFeelAdFollowup.AppendPhoneChoice(menu, name, contact, EndPhoneCall);
            menu.AddChoice(DirectoryMaster.Item("$", true), "", "", goodbye, () =>
                goodbye.NextDialogue().Append(name, ExpansionMod.L("betterfeel_phone_goodbye"))
                    .SetEndAction(EndPhoneCall), null);
#if BRAINDANCE_QA
            log?.Log($"[BD QA] BETTERFEEL PHONE built native choices={menu.choices.Count}; canOrder={CanOrder(contact)}");
#endif
            return PhoneUIManager.Instance?.isQuickDialCall == true ? prompt : intro;
        }

        internal static bool IsCoolingDown(StorePhoneClient contact) =>
            contact.phoneState == StorePhoneClient.PhoneState.Cooldown;

        internal static bool IsCurrentContact(StorePhoneClient contact) =>
            enabled && GetInt(CardDeliveredKey) == 1 && NumberUsable() &&
            ReferenceEquals(StorePhoneClient.GetPhoneClientByNumber(PhoneNumber), contact);

        internal static bool HasUsableCard() => enabled && GetInt(CardDeliveredKey) == 1 && NumberUsable();

        private static void EndPhoneCall() => PhoneUIManager.Instance?.OnPhoneDialogEnd(true);

        private static void AddRecoveryChoice(Dialogue menu, string name, StorePhoneClient contact, string saved)
        {
            var request = new Dialogue().SetText("PLAYER", ExpansionMod.L("betterfeel_phone_cancel"));
            bool Current() => !busy && IsCurrentContact(contact) && !IsCoolingDown(contact) &&
                ConfirmedThemeCatalog.Ordinary().Length >= BetterFeelFirstBatch.MinimumOrderTapes && StoredOrder() == saved;
            menu.AddChoice(DirectoryMaster.Item("$", true), "", "", request, () =>
            {
                request.SetNextDialogue(null);
                var prompt = request.NextDialogue().Append(name, ExpansionMod.L("betterfeel_phone_confirm"));
                var keep = new Dialogue().SetText("PLAYER", ExpansionMod.L("betterfeel_phone_keep"));
                var cancel = new Dialogue().SetText("PLAYER", ExpansionMod.L("betterfeel_phone_confirm_cancel"));
                prompt.AddChoice(DirectoryMaster.Item("$", true), "", "", keep, () =>
                    keep.NextDialogue().Append(name, ExpansionMod.L("betterfeel_phone_goodbye")).SetEndAction(EndPhoneCall), null);
                prompt.AddChoice(DirectoryMaster.Item("$", true), "", "", cancel, () =>
                {
                    bool done = Current() && ArchiveUnreadable(saved);
                    cancel.SetNextDialogue(null);
                    cancel.NextDialogue().Append(name, ExpansionMod.L(done ?
                        "betterfeel_phone_cancelled" : "betterfeel_phone_unchanged")).SetEndAction(EndPhoneCall);
                }, Current);
            }, Current);
        }

        private static string StoredOrder() => ModHelper.GetModData(ExpansionMod.Id, OrderKey, "");

        private static bool ArchiveUnreadable(string saved)
        {
            if (busy || saved.Length == 0 || !PlayerStore.HasInstance || StoredOrder() != saved ||
                ConfirmedThemeCatalog.Ordinary().Length < BetterFeelFirstBatch.MinimumOrderTapes ||
                ParseOrder(saved) != null) return false;
            busy = true;
            try
            {
                string key = BackupPrefix + Guid.NewGuid().ToString("N");
                ModHelper.SetModData(ExpansionMod.Id, key, saved);
                if (ModHelper.GetModData(ExpansionMod.Id, key, "") != saved || StoredOrder() != saved) return false;
                if (!ModHelper.RemoveModData(ExpansionMod.Id, OrderKey) || StoredOrder().Length != 0) return false;
                warnedOrder = false;
                log?.Log("Unreadable BetterFeel order archived under " + key);
                return true;
            }
            finally { busy = false; }
        }

        private static bool CanOrder(StorePhoneClient contact)
        {
            if (!enabled || busy || GetInt(CardDeliveredKey) != 1 || !NumberUsable() || StoreStation.Instance == null ||
                !ReferenceEquals(StorePhoneClient.GetPhoneClientByNumber(PhoneNumber), contact)) return false;
            return !IsCoolingDown(contact) && ConfirmedThemeCatalog.Ordinary().Length >= BetterFeelFirstBatch.MinimumOrderTapes &&
                StoredOrder().Length == 0;
        }

        private static bool CreateOrder(StorePhoneClient contact)
        {
            if (!CanOrder(contact)) return false;
            busy = true;
            try
            {
                var data = PlanOrder(StoreStation.GetDayCounter(), n => UnityEngine.Random.Range(0, n));
                if (data == null) return false;
                ModHelper.SetModData(ExpansionMod.Id, OrderKey, data);
                if (StoredOrder() != data) return false;
                contact.dialedBefore = true;
                contact.cooldownDuration = CooldownDays;
                contact.UseService();
                return true;
            }
            finally { busy = false; }
        }

        private static string? PlanOrder(int today, Func<int,int> roll)
        {
            var available = ConfirmedThemeCatalog.Ordinary();
            int count = BetterFeelFirstBatch.OrderCount(available.Length, Balance.Int("betterfeel.order_tapes", 4, 4, 6, "倍感每次配送的超梦盘张数（4 至 6 张；播放器另计）"));
            var inexpensive = ConfirmedThemeRules.RollBudgetCompanyTapes(available,
                Balance.Int("betterfeel.budget_tapes", 2, 0, BetterFeelFirstBatch.MaximumBudgetTapes, "每批在常规超梦之外额外配送的低价成品张数。"),
                Balance.Int("betterfeel.budget_tape_min", 100, 0, 1000000, "倍感额外低价超梦的最低估值（信用点）。"),
                Balance.Int("betterfeel.budget_tape_max", 150, 0, 1000000, "倍感额外低价超梦的最高估值（信用点）。"),
                roll);
            var regular = Array.FindAll(available, theme => !Array.Exists(inexpensive, entry => entry.Theme.Id == theme.Id));
            if (count == 0 || !ConfirmedThemeRules.TrySelectDistinct(regular, count, roll, out var chosen))
                return null;

            var releases = CinemaRelease.PlanDelivery(chosen.Select(row => row.Id), 1 + roll(2));
            var order = new Order
            {
                Due = checked(today + Balance.Int("betterfeel.delivery_delay_days", 1, 1, 365, "玩家电话订购后，倍感配送到店需要的游戏天数")),
                PlayerSku = SupplyBalance.PlayerFor(StockChannel.BetterFeel, roll),
                Works = chosen.Select((row, index) =>
                {
                    var film = releases[index];
                    var traits = film?.Traits ?? SupplyBalance.RollTraits(FinishedSupplier.BetterFeel, roll);
                    return new Work
                    {
                        FilmId = film?.Id,
                        Theme = row.Id, OriginalBase = row.SampleBase(roll(row.SamplingCount)),
                        Recording = Guid.NewGuid().ToString("N"),
                        Extras = traits.Extras, Faults = traits.Faults, Edit = traits.Edit
                    };
                }).Concat(Array.ConvertAll(inexpensive, entry => new Work
                {
                    Theme = entry.Theme.Id, OriginalBase = entry.Base, Recording = Guid.NewGuid().ToString("N")
                })).ToArray()
            };
            return JsonConvert.SerializeObject(order);
        }

        // Older partial deliveries can be down to just unsold blanks. No payment
        // was made for them. Finish only that valid remainder, without changing
        // the phone cooldown, a queued player/tape, or an unreadable order.
        private static void RetireBlankOnlyRemainder()
        {
            string saved = StoredOrder();
            if (saved.Length == 0) return;
            var order = ParseOrder(saved);
            if (order != null && order.BlankDiscsRemaining > 0 && order.Works.Length == 0 &&
                string.IsNullOrEmpty(order.PlayerSku) && StoredOrder() == saved)
                ModHelper.RemoveModData(ExpansionMod.Id, OrderKey);
        }

        private static Order? ReadOrder() => ReadPending(StoredOrder());

        private static Order? ReadPending(string data)
        {
            if (data.Length == 0) return null;
            var order = DecodeOrder(data, out string reason);
            if (order == null && !warnedOrder)
            {
                warnedOrder = true;
                log?.Warning("BetterFeel delivery paused: " + reason + ". Order retained. Call BetterFeel to cancel.");
            }
            return order;
        }

        private static Order? ParseOrder(string data) => DecodeOrder(data, out _);

        private static Order? DecodeOrder(string data, out string reason)
        {
            reason = "invalid order header or quantities";
            if (string.IsNullOrEmpty(data)) return null;
            try
            {
                var order = JsonConvert.DeserializeObject<Order>(data);
                if (order == null || order.Due < 0 || order.Works == null || order.Works.Length > BetterFeelFirstBatch.MaximumOrderTapes ||
                    order.BlankDiscsRemaining < 0 || order.BlankDiscsRemaining > 20 ||
                    order.Works.Length == 0 && !SupplyBalance.IsPlayerId(order.PlayerSku) && order.BlankDiscsRemaining == 0 ||
                    !string.IsNullOrEmpty(order.PlayerSku) && !SupplyBalance.IsPlayerId(order.PlayerSku)) return null;
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var work in order.Works)
                {
                    reason = "invalid recording or duplicate theme";
                    if (work == null || !ids.Add(work.Theme) || !Guid.TryParseExact(work.Recording, "N", out var rec) || rec == Guid.Empty) return null;
                    reason = "unavailable theme";
                    if (!(ConfirmedThemeCatalog.Find(work.Theme) is PrimaryDefinition row) || !row.LegalOrdinary) return null;
                    reason = "unknown or incompatible cinema release";
                    if (work.FilmId != null && (CinemaRelease.Find(work.FilmId)?.Theme != work.Theme || work.Edit != EditKind.None)) return null;
                    reason = "invalid value or recording traits";
                    if (work.OriginalBase < 100 || work.OriginalBase > 1000000 || !SupplyBalance.TraitsValid(work.Traits, black: false)) return null;
                }
                // Orders from 0.9.x had no player field. Derive one from the already-persisted
                // recording ID, without rerolling existing themes/amounts or rewriting any old tape.
                if (order.PlayerSku == null && order.Works.Length > 0 && Guid.TryParseExact(order.Works[0].Recording, "N", out var first))
                {
                    uint seed = 2166136261;
                    foreach (byte value in first.ToByteArray()) seed = unchecked((seed ^ value) * 16777619);
                    order.PlayerSku = SupplyBalance.PlayerFor(StockChannel.BetterFeel, n => (int)(seed % n));
                }
                return order;
            }
            catch (Exception e) when (e is JsonException || e is ArgumentException || e is OverflowException)
            { reason = "malformed order (" + e.GetType().Name + ")"; return null; }
        }

        private static void Generate(StoreClientManager manager)
        {
            if (!enabled || !PlayerStore.HasInstance || StoreStation.Instance == null || !EnsureRegistration() ||
                ConfirmedThemeCatalog.Ordinary().Length == 0) return;
            int today = StoreStation.GetDayCounter();
            if (GetInt(CardDeliveredKey) != 1 || !MakeContact() || supplierQueued == today || PendingClient(manager, SupplierId)) return;
            var order = ReadOrder();
            if (order != null && today >= order.Due)
            {
                manager.TryAddClient(SupplierFactory(), noDuplicate: true);
                supplierQueued = today;
            }
        }

        // The official early phase follows scripted, intro and inspection visitors,
        // and precedes ordinary merchants. Keep their relative priority and native checks.
        private static void QueueIntroduction(StoreClientManager manager)
        {
            if (!enabled || !PlayerStore.HasInstance || manager == null ||
                !ReferenceEquals(PlayerStore.Instance.storeClientManager, manager) ||
                PlayerStore.Instance.storeState != PlayerStore.StoreState.MORNING ||
                StoreStation.Instance == null || !EnsureRegistration()) return;
            ReconcileCardInCustody();
            int today = StoreStation.GetDayCounter();
            int due = GetInt(IntroDueKey);
            bool needsCard = GetInt(CardDeliveredKey) != 1;
#if BRAINDANCE_REP_PORTRAIT_QA
            needsCard |= qaReplayIntro && PlayerStore.Instance.saveSlotId == 18;
#endif
            if (!BetterFeelIntroRules.MayEnqueue(today, due, needsCard,
                repQueued == today || PendingClient(manager, SalesRepId))) return;
            var rep = RepFactory();
            manager.AddClient(rep);
            if (!manager.GetClientStack().Exists(candidate => ReferenceEquals(candidate, rep))) return;
            repQueued = today;
#if BRAINDANCE_REP_PORTRAIT_QA
            qaReplayIntro = false;
#endif
        }

        private static bool PendingClient(StoreClientManager manager, string id) =>
            PlayerStore.Instance.currentClientInstance?.GetClientBlueprint()?.identifier == id ||
            manager.GetClientStack().Exists(candidate => candidate != null && candidate.identifier == id);

        private static StoreClient MakeClient(bool supplier)
        {
            var client = new StoreClient
            {
                identifier = supplier ? SupplierId : SalesRepId,
                displayName = ExpansionMod.L(supplier ? "betterfeel_supplier" : "betterfeel_rep"),
                // The vanilla supply runner and its introduction both use the fixed native "merchant" alias.
                spriteName = supplier ? SpriteDict.GetRandomMerchantSpriteName() : BetterFeelRepresentativePortrait.KeyForIntro(),
                clientFaction = StoreClient.FACTION_LOWER,
                dismissable = true
            };
            StoreClientFactionSetup.InitScav(client);
            client.clientIntent = StoreClient.ClientIntent.SELL;
            ModHelper.SetClientSource(client, ExpansionMod.Id);
#if BRAINDANCE_REP_PORTRAIT_QA
            client.OnArrival += () =>
            {
                if (!PlayerStore.HasInstance || PlayerStore.Instance.saveSlotId != 18 ||
                    !ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client)) return;
                var actual = StoreClientMono.Instance?.image?.sprite;
                log?.Log("[BD QA] BETTERFEEL PORTRAIT actual id=" + client.identifier +
                    " alias=" + client.GetSprite() + " sprite=" + actual?.name +
                    " size=" + actual?.rect.width + "x" + actual?.rect.height +
                    " pivot=" + actual?.pivot);
            };
#endif
            var attempt = false;
            client.mainDialogue = new Dialogue();
            var hello = DialoguePages.Append(client.mainDialogue, client.displayName,
                ExpansionMod.L(supplier ? "betterfeel_supply_hello" : "betterfeel_rep_hello"));
            var offer = hello.NextDialogue();
            string terms = ExpansionMod.L(supplier ? "betterfeel_supply_offer" : "betterfeel_rep_offer", PhoneNumber);
            bool IsCurrent() => enabled && PlayerStore.HasInstance && NumberUsable() &&
                ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client);
            if (supplier)
            {
                // The ad representative may have visited since this supplier was queued.
                offer.ResolveOnStart(client.displayName, terms, () =>
                    IsCurrent() && BetterFeelBatchTracking.TryRead(out var state) && state.ShowSupplyHint
                        ? ExpansionMod.L("betterfeel_supply_ad_hint") + "\n" + terms : terms,
                    last => last.SetEndAction(() =>
                    {
                        if (attempt || !IsCurrent()) return;
                        attempt = true;
                        OfferPlan(PlayerStore.Instance, client);
                        client.OnIntroduced();
                    }));
            }
            else
            {
                offer.ResolveOnStart(client.displayName, terms, () =>
                    IsCurrent() && !GiveCard() ? ExpansionMod.L("betterfeel_rep_counter_full") : terms,
                    last => last.SetEndAction(() =>
                    {
                        if (IsCurrent()) client.OnIntroduced();
                    }));
            }
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }

        private static bool GiveCard()
        {
            if (GetInt(CardDeliveredKey) == 1 || ReconcileCardInCustody()) return true;
            var shop = EmporiumEntry.Instance;
            var front = shop?.frontInvinvElement;
            if (shop == null || front == null) return false;
            if (front.childItems.Exists(item => IsOwnedCard(item))) return true;
            var card = ModHelper.SpawnItem(CardId);
            if (card == null) return false;
            var store = PlayerStore.Instance;
            string run = store.runID;
            card.onSlotAddItemFunc += (item, target, _) =>
            {
                if (!ReferenceEquals(item, card) || ReferenceEquals(target, front) || !enabled ||
                    !PlayerStore.HasInstance || !ReferenceEquals(store, PlayerStore.Instance) ||
                    run != store.runID || !ReferenceEquals(shop, EmporiumEntry.Instance)) return;
                ReconcileCardInCustody();
            };
            if (SafeOwnedPlacement.TryPlaceOutside(shop, card)) return true;
            if (card.parentInventory == null) card.Destroy();
            log?.Log("BetterFeel card pending: no free slot on the outside counter; retry next business day.");
            return false;
        }

        private static bool IsOwnedCard(GameItem? item) =>
            item != null && item.identifier == CardId && GeneralHelper.IsItemOwned(item);

        private static bool ReconcileCardInCustody()
        {
            if (GetInt(CardDeliveredKey) == 1) return true;
            var shop = EmporiumEntry.Instance;
            if (shop == null || !shop.GetAllOwnedItems(false, true).Exists(item => IsOwnedCard(item) && InCustody(shop, item)))
                return false;
            // FRONT is not saved, so merely placing the card there cannot close the introduction.
            SetInt(CardDeliveredKey, 1);
            MakeContact();
            return true;
        }

        private static bool InCustody(EmporiumEntry shop, GameItem item)
        {
            var parent = item.parentInventory;
            if (parent == null) return false;
            for (int i = 0; i < 64 && parent != null; i++)
            {
                if (ReferenceEquals(parent, shop.frontInvinvElement)) return false;
                parent = parent.GetParentItem()?.parentInventory;
            }
            return parent == null;
        }

        private static bool OfferDeliveryItem(PlayerStore store, GameItem item, int discount)
        {
            if (discount > 0) item.AddItemFeature(CreateDeliveryDiscount(discount,
                LocHelper.GetLocalizedMechanic("item_feature_supplier_discount")));
            return store.TryAddDirectSellingItemToTable(item, isOwend: false, isStolen: false);
        }

        internal static ItemFeature CreateDeliveryDiscount(int percent, string label)
        {
            // Counter placement clears ClientTemporary. OnItemBought clears TemporaryBuying after checkout.
            var feature = new ItemFeature(ItemFeature.FeatureType.TemporaryBuying)
                { identifier = DeliveryDiscountFeature, category = DeliveryDiscountFeature, isFeatureMatch = true, isExposable = false };
            return feature.SetValueStage(ItemFeature.ValueStage.Final).SetPublicDisplay(label).SetActualDisplay(label)
                .SetPreExposedValueMod(-percent, true).SetExposedValueMod(-percent);
        }

        private static void OfferPlan(PlayerStore store, StoreClient client)
        {
            var plan = ReadOrder();
            if (plan == null || StoreStation.GetDayCounter() < plan.Due) return;
            BetterFeelBatchTracking.BeginSupplierVisit(client, store);
            int tapeDiscount = BetterFeelCheckout.DeliveryDiscount(finishedTape: true);
            var remaining = new List<Work>();
            // Place the first tape before the player, then reserve space for the player
            // before offering the rest. Paging/capacity remain native; a failed offer stays due.
            void OfferPlayer()
            {
                if (!SupplyBalance.IsPlayerId(plan.PlayerSku)) return;
                var player = ModHelper.SpawnItem(plan.PlayerSku!);
                if (player != null && OfferDeliveryItem(store, player, BetterFeelCheckout.DeliveryDiscount(finishedTape: false)))
                    plan.PlayerSku = ""; // Listed once, whether or not ultimately bought.
            }
            for (int i = 0; i < plan.Works.Length; i++)
            {
                if (i == 1) OfferPlayer();
                var work = plan.Works[i];
                var theme = ConfirmedThemeCatalog.Find(work.Theme);
                var item = ModHelper.SpawnItem(ExpansionMod.MasterId);
                var raw = ExpansionMod.ReadTape(item);
                if (item == null || raw?.Role != TapeRole.Raw || theme == null ||
                    !Guid.TryParseExact(work.Recording, "N", out var rec))
                {
                    remaining.Add(work);
                    continue;
                }
                var finished = theme.CreateLegalFinished(raw.Instance, rec, raw.Complexity, work.OriginalBase, work.Traits, previouslyRecorded: true);
                if (work.FilmId != null)
                    finished = CinemaRelease.Find(work.FilmId) is CinemaRelease film ? finished?.Issue(film) : null;
                if (!BuybackRules.IsOrdinaryFinished(finished) || finished == null)
                {
                    remaining.Add(work);
                    continue;
                }
                ExpansionMod.WriteTape(item, finished);
                var actual = ExpansionMod.ReadTape(item);
                if (actual?.Recording != finished.Recording || actual.Content.RecordedPrimaryBase != work.OriginalBase ||
                    actual.Content.Release?.Id != work.FilmId ||
                    ContrabandHelper.IsContraband(item) ||
                    !OfferDeliveryItem(store, item, tapeDiscount))
                    remaining.Add(work);
                else BetterFeelBatchTracking.MarkStock(client, item, finished.Instance);
            }
            if (plan.Works.Length < 2) OfferPlayer();
            if (remaining.Count == 0 && !SupplyBalance.IsPlayerId(plan.PlayerSku))
                ModHelper.RemoveModData(ExpansionMod.Id, OrderKey);
            else
            {
                plan.Works = remaining.ToArray();
                plan.BlankDiscsRemaining = 0;
                ModHelper.SetModData(ExpansionMod.Id, OrderKey, JsonConvert.SerializeObject(plan));
            }
        }

        private static int GetInt(string key) => ModHelper.GetModDataInt(ExpansionMod.Id, key, -1);
        private static void SetInt(string key, int value) => ModHelper.SetModDataInt(ExpansionMod.Id, key, value);

#if BRAINDANCE_QA
        internal static string DescribeForQa()
        {
            var existing = StorePhoneClient.GetPhoneClientByNumber(PhoneNumber);
            var order = ReadOrder();
            return $"BetterFeel repDue={GetInt(IntroDueKey)} delivered={GetInt(CardDeliveredKey) == 1} " +
                $"gamePhone={PhoneNumber} ours={existing?.dialogFuncId == ContactId} dialed={existing?.dialedBefore} " +
                $"orderDue={order?.Due ?? -1} itemCount={order?.Works.Length ?? 0} " +
                $"paperRegistered={ModHelper.GetPaperBookIds(ExpansionMod.Id).Contains(CardBook)} " +
                $"paperOpen={ModHelper.IsPaperOpen(ExpansionMod.Id, CardBook)}";
        }
#endif

        private sealed class Order
        {
            public int Due { get; set; }
            public string? PlayerSku { get; set; } // null: older order; "": already offered.
            // Old orders can contain a residual blank count. New orders omit it.
            [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
            public int BlankDiscsRemaining { get; set; }
            public Work[] Works { get; set; } = Array.Empty<Work>();
        }

        private sealed class Work
        {
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
            public string? FilmId { get; set; }
            public string Theme { get; set; } = "";
            public int OriginalBase { get; set; }
            public string Recording { get; set; } = "";
            public string Extras { get; set; } = "";
            public string Faults { get; set; } = "";
            public EditKind Edit { get; set; }
            [JsonIgnore]
            internal SuppliedTraits Traits => new SuppliedTraits(Extras ?? "", Faults ?? "", Edit);
        }
    }
}
