using System;

namespace BraindanceExpansion
{
    internal static class QaRentalFixture
    {
        internal static void Appraisal(ModLog? log)
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance.saveSlotId != 18 || EmporiumEntry.Instance == null) return;
            var shop = EmporiumEntry.Instance;
            var scanner = ModHelper.SpawnItem(RentalAppraiser.Id);
            if (scanner == null || !SafeOwnedPlacement.TryPlace(shop, scanner)) return;
            var theme = ConfirmedThemeCatalog.Find("food");
            if (theme == null) return;
            for (int i = 0; i < 2; i++)
            {
                var item = ModHelper.SpawnItem(ExpansionMod.MasterId);
                if (item == null) continue;
                var original = theme.CreateFinished(Guid.NewGuid(), Guid.NewGuid(), 2, theme.FixedBase);
                if (original == null) continue;
                var tape = i == 0 ? Tape.Edit(original, EditKind.Rental, Guid.NewGuid()) : original;
                if (tape == null) continue;
                ExpansionMod.WriteTape(item, tape);
                if (!RentalNativeLabel.ApplySellerClaim(item, i == 1)) continue;
                bool matches = RentalNativeLabel.SellerMismatch(item);
                int before = (int)item.GetNegociatedValue();
                bool shown = RentalNativeLabel.ClaimedRental(item, tape);
                if (!SafeOwnedPlacement.TryPlace(shop, item)) continue;

                log?.Log("[BD QA] APPRAISAL true=" + tape.Content.IsRental + " label=" + shown + " mismatch=" +
                    (matches && tape.Content.IsRental != shown) + " quote=" + before);
            }
        }

        internal static void Place(ModLog? log, bool tracked)
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance.saveSlotId != 18 || EmporiumEntry.Instance == null) return;
            var item = ModHelper.SpawnItem(ExpansionMod.MasterId);
            if (item == null) return;
            var theme = ConfirmedThemeCatalog.Find("sex");
            var tape = theme?.CreateFinished(Guid.NewGuid(), Guid.NewGuid(), 2, theme.FixedBase);
            var rental = tape == null ? null : Tape.Edit(tape, tracked ? EditKind.TrackedRental : EditKind.Rental, Guid.NewGuid());
            if (rental == null) return;
            ExpansionMod.WriteTape(item, rental);
            if (!SafeOwnedPlacement.TryPlace(EmporiumEntry.Instance, item)) return;
            log?.Log("[BD QA] RENT loaded=" + item.IsGameItemType(NativeCategory.RentalType) +
                " mode=" + rental.Content.Rental + " before=" + RentalNativeLabel.PriceBeforeRental(item) +
                " quote=" + item.GetNegociatedValue() + " editable=" + LabelerHelper.GetEditableLabelCount(item));
        }
    }
}
