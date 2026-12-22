using System;
using HarmonyLib;

namespace BraindanceExpansion
{
    // The shot and report remain native transactions. Only Bianca supplies extra dialogue
    // and advances the mod story after the game confirms the action.
    internal static class BiancaSecurity
    {
        private const string BiancaId = "braindance_expansion.bianca";
        private static bool enabled;
        internal static event Action? Ended;
        internal static void Enable() => enabled = true;
        internal static void Disable() => enabled = false;

        private static bool IsBianca(StoreClient? client) =>
            enabled && client != null && client.identifier == BiancaId && client.isAug;

        internal static void Prepare(StoreClient client)
        {
            if (client.identifier != BiancaId) return;
            client.isAug = true;
            client.arrestable = true;
            client.nonDismissableArrestable = true;
            client.forceShootable = true;
            client.unholsterDialogue = () =>
            {
                var reaction = new Dialogue();
                reaction.SetPriority(6);
                reaction.Append(client.displayName, ExpansionMod.L("bianca_aim"));
                return reaction;
            };
            client.onReportAction += () =>
            {
                if (IsBianca(client)) Ended?.Invoke();
            };
        }

        [HarmonyPatch(typeof(StoreUIManager), nameof(StoreUIManager.Shoot))]
        private static class OnShot
        {
            private static void Prefix(StoreUIManager __instance, out bool __state) => __state = __instance.isShot;

            private static void Postfix(StoreUIManager __instance, bool __state)
            {
                if (!enabled || __state || !__instance.isShot || !PlayerStore.HasInstance) return;
                if (IsBianca(AugHelper.GetShotClient()?.GetClientBlueprint())) Ended?.Invoke();
            }
        }

        [HarmonyPatch(typeof(StoreClientDialogList), nameof(StoreClientDialogList.SecShootoutDialog))]
        private static class RecognizeShot
        {
            private static void Postfix(Dialogue __result)
            {
                if (!enabled || !PlayerStore.HasInstance || __result == null ||
                    !IsBianca(AugHelper.GetShotClient()?.GetClientBlueprint())) return;
                var tail = __result;
                while (tail.nextDialogue != null) tail = tail.nextDialogue;
                tail.NextDialogue().Append("SEC", ExpansionMod.L("bianca_security_body"));
            }
        }

        // Repeated successful story visits are not escaped attacks in the base game.
        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.DismissCurrentClient))]
        private static class PeacefulDismissal
        {
            private static void Prefix(PlayerStore __instance, out StoreClient? __state)
            {
                var client = __instance.currentClientInstance?.GetClientBlueprint();
                __state = IsBianca(client) && !client!.reported && !StoreUIManager.Instance.isShot ? client : null;
                if (__state != null) __state.isAug = false;
            }
            private static void Finalizer(StoreClient? __state)
            {
                if (__state != null) __state.isAug = true;
            }
        }
    }
}
