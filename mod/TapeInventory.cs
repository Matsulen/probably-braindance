using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace BraindanceExpansion
{
    public sealed partial class ExpansionMod
    {
        private const string ContrabandMarkupFeature = "contrabandMarkUp";
        private static readonly HashSet<GameItem> RentalMediaLoaded = new HashSet<GameItem>();
        private static readonly HashSet<GameItem> MaskedMediaLoaded = new HashSet<GameItem>();

        private static GameItem CreateTape(string id, Tape state)
        {
            var item = ItemDirectory.CreateEmptyItem(id);
            item.SetSpriteAndShapeFromMod(Id, SpriteKeys.TapeForFootprint(state.Role, horizontal: true, vertical: false, content: state.Content));
            InventoryArt.SetNewFootprint(item, SpriteKeys.TapeWidth, SpriteKeys.TapeHeight);
            LimitToOne(item);
            WriteTape(item, state);
            item.onLoaded += OnTapeLoaded;
            return item;
        }

        // A single drag can probe multiple machine inputs, outputs and collection slots.
        // Only the immutable decoded payload is reusable. Always recheck the physical item.
        private sealed class TapeCache
        {
            internal string? Payload;
            internal Tape? Decoded;
        }
        private static readonly ConditionalWeakTable<GameItem, TapeCache>.CreateValueCallback NewTapeCache = _ => new TapeCache();
        private static readonly ConditionalWeakTable<GameItem, TapeCache> Tapes =
            new ConditionalWeakTable<GameItem, TapeCache>();

        internal static Tape? ReadTape(GameItem? item)
        {
            if (item == null || item.unitCount != 1 ||
                (item.identifier != MasterId && item.identifier != CarrierId)) return null;
            var payload = item.ReadTagString(TapeTag);
            if (string.IsNullOrEmpty(payload)) return null;
            var cache = Tapes.GetValue(item, NewTapeCache);
            if (cache.Payload != payload)
            {
                cache.Decoded = Tape.Read(payload);
                cache.Payload = payload;
            }
            var tape = cache.Decoded;
            if (tape == null) return null;
            return (item.identifier == MasterId && tape.Role != TapeRole.Blank && tape.Source == Guid.Empty) ||
                   (item.identifier == CarrierId && (tape.Role == TapeRole.Blank ||
                    (tape.Role == TapeRole.Finished && tape.Source != Guid.Empty))) ? tape : null;
        }

        internal static void WriteTape(GameItem item, Tape state)
        {
            var previous = ReadTape(item);
            if (previous?.Role == TapeRole.Finished && previous.Revision != state.Revision) BraindanceSpecialization.ClearStarterEstimate(item);
            if (previous?.Content.IsRental == true && !state.Content.IsRental) RentalNativeLabel.ClearSupplierSticker(item);
            item.ModifyTag(TapeTag, tag => { tag.SetEnabled(true); tag.SetString(state.Encode()); }, skipValidate: true);
            ApplyPresentation(item, state);
        }

        private static void ApplyPresentation(GameItem item, Tape? state)
        {
            item.RemoveGameItemType(TypeHelper.LOWTECH);
            ApplyCategory(item, state?.Role == TapeRole.Finished);
            NativeCategory.SyncCopy(item, state);
            bool isLuxury = TapeMarketRules.HasLuxuryType(state);
            if (isLuxury && !item.IsGameItemType(TypeHelper.LUXURY_ITEM))
                item.SetGameItemType(TypeHelper.LUXURY_ITEM);
            else if (!isLuxury && item.IsGameItemType(TypeHelper.LUXURY_ITEM))
                item.RemoveGameItemType(TypeHelper.LUXURY_ITEM);
            if (state?.Role == TapeRole.Raw && NativeCategory.EnsureUnfinished())
            {
                if (!item.IsGameItemType(NativeCategory.UnfinishedType))
                    item.SetGameItemType(NativeCategory.UnfinishedType);
            }
            else if (item.IsGameItemType(NativeCategory.UnfinishedType))
                item.RemoveGameItemType(NativeCategory.UnfinishedType);
            if (state == null)
            {
                item.name = L("unreadable_tape");
                return;
            }
            var name = L(state.Role == TapeRole.Raw ? "raw" : state.Role == TapeRole.Blank ? "blank" :
                state.Content.IsBlack ? "finished_black" : "finished");
            item.name = state.Content.Release is CinemaRelease film
                ? L(film == CinemaRelease.Gold ? "cinema_gold_name" : "cinema_name", L(film.TitleKey)) :
                state.Role == TapeRole.Finished && ConfirmedThemeCatalog.Find(state.Content.PrimaryTheme) is PrimaryDefinition theme
                ? L("finished_with_theme", name, L("primary_theme_" + theme.Id)) : name;
            RefreshTapeSprite(item,state);
            BiancaRewards.Apply(item, state);
            if (state.Content.IsMosaicked)
                RemoveCurrentContraband(item);
            else if (state.Content.IsEffectivelyContraband)
            {
                if (state.Content.RecordedPrimaryBase.HasValue)
                {
                    int targetLevel = state.Content.EffectiveContrabandLevel;
                    if (ContrabandHelper.GetContrabandLevelInInt(item) != targetLevel)
                    {
                        if (item.FindItemFeatureByCategory(ContrabandMarkupFeature) != null)
                            item.RemoveFeatureByCategory(ContrabandMarkupFeature);
                        ContrabandHelper.InitContrabandItem(item, targetLevel);
                    }
                }
                else if (!ContrabandHelper.IsContraband(item)) ContrabandHelper.InitContrabandItem(item);
            }
            // Special-content trial premium is item-local; vanilla applies any contraband markup itself.
            var value = BraindanceSpecialization.Price(item, state);
            item.SetValue(value);
            item.unitBaseValue = value;
            RentalNativeLabel.Apply(item, state);
            RentalCategory.Sync(item, state);
        }

        internal static void RefreshTapeSprite(GameItem item,Tape state)
        {
            // Loaded items retain their saved footprint. A state change only rebinds art.
            bool vertical = InventoryArt.HasFullFootprint(item, 1, 2);
            bool square = InventoryArt.HasFullFootprint(item, 1, 1);
            var sprite = ShellArt.NativeKey(item,state,vertical,square);
            item.SetSpriteQuick(Id, ShellArt.Supports(state) ? ShellArt.Resolve(ShellArt.Read(item),vertical,square,sprite,ShellArt.NativeKey(item,state,false,false)) : sprite);
        }

        private static void OnTapeLoaded(GameItem item)
        {
            var state = ReadTape(item);
            ApplyPresentation(item, state);
            if (state?.Content.IsMosaicked == true) MaskedMediaLoaded.Add(item);
            if (state?.Role == TapeRole.Finished) RentalMediaLoaded.Add(item);
        }

        private static void FinishMaskedLoad()
        {
            // Native saved item features can restore after onLoaded. Visit only masked tapes from that load.
            try
            {
                foreach (var item in RentalMediaLoaded)
                {
                    var rentalTape = ReadTape(item);
                    if (rentalTape == null) continue;
                    NativeCategory.SyncCopy(item, rentalTape);
                    RentalNativeLabel.Apply(item, rentalTape);
                    RentalCategory.Sync(item, rentalTape);
                }
                foreach (var item in MaskedMediaLoaded)
                {
                    var state = ReadTape(item);
                    if (state?.Content.IsMosaicked != true) continue;
                    RemoveCurrentContraband(item);
                    var value = BraindanceSpecialization.Price(item, state);
                    item.SetValue(value);
                    item.unitBaseValue = value;
                }
            }
            finally { MaskedMediaLoaded.Clear(); RentalMediaLoaded.Clear(); }
        }

        private static void RemoveCurrentContraband(GameItem item)
        {
            // This changes only the item now, not any prior sale, suspicion, heat, or investigation.
            ContrabandHelper.RemoveContrabandStatus(item);
            if (item.FindItemFeatureByCategory(ContrabandMarkupFeature) != null)
                item.RemoveFeatureByCategory(ContrabandMarkupFeature);
        }

        private static void ApplyCategory(GameItem item, bool finishedOrPlayer)
        {
            item.SetEnableDisableTag(CategoryTag, finishedOrPlayer);
            // The category drives native gameplay even before the localized label is ready.
            if (finishedOrPlayer)
            {
                if (!item.IsGameItemType(NativeCategory.Type))
                    item.SetGameItemType(NativeCategory.Type);
            }
            else if (item.IsGameItemType(NativeCategory.Type))
                item.RemoveGameItemType(NativeCategory.Type);
        }

        private static void ResetPendingTapeLoads(string unused) { RoughCutPanel.CloseAll(); MaskedMediaLoaded.Clear(); RentalMediaLoaded.Clear(); }
    }
}
