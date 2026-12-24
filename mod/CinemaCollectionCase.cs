using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace BraindanceExpansion
{
    // The native save graph stores the position of each inventory, not its caption.
    // Append new rows at the end. Never sort existing seats by translation or artwork.
    internal sealed class CinemaCollectionCase
    {
        internal const string Id = "braindance_cinema_case";
        private const string CompleteTag = "braindance_expansion.cinema_complete_v1";
        // Absence of a preference preserves the gold cover of previously completed cases.
        private const string PlainCoverTag = "braindance_expansion.cinema_plain_cover_v1";
        internal static IReadOnlyList<string> SlotIds { get; } = Array.AsReadOnly(new[]
        {
            "afterhours", "wolf", "steak", "snow",
            "holiday", "restore", "encore", "star",
            "party", "bride", "edge", "drift",
            "fight", "abyss", "lost", "lap", "pilot",
            "drop", "whale", "angel", "double", "dream"
        });
        private static readonly int[] RowSizes = { 4, 4, 4, 5, 5 };
        private static readonly ConditionalWeakTable<GameItem, CinemaCollectionCase> Cases =
            new ConditionalWeakTable<GameItem, CinemaCollectionCase>();

        internal static string? OriginalId(GameItem? item)
        {
            if (item == null || item.identifier != ExpansionMod.MasterId || item.contentWindow != null) return null;
            var tape = ExpansionMod.ReadTape(item);
            return tape?.Role == TapeRole.Finished && tape.Source == Guid.Empty &&
                tape.Content.Release != CinemaRelease.Gold ? tape.Content.Release?.Id : null;
        }

        internal static bool OnOutsideCounter(GameItem? item)
        {
            var front = EmporiumEntry.Instance?.frontInvinvElement;
            if (front == null) return false;
            var inv = item?.parentInventory;
            for (int depth = 0; inv != null && depth < 64; depth++, inv = inv.GetParentItem()?.parentInventory)
                if (ReferenceEquals(inv, front)) return true;
            return false;
        }

        internal static bool Accepts(GameItem? item, string filmId) =>
            item != null && filmId != null && OriginalId(item) == filmId && GeneralHelper.IsItemOwned(item);

        // Dossier is the native archive box. Extend only its acceptance callback rather
        // than treating the collection case as a DOCUMENT everywhere else in the game.
        internal static void AllowInDossier(GameInventory inventory)
        {
            var original=inventory.mayInventoryAddItemFunc;
            inventory.mayInventoryAddItemFunc=(candidate,destination)=>
                candidate!=null && candidate.identifier==Id ? GeneralHelper.IsItemOwned(candidate) :
                original?.Invoke(candidate,destination)??true;
        }

        [HarmonyPatch(typeof(MiscItemDirectory),nameof(MiscItemDirectory.Dossier))]
        private static class DossierAcceptance
        {
            private static void Postfix(GameItem __result)
            {
                if(__result?.contentWindow?.childElement is GameGridInventory inventory)
                    AllowInDossier(inventory);
            }
        }

        internal static int IndexOf(string filmId)
        {
            for (int i = 0; i < SlotIds.Count; ++i)
                if (SlotIds[i] == filmId) return i;
            return -1;
        }

        internal static bool Contains(GameItem item, string filmId)
        {
            int index = IndexOf(filmId);
            return index >= 0 && Cases.TryGetValue(item, out var box) && box.Filled(index);
        }

        internal static bool IsComplete(GameItem item)
        {
            if (item == null || item.identifier != Id || item.unitCount != 1 || !Cases.TryGetValue(item, out var box))
                return false;
            for (int i = 0; i < SlotIds.Count; ++i)
                if (!box.Filled(i)) return false;
            return true;
        }

        // Snapshot physical IDs while the case is intact. The title and recording
        // cannot identify which original was purchased in the first supply visit.
        internal static Guid[]? SaleContents(GameItem item)
        {
            if (!IsComplete(item) || !Cases.TryGetValue(item, out var box)) return null;
            var ids = new Guid[SlotIds.Count];
            for (int i = 0; i < ids.Length; ++i)
            {
                var disc = ExpansionMod.ReadTape(box.slots[i].childItem);
                if (disc == null) return null;
                ids[i] = disc.Instance;
            }
            return ids;
        }

        private readonly GameItem item;
        private readonly GameSlotInventory[] slots = new GameSlotInventory[SlotIds.Count];
        private readonly MachineryText[] counts = new MachineryText[RowSizes.Length];
        private readonly MachineryProgressBar progress = new MachineryProgressBar(0f);
        private readonly MachineryText total = new MachineryText("0/" + SlotIds.Count).SetUppercase(false);
        private readonly MachineryStack layout = new MachineryStack(true);
        private int displayedCount = -1;
        private string? displayedSprite;

        internal static GameItem Create() => new CinemaCollectionCase().item;

        private CinemaCollectionCase()
        {
            item = ItemDirectory.CreateEmptyItem(Id);
            item.SetSpriteAndShapeFromMod(ExpansionMod.Id, CinemaArt.CaseSprite(false));
            InventoryArt.SetNewFootprint(item, 3, 3);
            ContainerHelper.InitContainerItemTagOnly(item);
            item.EnableTag("NOT_FOR_RESALE");
            item.mayInventoryAddItemFunc = (_, destination) =>
                !ReferenceEquals(destination, EmporiumEntry.Instance?.frontInvinvElement) &&
                !ReferenceEquals(destination, EmporiumEntry.Instance?.vendingMachineElement);
            BindControls();
            EditorCommerce.ApplyPrice(item, 500);
            int index = 0;
            for (int row = 0; row < RowSizes.Length; ++row)
            {
                var strip = new MachineryStack(false);
                for (int col = 0; col < RowSizes[row]; ++col, ++index)
                {
                    string filmId = SlotIds[index];
                    var film = CinemaRelease.Find(filmId)!;
                    var slot = new GameSlotInventory(SpriteKeys.TapeWidth, SpriteKeys.TapeHeight).SetMachineryStyle();
                    slots[index] = slot;
                    slot.SetTooltipName(ExpansionMod.L(film.TitleKey));
                    BraindanceMachineOutput.SetPlaceholder(slot, CinemaArt.FilmSprite(film));
                    slot.mayInventoryAddItemFunc = (candidate, _) =>
                        candidate != null && (ReferenceEquals(candidate, slot.childItem) ||
                            (!OnOutsideCounter(item) && Accepts(candidate, filmId)));
                    slot.onSlotAddItemEndFunc += (_, __, ___) => Refresh();
                    slot.onSlotRemoveItemEndFunc += (_, __, ___) => Refresh();
                    strip.Add(slot);
                }
                counts[row] = new MachineryText("0/" + RowSizes[row]).SetFillWidth(false);
                strip.Add(counts[row]);
                layout.Add(strip);
            }
            layout.Add(total);
            layout.Add(progress);
            // A native panel row traverses all the nested slots when the window is closed.
            var window = MachineHelper.CreateMachineryWindow(true,
                new MachineryPanel(ExpansionMod.L("cinema_collection_name"), layout, "collection"));
            item.SetContentWindow(window);
            Cases.Add(item, this);
            window.openCallback += Refresh;
            item.onLoaded += _ => Restore();
            Restore();
        }

        private void BindControls()
        {
            AudioHelper.InitSmallMachine(item); // Keep the existing open and close sounds.
            BookHelper.InitGuide(item); // Same pickup and drop as the editor handbook.
            CinemaCollectionScanner.Bind(item);
            item.mayToggleSlotItemFunc = CanSwitchCover;
            item.canToggleSlotItemFunc = CanSwitchCover;
            item.onToggleSlotItemFunc = SwitchCover;
            item.soundToggle = "interface_click";
        }

        private bool CanSwitchCover(GameItem source, GameInventory _, SlotMarker __) =>
            ReferenceEquals(source, item) && item.state.IsTag(CompleteTag) && GeneralHelper.IsItemOwned(item);

        private bool GoldCover => item.state.IsTag(CompleteTag) && !item.state.IsTag(PlainCoverTag);

        private void SwitchCover(GameItem source, GameInventory inventory, SlotMarker slot)
        {
            if (!CanSwitchCover(source, inventory, slot)) return;
            item.SetEnableDisableTag(PlainCoverTag, GoldCover);
            RefreshCover();
        }

        private bool Filled(int index)
        {
            var disc = slots[index].childItem;
            return disc != null && ReferenceEquals(disc.parentInventory, slots[index]) && Accepts(disc, SlotIds[index]);
        }

        private void Restore()
        {
            item.name = ExpansionMod.L("cinema_collection_name");
            item.shortDescription = ExpansionMod.L("cinema_collection_desc");
            displayedCount = -1;
            displayedSprite = null;
            Refresh();
        }

        private void Refresh()
        {
            int index = 0, amount = 0;
            for (int row = 0; row < RowSizes.Length; ++row)
            {
                int filled = 0;
                for (int col = 0; col < RowSizes[row]; ++col, ++index)
                    if (Filled(index)) ++filled;
                amount += filled;
                var text = filled + "/" + RowSizes[row];
                if (counts[row].GetText() != text) counts[row].SetText(text);
            }
            if (amount != displayedCount)
            {
                displayedCount = amount;
                total.SetText(ExpansionMod.L("cinema_collection_count", amount, SlotIds.Count));
                progress.SetValue((float)amount / SlotIds.Count);
                layout.Validate();
            }
            // The finish is a permanent cosmetic reward. Sale and tooltips always inspect physical discs.
            if (amount == SlotIds.Count && !item.state.IsTag(CompleteTag)) item.EnableTag(CompleteTag);
            RefreshCover();
        }

        private void RefreshCover()
        {
            var sprite = CinemaArt.CaseSprite(GoldCover);
            if (sprite == displayedSprite) return;
            item.SetSpriteQuick(ExpansionMod.Id, sprite);
            displayedSprite = sprite;
        }
    }
}
