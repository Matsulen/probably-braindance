using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Localization.Settings;

namespace BraindanceExpansion
{
    // Copy passive presentation from the live stock prefab, never its singleton,
    // MonoBehaviours, UnityEvents, scan state or third-party interactive extensions.
    internal static class ReaderPanel
    {
        private static GameObject? opened;
        private static TextMeshProUGUI? titleText, resultText;
        private static Action<string[]>? updateDetails;
        private static Button? disputeButton, matchButton;
        private static Action? currentDispute, currentMatch;
        private static Color originalResultColor;
        private static FontStyles originalResultStyle;

        internal static void Close()
        {
            var old = opened;
            opened = null;
            titleText = resultText = null;
            updateDetails = null;
            disputeButton = matchButton = null;
            currentDispute = currentMatch = null;
            if (old == null) return;
            old.SetActive(false);
            UnityEngine.Object.Destroy(old);
        }

        internal static bool Show(string title, string actual, bool rentalDetected, string[] details, string confrontText, Action? confront,
            string matchText, Action? match)
        {
            if (opened != null && opened.activeInHierarchy && titleText != null && resultText != null && updateDetails != null)
            {
                titleText.text = title;
                SetResult(actual, rentalDetected);
                updateDetails(details);
                if (disputeButton != null && disputeButton.GetComponentInChildren<TextMeshProUGUI>(true) is { } caption)
                    caption.text = confrontText;
                if (matchButton != null && matchButton.GetComponentInChildren<TextMeshProUGUI>(true) is { } matchCaption)
                    matchCaption.text = matchText;
                SetDispute(confront);
                SetMatch(match);
                PaperPanelFocusStamp.BumpPanel(opened);
                return true;
            }
            var scanner = ChemScannerUIManager.Instance;
            if (scanner == null || scanner.panel == null || !(scanner.panel.transform is RectTransform source) ||
                scanner.productNameTMP == null || scanner.testedTMP == null || scanner.contaminantTMP == null)
                return false;
            Close();
            var panel = new GameObject("BraindanceContentReader", typeof(RectTransform));
            panel.SetActive(false);
            try
            {
                var rect = (RectTransform)panel.transform;
                CopyRect(source, rect, source.parent);
                if (LetterboxManager.DockRoot != null && source.parent == LetterboxManager.DockRoot &&
                    StoreUIManager.Instance?.paperUICanvasObject?.transform is RectTransform home)
                {
                    var sourceDrag = source.GetComponent<UIDragHandler>();
                    float ratio = sourceDrag != null && sourceDrag.DockScaleRatio > 0f ? sourceDrag.DockScaleRatio : 1f;
                    // Enter through the native paper home so the new reader has its own
                    // docking record and remains a valid Escape target independently.
                    rect.SetParent(home, false);
                    rect.localScale = new Vector3(source.localScale.x / ratio, source.localScale.y / ratio, source.localScale.z);
                    rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
                    rect.anchoredPosition = Vector2.zero;
                }
                // Reuse native alignment, fonts, materials, colors, outlines and panel proportions.
                var imageMap = new Dictionary<RectTransform, RectTransform> { [source] = rect };
                var passiveImages = new List<Image>();
                Image? shell = null;
                float shellArea = 0;
                RectTransform Place(RectTransform from)
                {
                    if (imageMap.TryGetValue(from, out var found)) return found;
                    var parent = Place((RectTransform)from.parent);
                    var child = (RectTransform)new GameObject(from.name, typeof(RectTransform)).transform;
                    CopyRect(from, child, parent);
                    return imageMap[from] = child;
                }
                bool IsUnder(Transform tr, Component? target) =>
                    target != null && (tr == target.transform || tr.IsChildOf(target.transform));
                bool IsEffect(Transform tr) => IsUnder(tr, scanner.euphoriaEffect) || IsUnder(tr, scanner.toxicityEffect) ||
                    IsUnder(tr, scanner.synaprestEffect) || IsUnder(tr, scanner.birthControlEffect);
                bool IsButtonChild(Transform child)
                {
                    for (var at = child; at != null; at = at.parent)
                    {
                        if (at.GetComponent<Button>() != null) return true;
                        if (at == source) break;
                    }
                    return false;
                }
                foreach (var visual in scanner.panel.GetComponentsInChildren<Image>(true))
                {
                    if (IsButtonChild(visual.transform) || IsEffect(visual.transform) ||
                        visual.GetComponentInParent<TMP_Text>(true) != null) continue;
                    var target = CopyImage(visual, Place(visual.rectTransform), visual.raycastTarget);
                    passiveImages.Add(target);
                    if (visual.sprite == null) continue;
                    float area = visual.rectTransform.rect.width * visual.rectTransform.rect.height;
                    if (area > shellArea) { shellArea = area; shell = target; }
                }
                PaperAssets.TryResolve(ExpansionMod.Id + ":bd-content-reader-gui", ExpansionMod.Id, out var art);
                if (art != null && art.rect.width == 211 && art.rect.height == 357 &&
                    art.texture is Texture2D owned && owned.width == 211 && owned.height == 357)
                    owned.filterMode = FilterMode.Point;
                if (shell != null && art != null)
                {
                    foreach (var image in passiveImages) if (image != shell) image.enabled = false;
                    shell.sprite = art;
                    shell.type = Image.Type.Simple;
                    shell.preserveAspect = false;
                    shell.raycastTarget = true;
                }
                // Use the uploaded shell coordinates for alignment, and copy the native fonts/colors.
                var face = shell == null ? rect : shell.rectTransform;
                titleText = AddText(scanner.productNameTMP, Region(face, "Disc title", 36, 59, 175, 84), title, TextAlignmentOptions.Center, true);
                resultText = AddText(scanner.testedTMP, Region(face, "Installed rental chip", 36, 87, 175, 131), actual, TextAlignmentOptions.Center, true);
                originalResultColor = resultText.color;
                originalResultStyle = resultText.fontStyle;
                SetResult(actual, rentalDetected);
                updateDetails = AddDetails(scanner.contaminantTMP, face);
                Button? nativeClose = null;
                foreach (var candidate in scanner.panel.GetComponentsInChildren<Button>(true))
                {
                    if (candidate == scanner.confrontButton || candidate == scanner.matchButton) continue;
                    if (IsCloseButton(candidate))
                    { nativeClose = candidate; break; }
                }
                if (nativeClose != null)
                    AddButton(nativeClose, Place((RectTransform)nativeClose.transform), Close, null);
                else if (CustomUIManager.Instance?.closeButtonPrefab is GameObject closePrefab)
                {
                    var buttonObject = UnityEngine.Object.Instantiate(closePrefab, rect, false);
                    var closeRect = (RectTransform)buttonObject.transform;
                    closeRect.anchorMin = closeRect.anchorMax = new Vector2(1, 1);
                    closeRect.pivot = new Vector2(1, 1);
                    closeRect.anchoredPosition = new Vector2(-18, -9);
                    var close = buttonObject.GetComponent<Button>();
                    if (close == null) { UnityEngine.Object.Destroy(panel); return false; }
                    close.onClick = new Button.ButtonClickedEvent();
                    close.onClick.AddListener(Close);
                }
                else { UnityEngine.Object.Destroy(panel); return false; }
                if (scanner.confrontButton != null)
                    disputeButton = AddButton(scanner.confrontButton, Place((RectTransform)scanner.confrontButton.transform),
                        () => { var action = currentDispute; if (action == null) return; Close(); action(); }, confrontText);
                SetDispute(confront);
                if (scanner.matchButton != null)
                    matchButton = AddButton(scanner.matchButton, Place((RectTransform)scanner.matchButton.transform),
                        () => currentMatch?.Invoke(), matchText);
                SetMatch(match);
                // Native drag logic snaps the window to the letterbox pixel grid, manages
                // docking/undocking and receives pointer events from the shell Image.
                var nativeDrag = source.GetComponentInChildren<UIDragHandler>(true);
                ReaderPointerShield.Attach(panel);
                ModWindowFocus.Register(panel);
                var drag = panel.AddComponent<UIDragHandler>();
                drag.id = "braindance_expansion.content_reader";
                drag.ignoreClamp = nativeDrag != null && nativeDrag.ignoreClamp;
                drag.ignoreTransparent = false; // Mod textures need not keep CPU-readable pixels.
                drag.moveFrontObjects = new List<GameObject>();
                opened = panel;
                panel.transform.SetAsLastSibling();
                panel.SetActive(true);
                updateDetails(details);
                PaperPanelFocusStamp.BumpPanel(panel);
                return true;
            }
            catch
            {
                if (ReferenceEquals(opened, panel)) opened = null;
                UnityEngine.Object.Destroy(panel);
                return false;
            }
        }

