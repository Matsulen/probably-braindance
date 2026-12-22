using UnityEngine;
using UnityEngine.UI;

namespace BraindanceExpansion
{
    internal static class ReaderPointerShield
    {
        internal static void Attach(GameObject panel)
        {
            // StoreUIManager only counts canvas hits whose ancestry contains StoreUI,
            // including after a UIDragHandler moves the panel to the Letterbox dock.
            var ui = panel.GetComponent<StoreUI>() ?? panel.AddComponent<StoreUI>();
            ui.isPaperUI = true;
            ui.zoomable = false;
            // Disable dispatches CloseUI(identifier); null is a stock no-op.
            ui.identifier = string.Empty;

            // Match PaperUI.Build's root-sized hit surface, even if the chosen shell
            // image sits deeper in the tree. No overlay outside this panel.
            var hit = panel.GetComponent<Image>();
            if (hit == null)
            {
                hit = panel.AddComponent<Image>();
                hit.color = Color.clear;
                hit.canvasRenderer.cullTransparentMesh = false;
            }
            hit.alphaHitTestMinimumThreshold = 0f;
            hit.raycastTarget = true;
        }
    }
}