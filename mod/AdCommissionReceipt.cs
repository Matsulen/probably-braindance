using System;
using System.Globalization;
using UnityEngine;

namespace BraindanceExpansion
{
    internal static class AdCommissionReceipt
    {
        internal const string ItemId = "braindance_expansion_ad_commission_receipt";
        private const string DataTag = "braindance_expansion.ad_commission_receipt_v1";
        internal const string Icon = "bd-ad-receipt-icon";
        internal const string Paper = "bd-ad-receipt-paper";
        internal const string ViewId = "bd_ad_receipt_view";
        internal const int ItemWidth = 2;
        internal const int ItemHeight = 1;
        internal const int PaperWidth = 582;
        internal const int PaperHeight = 256;
        private const string CloseId = "bd-receipt-close";
        private static PaperUI? opened;
        private static ModLog? log;

        internal static void Enable(ModLog? logger)
        {
            log = logger;
            ModHook.OnGameLoadedInit += Close;
        }

        internal static void Disable()
        {
            ModHook.OnGameLoadedInit -= Close;
            Close();
            log = null;
        }

        internal static GameItem Create()
        {
            var item = ItemDirectory.CreateEmptyItem(ItemId);
            item.SetSpriteAndShapeFromMod(ExpansionMod.Id, Icon);
            InventoryArt.SetNewFootprint(item, ItemWidth, ItemHeight);
            item.SetGameItemType(TypeHelper.DOCUMENT);
            item.EnableTag(TypeHelper.DOCUMENT);
            item.EnableTag(GeneralHelper.IMPORTANT_TAG);
            item.EnableTag("GUIDE_PAPER_TAG");
            BookHelper.InitPaperGuide(item);
            item.SetValue(0);
            item.unitBaseValue = 0;
            item.mayStackItemFunc = (first, second) => false;
            item.maxSlotAmountItemFunc = (element, inventory, slot) => 1;
            item.SetUnitCount(1);
            SetLabels(item);
            item.onLoaded += SetLabels;
            item.mayActivateSlotItemFunc = (doc, inventory, marker) => CanRead(doc);
            item.canActivateSlotItemFunc = (doc, inventory, marker) => CanRead(doc);
            item.onActivateSlotItemFunc = (doc, inventory, marker) => Open(doc);
            return item;
        }

        private static void SetLabels(GameItem item)
        {
            bool isRental = Read(item)?.IsRental == true;
            item.name = ExpansionMod.L(isRental ? "rental_receipt_title" : "ad_commission_title");
            item.shortDescription = ExpansionMod.L(isRental ? "rental_receipt_item_desc" : "ad_receipt_item_desc");
        }

        internal static GameItem? Make(long amount, int transactions, bool isRental = false)
        {
            var data = AdReceiptData.Create(amount, transactions, isRental);
            if (!data.HasValue) return null;
            var item = ModHelper.SpawnItem(ItemId);
            if (item == null || item.identifier != ItemId) return null;
            item.ModifyTag(DataTag, tag => { tag.SetEnabled(true); tag.SetString(data.Value.Encode()); }, skipValidate: false);
            if (!Read(item).HasValue) return null;
            SetLabels(item);
            return item;
        }

        internal static AdReceiptData? Read(GameItem? item) => item?.identifier == ItemId && item.unitCount == 1
            ? AdReceiptData.Read(item.ReadTagString(DataTag)) : null;

        private static bool CanRead(GameItem item) => item?.identifier == ItemId &&
            GeneralHelper.IsItemOwned(item) && HealthData.CanRead() && Read(item).HasValue;