        // Rectangles are normalized to the 211×357 shell, so localization and window scales agree.
        private static RectTransform Region(RectTransform parent, string name, int left, int top, int right, int bottom)
        {
            var child = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            child.SetParent(parent, false);
            child.anchorMin = new Vector2(left / 211f, 1 - bottom / 357f);
            child.anchorMax = new Vector2(right / 211f, 1 - top / 357f);
            child.offsetMin = child.offsetMax = Vector2.zero;
            return child;
        }

        private static void SetResult(string text, bool rentalDetected)
        {
            if (resultText == null) return;
            resultText.text = text;
            resultText.color = rentalDetected ? (Color)RentalCategory.LabelColor : originalResultColor;
            resultText.fontStyle = rentalDetected ? originalResultStyle | FontStyles.Bold : originalResultStyle;
        }

        private static void SetMatch(Action? action)
        {
            currentMatch = action;
            if (matchButton != null) matchButton.gameObject.SetActive(action != null);
        }

        private static void SetDispute(Action? action)
        {
            currentDispute = action;
            if (disputeButton != null) disputeButton.gameObject.SetActive(action != null);
        }

        private static Action<string[]> AddDetails(TextMeshProUGUI template, RectTransform parent)
        {
            var viewport = Region(parent, "Detected tags and edits", 36, 135, 174, 249);
            var scroll = viewport.gameObject.AddComponent<ReaderWheelScroll>();
            var hit = viewport.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            hit.canvasRenderer.cullTransparentMesh = false;
            hit.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.inertia = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 24;
            var body = (RectTransform)new GameObject("Detail list", typeof(RectTransform)).transform;
            body.SetParent(viewport, false);
            body.anchorMin = new Vector2(0, 1);
            body.anchorMax = Vector2.one;
            body.pivot = new Vector2(.5f, 1);
            body.anchoredPosition = Vector2.zero;
            // Stretch to the actual viewport before TMP measures the first report.
            body.sizeDelta = Vector2.zero;
            var tmp = AddText(template, body, "", TextAlignmentOptions.Top, false);
            tmp.richText = true;
            tmp.enableWordWrapping = true;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.margin = new Vector4(4, 3, 4, 3);
            scroll.content = body;
            return details =>
            {
                tmp.text = details.Length == 0 ? ExpansionMod.L("reader_no_details") : string.Join("\n", details);
                Canvas.ForceUpdateCanvases();
                float width = Mathf.Max(1f, viewport.rect.width - tmp.margin.x - tmp.margin.z);
                float height = tmp.GetPreferredValues(tmp.text, width, Mathf.Infinity).y;
                body.sizeDelta = new Vector2(0, Mathf.Max(viewport.rect.height, Mathf.Ceil(height) + 8f));
                scroll.StopMovement();
                scroll.verticalNormalizedPosition = 1;
            };
        }

