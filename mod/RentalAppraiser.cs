using System;

namespace BraindanceExpansion
{
    // Select the tool, then the physical disc, as with the vanilla X-ray tool. No item transfer.
    internal static class RentalAppraiser
    {
        internal const string Id = "braindance_rental_appraiser";
        internal static int Price => Balance.Int("rental.scanner.price", 500, 0, 1000000, "超梦鉴定仪售价（信用点）。");
        internal static readonly EditorStockProduct Listing = new EditorStockProduct(Id, "rental_scanner_name", () => Price);
        internal static void Close() => ReaderPanel.Close();
        private const string Confronted = "ALREADY_CONFRONTED_TAG";

        internal static GameItem Create()
        {
            var tool = ItemDirectory.CreateEmptyItem(Id);
            tool.name = ExpansionMod.L("rental_scanner_name");
            tool.shortDescription = ExpansionMod.L("rental_scanner_desc");
            tool.SetSpriteAndShapeFromMod(ExpansionMod.Id, "bd-content-reader");
            InventoryArt.SetNewFootprint(tool, 2, 3);
            tool.SetGameItemType(TypeHelper.TOOL);
            tool.EnableTag("CAN_USE_ON_NON_OWNED_TAG");
            EditorCommerce.ApplyPrice(tool, Price);
            tool.maySelectSlotItemFunc = (self, inventory, slot) => IsOurTool(self);
            tool.canSelectSlotItemFunc = (self, inventory, slot) => IsOurTool(self);
            tool.mayThisTargetItemFunc = CanTarget;
            tool.canThisTargetItemFunc = CanTarget;
            tool.onThisTargetItemFunc = Scan;
            tool.onLoaded += self => self.SetSpriteQuick(ExpansionMod.Id, "bd-content-reader");
            AudioHelper.InitSmallMachine(tool);
            return tool;
        }

        private static bool IsOurTool(GameItem? item) => item != null && item.identifier == Id &&
            GeneralHelper.IsItemOwned(item);

        // Vanilla checks both counter inventories; unowned stock can be moved onto the scale.
        private static StoreClient? Seller(GameItem item)
        {
            if (!PlayerStore.HasInstance || GeneralHelper.IsItemOwned(item) || item.parentInventory == null) return null;
            var shop = EmporiumEntry.Instance;
            if (shop == null || (!ReferenceEquals(item.parentInventory, shop.frontInvinvElement) &&
                !ReferenceEquals(item.parentInventory, shop.backInvinvElement))) return null;
            var store = PlayerStore.Instance;
            var client = store.currentClientInstance?.GetClientBlueprint();
            return store.isClientArrived && client != null && !client.isBusinessComplete &&
                client.clientIntent == StoreClient.ClientIntent.SELL ? client : null;
        }

        private static bool CanTarget(GameItem tool, GameItem item) =>
            IsOurTool(tool) && item != null && item.parentInventory != null &&
            (item.identifier == ExpansionMod.MasterId || item.identifier == ExpansionMod.CarrierId) &&
            ExpansionMod.ReadTape(item)?.Role == TapeRole.Finished &&
            (GeneralHelper.IsItemOwned(item) || Seller(item) != null);

        private static bool CanConfront(GameItem tool, GameItem item, StoreClient? seller) =>
            seller != null && IsOurTool(tool) && ReferenceEquals(Seller(item), seller) &&
            !InspectionUIManager.IsConfrontLocked() && !item.IsTag(Confronted) &&
            RentalNativeLabel.SellerMismatch(item);

        private static bool CanMatch(GameItem tool, GameItem item) => CanTarget(tool, item) &&
            GeneralHelper.IsItemOwned(item) && RentalNativeLabel.SellerMismatch(item);

        private static void Scan(GameItem tool, GameItem item)
        {
            if (!ShowScan(tool, item)) return;
            EmporiumEntry.Instance?.HideResponseWindow();
            AudioManager.Instance?.Play3("scanner_activate");
        }

