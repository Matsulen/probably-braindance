
namespace BraindanceExpansion
{
    internal static class ActorCounterRules
    {
        internal static bool IsContractMaster(Tape? tape, System.Guid contractId) =>
            contractId != System.Guid.Empty && tape?.Instance == contractId;

        // Player ownership alone is not enough: the outside counter isn't saved.
        internal static bool PickupEligible(bool attached, bool owned, bool onOutsideCounter) =>
            attached && owned && !onOutsideCounter;
    }
}
