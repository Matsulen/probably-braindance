using System;

namespace BraindanceExpansion
{
    // Local QA only; compiled neither into the normal DLL nor into the commerce-only QA DLL.
    internal static class QaActorFunding
    {
        private const int Slot = 18;
        private const int Amount = 15000;
        private const string GrantKey = "qa_actor_grant_15000_slot18_v1";
        private static bool funding;

        internal static void GrantOnce(ModLog? log)
        {
            if (log == null || funding || !TryTestStore(log, out var store) || store == null) return;
            if (ModHelper.GetModDataBool(ExpansionMod.Id, GrantKey))
            {
                log.Log($"[BD QA] ACTOR FUNDS skipped: already granted in this test save; cash={store.GetCash()}.");
                return;
            }

            int before = store.GetCash();
            if (before < 0 || before > int.MaxValue - Amount)
            {
                log.Warning("[BD QA] ACTOR FUNDS refused: invalid or unrepresentable in-game cash.");
                return;
            }

            funding = true;
            try
            {
                // Prevent duplicate clicks or re-entrant callbacks. If the grant genuinely did
                // not change the wallet, release the marker and report the failure.
                ModHelper.SetModDataBool(ExpansionMod.Id, GrantKey, true);
                if (!ModHelper.GetModDataBool(ExpansionMod.Id, GrantKey))
                {
                    log.Warning("[BD QA] ACTOR FUNDS refused: no active persistent test state.");
                    return;
                }

                try { ModHelper.AddCredit(Amount, true); }
                finally
                {
                    int after = store.GetCash();
                    if (after == before)
                    {
                        ModHelper.RemoveModData(ExpansionMod.Id, GrantKey);
                        log.Warning("[BD QA] ACTOR FUNDS failed: wallet unchanged; fixture not consumed.");
                    }
                    else if (after == before + Amount)
                    {
                        log.Log($"[BD QA] ACTOR FUNDS granted {Amount} game credits once; slot={Slot} cash={before}->{after}. No services unlocked.");
                    }
                    else
                    {
                        log.Warning($"[BD QA] ACTOR FUNDS unexpected change {before}->{after}; no repeat permitted.");
                    }
                }
            }
            catch (Exception e) { log.Warning("[BD QA] ACTOR FUNDS stopped: " + e.GetType().Name); }
            finally { funding = false; }
        }

        internal static void Inspect(ModLog? log)
        {
            if (log == null || !TryTestStore(log, out var store) || store == null) return;
            int day = StoreStation.Instance == null ? -1 : StoreStation.GetDayCounter();
            log.Log($"[BD QA] ACTOR RUN slot={Slot} day={day} cash={store.GetCash()} " +
                $"grantUsed={ModHelper.GetModDataBool(ExpansionMod.Id, GrantKey)}");
            ActorAppointments.InspectProof(log, store);
        }

        private static bool TryTestStore(ModLog log, out PlayerStore? store)
        {
            store = null;
            if (!PlayerStore.HasInstance)
            {
                log.Warning("[BD QA] ACTOR refused: no loaded test run.");
                return false;
            }

            var current = PlayerStore.Instance;
            if (current.saveSlotId != Slot)
            {
                log.Warning($"[BD QA] ACTOR refused: active native slot {current.saveSlotId} is not dedicated slot {Slot}.");
                return false;
            }
            store = current;
            return true;
        }
    }
}