        private static void Open(GameItem item)
        {
            if (!CanRead(item) || !(Read(item) is AdReceiptData data)) return;
            try
            {
                Close();
                BetterFeelPaperArt.UseReceipt(log);
                var paper = CreateSinglePage(data.IsRental, out bool nativeCloseArt);
                // Positions use the native receipt's left title/body areas, leaving the right seal untouched.
                paper.AddText(34, 23, 406, 34, ExpansionMod.L(data.IsRental ? "rental_receipt_title" : "ad_commission_title"), "body", "bd-title", "left", 25);
                paper.AddText(34, 72, 391, 135, ExpansionMod.L(data.IsRental ? "rental_receipt_body" : "ad_commission_note",
                    data.Amount.ToString("N0", CultureInfo.CurrentCulture), data.Transactions.ToString("N0", CultureInfo.CurrentCulture)),
                    "body", "bd-body", "left", 21);
                opened = paper;
                if (!nativeCloseArt) paper.Rebuilt += MakeCloseHitTargetClear;
                paper.Show();
                if (!nativeCloseArt) MakeCloseHitTargetClear(paper);
#if BRAINDANCE_QA
                if (PlayerStore.HasInstance && PlayerStore.Instance.saveSlotId == 18)
                    log?.Log($"[BD QA] D RECEIPT OPEN amount={data.Amount} sales={data.Transactions}; " +
                        $"design={paper.DesignSize} display={paper.DisplaySize} pages={paper.PageCount} chrome={paper.Data.chrome.Count}; " +
                        $"close={(nativeCloseArt ? "native sprite" : "visible x")}.");
#endif
            }
            catch (Exception e) { log?.Warning("BetterFeel receipt display unavailable: " + e.GetType().Name); }
        }

        private static PaperUI CreateSinglePage(bool isRental, out bool nativeCloseArt)
        {
            // Match Books/Paper's FromData route, avoiding CreatePaper's automatic zoom, flip and page indicator.
            string? icon = NativeCloseIcon();
            nativeCloseArt = icon != null;
            var data = new PaperBookData
            {
                id = ViewId, title = ExpansionMod.L(isRental ? "rental_receipt_title" : "ad_commission_title"), background = ExpansionMod.Id + ":" + Paper,
                width = PaperWidth, height = PaperHeight, designWidth = PaperWidth, designHeight = PaperHeight,
                zoomable = false
            };
            var page = new PaperPageData { name = ViewId };
            data.pages.Add(page);
            const int x = PaperWidth - 48;
            const int y = 9;
            const int size = 30;
            data.chrome.Add(new PaperElementData
            {
                type = "button", id = CloseId, action = "close", sprite = icon,
                x = x, y = y, w = size, h = size
            });
            if (!nativeCloseArt)
            {
                // The runtime's missing-icon fallback is a blue quad with NO label for built-in close.
                // Put a legible glyph below its transparent native hit area; no external image or new control.
                page.elements.Add(new PaperElementData
                {
                    type = "text", id = "bd-receipt-close-glyph", text = "×",
                    x = x, y = y, w = size, h = size, style = "body", color = "#33291C",
                    fontSize = 27, align = "center", valign = "middle", wrap = false, raycast = false
                });
            }
            return PaperUI.FromData(ExpansionMod.Id + ":" + ViewId, data, ExpansionMod.Id);
        }

        private static string? NativeCloseIcon()
        {
            foreach (var key in new[] { PaperAssets.SPRITE_CLOSE, "close_button_n" })
                if (PaperAssets.TryResolve(key, ExpansionMod.Id, out var sprite) && sprite != null && sprite.name == key)
                    return key;
            return null;
        }

        private static void MakeCloseHitTargetClear(PaperUI paper)
        {
            var image = paper.Get(CloseId)?.image;
            if (image == null) return;
            // Native Button must stay raycastable even though its missing-sprite quad is invisible.
            image.canvasRenderer.cullTransparentMesh = false;
            image.color = Color.clear;
        }

        private static void Close()
        {
            var paper = opened;
            opened = null;
            if (paper != null) paper.Close();
        }

#if BRAINDANCE_QA
        internal static void PlacePreview(ModLog? logger)
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance.saveSlotId != 18 || EmporiumEntry.Instance == null)
            { logger?.Log("[BD QA] RECEIPT VISUAL ONLY blocked: slot 18 required."); return; }
            var store = PlayerStore.Instance;
            int cash = store.GetCash();
            var item = Make(56, 1);
            bool placed = item != null && SafeOwnedPlacement.TryPlace(EmporiumEntry.Instance, item);
            logger?.Log($"[BD QA] RECEIPT VISUAL ONLY placed={placed} amount=56 sales=1; cashBefore={cash} cashAfter={store.GetCash()}.");
        }
#endif
    }
}