        private static bool IsCloseButton(Button candidate)
        {
            for (int i = 0; i < candidate.onClick.GetPersistentEventCount(); i++)
                if (candidate.onClick.GetPersistentTarget(i) is ChemScannerUIManager &&
                    candidate.onClick.GetPersistentMethodName(i) == nameof(ChemScannerUIManager.Close)) return true;
            return candidate.name.IndexOf("close", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void CopyRect(RectTransform from, RectTransform to, Transform parent)
        {
            to.SetParent(parent, false);
            to.anchorMin = from.anchorMin;
            to.anchorMax = from.anchorMax;
            to.pivot = from.pivot;
            to.sizeDelta = from.sizeDelta;
            to.anchoredPosition3D = from.anchoredPosition3D;
            to.localScale = from.localScale;
            to.localRotation = from.localRotation;
        }

        private static Image CopyImage(Image from, RectTransform to, bool raycast)
        {
            var image = to.gameObject.AddComponent<Image>();
            image.sprite = from.sprite;
            image.pixelsPerUnitMultiplier = from.pixelsPerUnitMultiplier;
            image.fillCenter = from.fillCenter;
            image.type = from.type;
            image.color = from.color;
            image.material = from.material;
            image.preserveAspect = from.preserveAspect;
            image.raycastTarget = raycast;
            return image;
        }

        private static TextMeshProUGUI AddText(TextMeshProUGUI from, RectTransform to, string text, TextAlignmentOptions? alignment = null, bool? fit = null)
        {
            if (to.GetComponent<Graphic>() != null)
            {
                var child = (RectTransform)new GameObject("Text", typeof(RectTransform)).transform;
                child.SetParent(to, false);
                child.anchorMin = Vector2.zero;
                child.anchorMax = Vector2.one;
                child.offsetMin = child.offsetMax = Vector2.zero;
                to = child;
            }
            var tmp = to.gameObject.AddComponent<TextMeshProUGUI>();
            tmp.font = from.font;
            tmp.fontSharedMaterial = from.fontSharedMaterial;
            tmp.fontStyle = from.fontStyle;
            tmp.fontSize = from.fontSize;
            tmp.enableAutoSizing = fit ?? from.enableAutoSizing;
            tmp.fontSizeMin = from.fontSizeMin;
            tmp.fontSizeMax = from.fontSizeMax;
            tmp.color = from.color;
            tmp.alignment = alignment ?? from.alignment;
            tmp.margin = from.margin;
            tmp.richText = from.richText;
            tmp.enableWordWrapping = from.enableWordWrapping;
            tmp.raycastTarget = false;
            var localizer = from.GetComponent<TMPLocalizer>();
            var role = localizer != null ? localizer.fontRole :
                from.font != null && from.font.name.Contains("Tektur") ?
                    FontLoader.FontRole.Tektur_Bold : FontLoader.FontRole.Noto_Sans;
            // Match the stock locale-aware font path without adding a LocalizeStringEvent
            // that could overwrite the dynamically rendered scan result.
            var font = FontLoader.Instance?.GetFontByRole(role, LocalizationSettings.SelectedLocale);
            if (font != null && font != from.font) tmp.font = font;
            var fontOnly = to.gameObject.AddComponent<TMPLocalizer>();
            fontOnly.ChangeFontOnly = true;
            fontOnly.fontRole = role;
            tmp.text = text;
            return tmp;
        }

        private static Button AddButton(Button template, RectTransform target, Action click, string? text)
        {
            var map = new Dictionary<Transform, RectTransform> { [template.transform] = target };
            RectTransform PlaceVisual(RectTransform origin)
            {
                if (map.TryGetValue(origin, out var existing)) return existing;
                if (origin.parent == null || !origin.IsChildOf(template.transform)) return target;
                var child = (RectTransform)new GameObject(origin.name, typeof(RectTransform)).transform;
                CopyRect(origin, child, PlaceVisual((RectTransform)origin.parent));
                return map[origin] = child;
            }
            Image? clone = null;
            var normal = template.targetGraphic as Image;
            foreach (var visual in template.GetComponentsInChildren<Image>(true))
            {
                var rect = PlaceVisual(visual.rectTransform);
                var image = rect.GetComponent<Image>() ?? CopyImage(visual, rect, visual == normal);
                if (visual == normal) clone = image;
            }
            if (clone == null && normal != null) clone = CopyImage(normal, target, true);
            var button = target.gameObject.AddComponent<Button>();
            button.targetGraphic = clone;
            button.transition = template.transition == Selectable.Transition.Animation ? Selectable.Transition.ColorTint : template.transition;
            button.colors = template.colors;
            button.spriteState = template.spriteState;
            button.onClick.AddListener(() => click());
            var label = template.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label == null || text == null) return button;
            var caption = AddText(label, PlaceVisual(label.rectTransform), text, fit: true);
            caption.enableWordWrapping = true;
            caption.fontSizeMax = label.fontSize;
            caption.fontSizeMin = Mathf.Min(label.fontSizeMin, label.fontSize * .65f);
            return button;
        }
    }
}
