using System;

namespace BraindanceExpansion
{
    internal readonly struct RentalSupplyClaim
    {
        // Per eligible vendor, not per displayed item. The following mix is conditional on an offer.
        internal static int OfferChance => Balance.Int("rental.supply.offerChancePercent", 10, 0, 100, "符合条件的卖家带来出租标签有关货物的概率（%）。");
        internal static int HonestRentalShare => Balance.Int("rental.supply.honestSharePercent", 70, 0, 100, "相关报价里如实标明出租状态的比例（%）。");
        internal static int DisguisedRentalShare => Math.Min(100 - HonestRentalShare,
            Balance.Int("rental.supply.disguisedSharePercent", 20, 0, 100, "相关报价里把出租盘伪装成普通盘的比例（%，与真实报价合计至多 100%，剩余为伪装成出租盘的普通盘）。"));
        internal static int TrackedShareOfRealRentals => Balance.Int("rental.supply.trackedSharePercent", 20, 0, 100, "卖家出售的真实出租盘中带有追踪器的比例（%）。");

        internal RentalMode Implant { get; }
        internal bool ClaimedRental { get; }
        internal bool IsMismatch => (Implant != RentalMode.None) != ClaimedRental;
        private RentalSupplyClaim(RentalMode implant, bool claimedRental)
        { Implant = implant; ClaimedRental = claimedRental; }

        internal static RentalSupplyClaim Select(int offerRoll, int trackerRoll)
        {
            if ((uint)offerRoll >= 100) throw new ArgumentOutOfRangeException(nameof(offerRoll));
            if ((uint)trackerRoll >= 100) throw new ArgumentOutOfRangeException(nameof(trackerRoll));
            if (offerRoll >= HonestRentalShare + DisguisedRentalShare)
                return new RentalSupplyClaim(RentalMode.None, true);
            return new RentalSupplyClaim(trackerRoll < TrackedShareOfRealRentals ? RentalMode.Tracked : RentalMode.Standard,
                offerRoll < HonestRentalShare);
        }

        // Seller's label is physical to this one item; never encode the claim into the recording
        // or player copies. Provenance, on the other hand, follows an actual supplier implant.
        internal Tape? Prepare(Tape? fresh, Guid revision)
        {
            if (fresh == null || fresh.Role != TapeRole.Finished || fresh.Content.IsRental) return null;
            if (Implant == RentalMode.None) return fresh;
            return Tape.Edit(fresh, Implant == RentalMode.Tracked ? EditKind.TrackedRental : EditKind.Rental, revision)
                ?.AsThirdPartyRental();
        }
    }
}