        private static bool ShowScan(GameItem tool, GameItem item)
        {
            if (!CanTarget(tool, item)) return false;
            var tape = ExpansionMod.ReadTape(item);
            if (tape == null) return false;
            var seller = Seller(item);
            bool confront = CanConfront(tool, item, seller);
            string actual = ExpansionMod.L(ReaderReport.RentalKey(tape.Content.Rental));
            var details = ReaderReport.DetailLines(tape, key => ExpansionMod.L(key), (_, delta) =>
                ExpansionMod.L("tape_trait_credits", delta.ToString("+0;-0;0", System.Globalization.CultureInfo.CurrentCulture)));
            if (SurplusValueStory.IsRecording(tape.Recording))
            {
                Array.Resize(ref details, details.Length + 1);
                string Voice(string key) => $"<color=#FFD477><size=115%><b>{SurplusValueText.L(key)}</b></size></color>";
                details[details.Length - 1] = Voice("voice");
                string title = item.name;
                void Recognize()
                {
                    if (!SurplusValueStory.Recognize(tape.Recording)) return;
                    ReaderPanel.Show(title, actual, tape.Content.IsRental, new[] { SurplusValueText.L("hint") }, "", null, "", null);
                }
                void Listen()
                {
                    if (!CanTarget(tool, item) || ExpansionMod.ReadTape(item)?.Recording != tape.Recording) return;
                    ReaderPanel.Show(title, actual, tape.Content.IsRental,
                        new[] { Voice("clip"), SurplusValueText.L("clip_noise") },
                        SurplusValueText.L("recognize"), Recognize, "", null);
                }
                return ReaderPanel.Show(title, actual, tape.Content.IsRental, details, SurplusValueText.L("listen"), Listen,
                    ExpansionMod.L("reader_match_label"), CanMatch(tool, item) ? () => MatchLabel(tool, item) : (Action?)null);
            }
            return ReaderPanel.Show(item.name, actual, tape.Content.IsRental, details, ExpansionMod.L("rental_scanner_confront"),
                confront ? () => Confront(tool, item, seller) : (Action?)null, ExpansionMod.L("reader_match_label"),
                CanMatch(tool, item) ? () => MatchLabel(tool, item) : (Action?)null);
        }

        private static void MatchLabel(GameItem tool, GameItem item)
        {
            if (!CanMatch(tool, item))
            {
                if (!ShowScan(tool, item)) ReaderPanel.Close();
                return;
            }
            var tape = ExpansionMod.ReadTape(item);
            if (tape == null || !RentalNativeLabel.ApplySellerClaim(item, tape.Content.IsRental)) return;
            NegociationUIManager.Instance?.RefreshUI();
            EmporiumAudioPlayer.Instance?.audioLabeler?.Play();
            ShowScan(tool, item);
        }

        private static void Confront(GameItem tool, GameItem item, StoreClient? seller)
        {
            if (seller == null || !CanConfront(tool, item, seller)) return;
            var tape = ExpansionMod.ReadTape(item);
            var dialogue = DialogUIManager.Instance;
            if (tape == null || dialogue == null) return;
            var line = new Dialogue { priority = 6 };
            line.Append(seller.displayName, ExpansionMod.L(tape.Content.IsRental ?
                "rental_scanner_seller_rental" : "rental_scanner_seller_ordinary"));
            // StartDialogue can be rejected while higher-priority dialogue is active; no price or
            // ownership mutation until it is actually displayed. Recheck live identity on commit.
            line.SetStartAction(() =>
            {
                if (!CanConfront(tool, item, seller) || !RentalNativeLabel.RevealSellerClaim(item)) return;
                InspectableHelper.OnConfrontSuccess(item); // native success feature, -15%, one time
                NegociationUIManager.Instance?.RefreshUI();
            });
            dialogue.StartDialogue(line, false);
        }
    }
}
