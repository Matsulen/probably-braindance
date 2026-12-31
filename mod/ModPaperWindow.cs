using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BraindanceExpansion
{
    // Our drawn devices were full-canvas wrappers. Give them the actual finite
    // face dimensions so the native drag handler can dock and clamp the window.
    internal sealed class ModPaperWindow : MonoBehaviour
    {
        private RectTransform rect = null!, home = null!;
        private UIDragHandler drag = null!;
        private Vector2 lastSize;
        private Vector2 contentSize;
        private float fitX, fitY;

        internal static void Attach(GameObject root, RectTransform parent, float width, float height,
            float horizontalFit, float verticalFit, string id, float margin = 0f)
        {
            var rect = (RectTransform)root.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = Vector2.zero;
            var window = root.AddComponent<ModPaperWindow>();
            window.rect = rect;
            window.home = parent;
            window.contentSize = rect.sizeDelta + new Vector2(margin, margin);
            window.fitX = horizontalFit;
            window.fitY = verticalFit;
            ReaderPointerShield.Attach(root); // transparent, finite hit surface
            ModWindowFocus.Register(root);
            var drag = root.AddComponent<UIDragHandler>();
            drag.id = ExpansionMod.Id + "." + id;
            drag.ignoreClamp = false;
            drag.ignoreTransparent = false;
            drag.moveFrontObjects = new List<GameObject>();
            window.drag = drag;
            window.Fit();
        }

        private void OnEnable()
        {
            LetterboxManager.LayoutChanged += Fit;
            Fit();
        }
        private void OnDisable() => LetterboxManager.LayoutChanged -= Fit;

        private void Update()
        {
            // Also covers viewport changes outside the game's letterbox path.
            if (home != null && home.rect.size != lastSize) Fit();
        }

        private void Fit()
        {
            if (home == null || drag == null) return;
            var bounds = home.rect.size;
            if (bounds.x <= 0 || bounds.y <= 0) return;
            lastSize = bounds;
            float scale = Mathf.Min(1f, Mathf.Min(bounds.x * fitX / contentSize.x, bounds.y * fitY / contentSize.y));
            float ratio = drag.DockScaleRatio;
            drag.SetHomeScale(scale);
            rect.localScale = new Vector3(scale * ratio, scale * ratio, 1);
            // Native dock reflow applies our new home scale and reclamps only
            // when this window actually uses that dock.
            if (LetterboxManager.DockRoot != null && rect.parent == LetterboxManager.DockRoot)
                UIDragHandler.ReclampDockedPanels();
        }

        internal static void ProtectBody(RectTransform face)
        {
            var hit = face.GetComponent<Graphic>();
            if (hit == null)
            {
                hit = face.gameObject.AddComponent<Image>();
                hit.color = Color.clear;
                hit.canvasRenderer.cullTransparentMesh = false;
            }
            hit.raycastTarget = true;
            face.gameObject.AddComponent<BodyDragBlocker>();
        }

        // Insert before face art/controls. Later child buttons and the shell unlock
        // shade are higher raycast targets, so they never become drag handles.
        internal static void Handle(RectTransform face, int x, int y, int width, int height)
        {
            var handle = (RectTransform)new GameObject("WindowDragHandle", typeof(RectTransform)).transform;
            handle.SetParent(face, false);
            handle.anchorMin = handle.anchorMax = handle.pivot = new Vector2(0, 1);
            handle.anchoredPosition = new Vector2(x, -y);
            handle.sizeDelta = new Vector2(width, height);
            var image = handle.gameObject.AddComponent<Image>();
            image.color = Color.clear;
            image.canvasRenderer.cullTransparentMesh = false;
            image.raycastTarget = true;
            // The whole panel is deliberately inactive during Build. Unity's
            // default parent lookup skips inactive ancestors, leaving every
            // forwarder unbound after activation.
            handle.gameObject.AddComponent<CustomUIDragForwarder>().target = face.GetComponentInParent<UIDragHandler>(true);
            handle.gameObject.AddComponent<HandlePress>();
        }

        // The native forwarder consumes drag, not pointer down/up. Without this
        // edge input could bubble into the rough-cut puzzle's face handler.
        private sealed class HandlePress : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
        {
            public void OnPointerDown(PointerEventData eventData) { }
            public void OnPointerUp(PointerEventData eventData) { }
        }

        // Unity finds the nearest IDragHandler. The face stops the root's drag
        // handler from taking control of buttons; actual nested ScrollRects win.
        private sealed class BodyDragBlocker : MonoBehaviour, IDragHandler
        {
            public void OnDrag(PointerEventData eventData) { }
        }
    }
}
