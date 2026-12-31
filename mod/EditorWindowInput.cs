using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BraindanceExpansion
{
    // The game has two window families. Paper focus returns raised PixelWindows to
    // their original canvas; native PixelWindow focus raises them again. Do not
    // create a third canvas or force our windows above native confirmation dialogs.
    internal static class EditorWindowInput
    {
        private static readonly List<RaycastResult> Hits = new List<RaycastResult>();

        internal static GameObject? HitWindow()
        {
            var events = EventSystem.current;
            if (!ModWindowFocus.AnyActive || events == null) return null;
            Hits.Clear();
            try
            {
                events.RaycastAll(new PointerEventData(events) { position = Input.mousePosition }, Hits);
                // RaycastAll is already ordered by Unity's actual visual/input priority.
                // Do not search past the first hit: a native window or confirmation wins.
                if (Hits.Count == 0) return null;
                var hit = Hits[0].gameObject;
                return hit != null ? hit.GetComponentInParent<ModWindowFocus>()?.Root : null;
            }
            finally { Hits.Clear(); }
        }

        [HarmonyPatch(typeof(PaperUI), nameof(PaperUI.Show), new System.Type[0])]
        private static class NativePaperShow
        {
            private static void Postfix(PaperUI __instance)
            {
                if (__instance.ModId == ExpansionMod.Id && __instance.Root != null)
                    ModWindowFocus.Register(__instance.Root);
            }
        }

        [HarmonyPatch(typeof(StoreUIManager), nameof(StoreUIManager.CheckRaycast))]
        private static class NativeHover
        {
            private static void Postfix(StoreUIManager __instance)
            {
                var root = HitWindow();
                if (root == null) return;
                // The vanilla raised-window check ignores paper widgets and can report
                // a native hit underneath. Use the topmost hit for our marked windows only.
                __instance.hoveringStoreUI = true;
                if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1))
                    PaperPanelFocusStamp.BumpPanel(root);
            }
        }

        [HarmonyPatch(typeof(CustomEventHandler), "UpdateRayCast")]
        private static class NativeDoubleClick
        {
            private static void Postfix(ref TreeNodeRender? ___rayCastResult)
            {
                // The native double-click scanner searches all hits for TreeNodeRender,
                // skipping our Unity buttons. Never double-click a hidden item.
                if (HitWindow() != null) ___rayCastResult = null;
            }
        }
    }
}
