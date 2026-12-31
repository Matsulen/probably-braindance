using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BraindanceExpansion
{
    // The game has two window families. Paper focus returns raised PixelWindows to
    // their original canvas; native PixelWindow focus raises them again. Do not
    // create a third canvas or force the editor above native confirmation dialogs.
    internal static class EditorWindowInput
    {
        private static readonly List<RaycastResult> Hits = new List<RaycastResult>();

        internal static GameObject? HitEditor()
        {
            var root = EditorPanel.InputRoot;
            var events = EventSystem.current;
            if (root == null || events == null) return null;
            Hits.Clear();
            try
            {
                events.RaycastAll(new PointerEventData(events) { position = Input.mousePosition }, Hits);
                // RaycastAll is already ordered by Unity's actual visual/input priority.
                // Do not search past the first hit: a native window or confirmation wins.
                if (Hits.Count == 0) return null;
                var hit = Hits[0].gameObject;
                return hit != null && hit.transform.IsChildOf(root.transform) ? root : null;
            }
            finally { Hits.Clear(); }
        }

        [HarmonyPatch(typeof(StoreUIManager), nameof(StoreUIManager.CheckRaycast))]
        private static class NativeHover
        {
            private static void Postfix(StoreUIManager __instance)
            {
                var root = HitEditor();
                if (root == null) return;
                // The vanilla raised-window check ignores paper widgets and can report
                // a native hit underneath. Use the topmost hit for this editor only.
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
                // skipping the editor's Unity buttons. Never double-click a hidden item.
                if (HitEditor() != null) ___rayCastResult = null;
            }
        }
    }
}
