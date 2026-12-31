using UnityEngine;

namespace BraindanceExpansion
{
    // The native builder keeps a separate Escape list by creation order.
    // Our paper windows instead use the shared focused-window Escape path.
    internal sealed class NativeBuilderWindowFocus : MonoBehaviour
    {
        private CustomUIWindow? window;

        internal static Vector2? ScreenPosition(CustomUIWindow? window)
        {
            if (window?.IsAlive != true) return null;
            var rect = window.Rect;
            var canvas = rect.GetComponentInParent<Canvas>();
            return RectTransformUtility.WorldToScreenPoint(CameraFor(canvas), rect.position);
        }

        internal static void RestorePosition(CustomUIWindow window, Vector2? screen)
        {
            if (!screen.HasValue || !window.IsAlive) return;
            var rect = window.Rect;
            var canvas = rect.GetComponentInParent<Canvas>();
            if (rect.parent is RectTransform parent &&
                RectTransformUtility.ScreenPointToWorldPointInRectangle(parent, screen.Value, CameraFor(canvas), out var point))
                rect.position = point;
        }

        private static Camera? CameraFor(Canvas? canvas) =>
            canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;

        internal static void Attach(CustomUIWindow window)
        {
            var root = window.root;
            ModWindowFocus.Register(root);
            root.AddComponent<NativeBuilderWindowFocus>().window = window;
            PaperPanelFocusStamp.BumpPanel(root);
        }

        private void OnDisable()
        {
            // Native Escape hides the selected root. Close the builder handle to
            // run its normal callback and remove its registry entry. Do not close
            // when only an ancestor is hidden or when native Close already ran.
            var current = window;
            if (gameObject.activeSelf || current == null || !current.IsAlive || current.root != gameObject) return;
            window = null;
            current.Close();
        }
    }
}
