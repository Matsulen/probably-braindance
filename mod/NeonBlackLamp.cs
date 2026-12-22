using System;
using HarmonyLib;
using UnityEngine;

namespace BraindanceExpansion
{
    internal static class NeonBlackLamp
    {
        private static bool enabled;
        private static bool attemptedArt;
        private static bool reportedArtFailure;
        private static Texture2D? lightMask;
        private static ModLog? log;

        internal static void Enable(ModLog? modLog)
        {
            enabled = true;
            log = modLog;
            attemptedArt = false;
            reportedArtFailure = false;
            DarkLampVisitCooldown.Enable();
            BlackLampTip.Enable();
            BlackBraindanceSupplier.Enable(modLog);
            ModHook.OnModAssetsLoaded += ReadAssets;
            ModHook.OnGameLoadedLate += PrepareOnLoad;
            ModHook.OnNewGameStarted += PrepareOnNew;
        }

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnModAssetsLoaded -= ReadAssets;
            ModHook.OnGameLoadedLate -= PrepareOnLoad;
            ModHook.OnNewGameStarted -= PrepareOnNew;
            RefreshSavedNeonInShowcase();
            BlackLampTip.Disable();
            DarkLampVisitCooldown.Disable();
            BlackBraindanceSupplier.Disable();
            NeonLampArt.Release();
            lightMask = null;
            log = null;
        }

        private static void ReadAssets(LoadedMod mod)
        {
            if (mod.Manifest.ID != ExpansionMod.Id) return;
            if (mod.Textures.TryGetValue(BlackLampRules.MaskKey, out var mask)) lightMask = mask;
            PrepareArt();
        }

        private static void PrepareOnNew(string scenario) => PrepareOnLoad();

        private static void PrepareOnLoad()
        {
            if (NeonLampArt.Cached == null)
            {
                PrepareArt();
                if (NeonLampArt.Cached == null)
                    WarnArt("missing or unavailable game sprite / announced mask");
                else
                    RefreshSavedNeonInShowcase();
            }
        }

        private static void PrepareArt()
        {
            if (!enabled || attemptedArt || lightMask == null) return;
            try
            {
                // Look up the already-installed stock sprite. Only this mod's transparent mask is shipped.
                var nativeLamp = RenderHandler.LoadFromAtlas(BlackLampRules.NativeAtlas, BlackLampRules.LampId);
                if (nativeLamp == null || nativeLamp.name != BlackLampRules.LampId) return;
                attemptedArt = true;
                if (!NeonLampArt.TryPrepare(nativeLamp, lightMask))
                    WarnArt("unexpected sprite or B mask geometry");
            }
            catch (Exception e)
            {
                // Loader callbacks can precede native sprite initialization; retry on the game-load hook
                // if lookup, rather than composition, was what failed.
                if (attemptedArt) WarnArt(e.GetType().Name);
            }
        }

        private static void WarnArt(string reason)
        {
            if (reportedArtFailure) return;
            reportedArtFailure = true;
            log?.Warning("Black lamp neon mode will use the native fallback: " + reason);
        }

        private static bool IsBlackLamp(GameItem? item) => item?.identifier == BlackLampRules.LampId;

        private static bool HasNeonMark(GameItem item) => item.IsTag(BlackLampRules.NeonTag);

        private static void SetNeonMark(GameItem item, bool selected) =>
            // The immediate native refresh reads modifiedState, not the just-written base state.
            item.ModifyTag(BlackLampRules.NeonTag, tag => tag.SetEnabled(selected), skipValidate: false);

        private static bool IsReady() =>
            enabled && NeonLampArt.Cached != null && BlackBraindanceSupplier.EnsureRegistered();

        private static bool OwnNeonTarget(GameItem? item)
        {
            if (item == null || !IsBlackLamp(item) || !HasNeonMark(item)) return false;
            var targets = BlackLampHelper.TARGETS;
            return targets != null && targets.Length == 3 &&
                item.ReadTagString(BlackLampHelper.LAMP_TARGET_TAG) == targets[0] && IsReady();
        }

        private static void RefreshSavedNeonInShowcase()
        {
            if (!PlayerStore.HasInstance) return;
            var items = EmporiumEntry.Instance?.showcaseElement?.childItems;
            if (items == null) return;
            foreach (var item in items)
                if (item != null && IsBlackLamp(item) && HasNeonMark(item))
                    BlackLampHelper.RefreshLampSprite(item);
        }

        [HarmonyPatch(typeof(BlackLampHelper), nameof(BlackLampHelper.GetTarget))]
        private static class TargetPatch
        {
            private static void Postfix(GameItem item, ref string __result)
            {
                // With this mod disabled or its artwork unavailable, the stored stock target is still first.
                if (OwnNeonTarget(item)) __result = BlackLampRules.SupplierId;
            }
        }

        [HarmonyPatch(typeof(BlackLampHelper), nameof(BlackLampHelper.CycleTarget))]
        private static class CyclePatch
        {
            private readonly struct CycleState
            {
                internal bool WasMarked { get; }
                internal bool WasNeon { get; }
                internal bool WasLast { get; }
                internal CycleState(bool wasMarked, bool wasNeon, bool wasLast)
                {
                    WasMarked = wasMarked;
                    WasNeon = wasNeon;
                    WasLast = wasLast;
                }
            }

            private static void Prefix(GameItem item, out CycleState __state)
            {
                __state = default;
                if (!enabled || !IsBlackLamp(item)) return;
                var targets = BlackLampHelper.TARGETS;
                if (targets == null || targets.Length != 3) return;
                var target = BlackLampHelper.GetTarget(item);
                __state = new CycleState(HasNeonMark(item), target == BlackLampRules.SupplierId, target == targets[2]);
            }

            private static void Postfix(GameItem item, CycleState __state)
            {
                if (!enabled || !IsBlackLamp(item) || !(__state.WasMarked || __state.WasLast)) return;
                var targets = BlackLampHelper.TARGETS;
                if (targets == null || targets.Length != 3) return;
                bool first = item.ReadTagString(BlackLampHelper.LAMP_TARGET_TAG) == targets[0];
                var selectNeon = BlackLampRules.IsNeonAfterCycle(__state.WasNeon, IsReady(), __state.WasLast, first);
                if (selectNeon == __state.WasMarked) return;
                SetNeonMark(item, selectNeon);
                // Native cycle already played its sound; this call only rebinds stock geometry/rendering.
                BlackLampHelper.RefreshLampSprite(item);
            }
        }

        [HarmonyPatch(typeof(GameItemElement), nameof(GameItemElement.ResolveSpriteByName))]
        private static class ResolveLampArtPatch
        {
            private static void Postfix(GameItemElement __instance, string name, ref Sprite __result)
            {
                if (!enabled || name != BlackLampRules.NativeFirstLitSprite ||
                    !OwnNeonTarget(__instance)) return;
                // The vanilla lit name is only emitted by RefreshLampSprite while displayed.
                var sprite = NeonLampArt.Cached;
                if (sprite != null) __result = sprite;
            }
        }
    }
}
