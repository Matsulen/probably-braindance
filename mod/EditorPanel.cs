using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;
using static BraindanceExpansion.ExpansionMod;

namespace BraindanceExpansion
{
    // Keep a selection local to the open paper window. No inventory moves until Start.
    internal sealed class EditorPanel : MonoBehaviour
    {
        private const int Width = 1408, Height = 882;
        private const int Columns = 3, RowPitch = 107, CardHeight = 96, ListHeight = RowPitch + CardHeight;
        private static readonly Color Ink = new Color32(32, 30, 36, 255), Good = new Color32(156, 219, 115, 255),
            Screen = new Color32(41, 34, 52, 255), Paper = new Color32(238, 233, 205, 255),
            Line = new Color32(83, 88, 92, 255), Panel = new Color32(57, 52, 68, 255),
            Muted = new Color32(168, 174, 165, 255), Aqua = new Color32(130, 216, 197, 255),
            Warning = new Color32(240, 181, 111, 255), Highlight = new Color32(55, 80, 71, 255);
        private static readonly string[] Filters = { "editor_matched", "editor_all", "editor_audio",
            "rough_cutter_visual", "editor_sensory", "reader_group_edits", "editor_function" };

        private static EditorPanel? active;
        private GameItem machine = null!, disc = null!;
        private Tape original = null!;
        private RectTransform face = null!;
        private EditorWaveView waves = null!;
        private ScrollRect list = null!;
        private TMP_InputField search = null!;
        private TextMeshProUGUI count = null!, status = null!, empty = null!, previewTitle = null!;
        private Button start = null!;
        private RawImage only = null!;
        private readonly TextMeshProUGUI[] tabs = new TextMeshProUGUI[Filters.Length];
        private readonly List<Card> cards = new List<Card>();
        private readonly List<Card> selection = new List<Card>(3);
        private EditorChipCatalog catalog = null!;
        private GameItem[]? assigned;
        private int filter = 1;
        private string? selectedFault;
        private bool onlyAvailable = true, submitting, closing;
        private int Limit => EditorJob.SelectionLimit(AdvancedComputeModule.Count(machine));

        private sealed class Card
        {
            internal EditKind Edit;
            internal int Lane;
            internal TextMeshProUGUI? OrdinaryCount, ProgramCount;
            internal bool Matched;
            internal string Terms = "";
            internal Image Border = null!, Face = null!;
            internal RawImage Check = null!;
            internal Button Button = null!;
        }

        internal static void Open(GameItem machine)
        {
            var canvas = StoreUIManager.Instance?.paperUICanvasObject;
            if (canvas == null || !canvas.activeInHierarchy || !OvernightEditor.CanOpen(machine) ||
                !(OvernightEditor.Input(machine) is GameItem disc) || !(ReadTape(disc) is Tape original)) return;
            Close();
            var root = new GameObject("Braindance.Editor", typeof(RectTransform));
            root.SetActive(false);
            try
            {
                var frame = (RectTransform)root.transform;
                frame.SetParent(canvas.transform, false);
                frame.anchorMin = Vector2.zero;
                frame.anchorMax = Vector2.one;
                frame.offsetMin = frame.offsetMax = Vector2.zero;
                ReaderPointerShield.Attach(root);
                // Only the editor face is interactive; the surrounding paper canvas is not a modal shield.
                root.GetComponent<Image>().raycastTarget = false;
                var panel = root.AddComponent<EditorPanel>();
                active = panel;
                panel.machine = machine;
                panel.disc = disc;
                panel.original = original;
                panel.Build();
                root.SetActive(true);
                panel.BuildTitle();
                PaperPanelFocusStamp.BumpPanel(root);
            }
            catch (Exception e)
            {
                if (active != null) Close(); else Destroy(root);
                Debug.LogWarning("[Braindance Expansion] Editor panel: " + e.Message);
            }
        }

        internal static void Close()
        {
            if (active != null) active.DisposePanel();
        }

        // Native Escape hides this direct paper child. An ancestor being temporarily
        // hidden does not mean the player closed this editor.
        private void OnDisable() { if (!gameObject.activeSelf) DisposePanel(); }
        private void OnDestroy()
        {
            if (ReferenceEquals(active, this)) active = null;
            waves?.Dispose();
            waves = null!;
        }

        internal static GameObject? InputRoot => active != null && !active.closing && active.gameObject.activeInHierarchy
            ? active.gameObject : null;
        private void DisposePanel()
        {
            if (closing) return;
            closing = true;
            if (ReferenceEquals(active, this)) active = null;
            // Release the input shield first. TMP deactivates the search field on disable.
            if (gameObject.activeSelf) gameObject.SetActive(false);
            var events = EventSystem.current;
            if (events != null)
            {
                // The selected object can outlive its native GameObject. Use Unity's null check.
                var focused = events.currentSelectedGameObject;
                if (focused != null && focused.transform.IsChildOf(transform))
                    events.SetSelectedGameObject(null);
            }
            waves?.Dispose();
            waves = null!;
            Destroy(gameObject);
        }

        private void Update() => waves.Tick();
        private void OnRectTransformDimensionsChange() { if (face != null && !closing) Fit(); }

        private void Fit()
        {
            var bounds = ((RectTransform)transform).rect;
            float scale = Mathf.Min(1f, .94f * Mathf.Min(bounds.width / Width, bounds.height / Height));
            if (scale > 0) face.localScale = new Vector3(scale, scale, 1);
        }

        internal static RectTransform Region(Transform parent, string name, int x, int y, int w, int h)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(w, h);
            return rect;
        }

        internal static TextMeshProUGUI Label(Transform parent, string name, string text, int x, int y, int w, int h,
            int size, Color color, bool left = false, bool bold = false)
        {
            var label = Region(parent, name, x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
            var font = FontLoader.Instance?.GetFontByRole(FontLoader.FontRole.Noto_Sans, LocalizationSettings.SelectedLocale);
            if (font != null) label.font = font;
            label.fontSize = label.fontSizeMax = size;
            label.fontSizeMin = 12;
            label.enableAutoSizing = true;
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.alignment = left ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Midline;
            label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            label.color = color;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        internal static Image Box(Transform parent, string name, int x, int y, int w, int h, Color color)
        {
            var image = Region(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        internal static void Sprite(Transform parent, string key, int x, int y, int w, int h)
        {
            var sprite = CustomUIManager.Instance?.GetModSprite(ExpansionMod.Id, key, true);
            if (sprite == null) return;
            var image = Box(parent, key, x, y, w, h, Color.white);
            image.sprite = sprite;
            image.preserveAspect = true;
            image.rectTransform.pivot = new Vector2(.5f, .5f);
            image.rectTransform.anchoredPosition = new Vector2(x + w / 2f, -y - h / 2f);
        }

        private void Icon(Transform parent, int lane, int x, int y)
        {
            var image = Region(parent, "Channel", x, y, 22, 22).gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.texture = waves.Icon(lane);
        }

        internal static Button Bind(Image hit, Graphic target, Action click)
        {
            hit.raycastTarget = true;
            var button = hit.gameObject.AddComponent<Button>();
            button.targetGraphic = target;
            var colors = button.colors;
            colors.highlightedColor = new Color32(255, 243, 195, 255);
            colors.pressedColor = new Color32(170, 170, 170, 255);
            colors.disabledColor = new Color32(140, 140, 140, 255);
            colors.selectedColor = Color.white;
            button.colors = colors;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() =>
            {
                if (AudioManager.Exists) AudioManager.Instance.Play("interface_click");
                click();
            });
            return button;
        }

        private static Sprite Skin(string key)
        {
            var sprite = CustomUIManager.Instance?.GetModSprite(ExpansionMod.Id, key, true)
                ?? throw new InvalidOperationException("Missing machine panel sprite: " + key);
            sprite.texture.filterMode = FilterMode.Point;
            return sprite;
        }

        private void BuildHousing()
        {
            // Keep the printer's corners at 2x. Stretch only a plain column and row,
            // skipping its printed divider, grid and inventory slots.
            var sprite = Skin("bd-shell-ui-face");
            var atlas = sprite.rect;
            var texture = sprite.texture;
            const int left = 72, right = 146, top = 50, bottom = 26;
            Row(0, top, 0, top * 2);
            Row(top, 1, top * 2, Height - (top + bottom) * 2);
            Row(280 - bottom, bottom, Height - bottom * 2, bottom * 2);

            void Row(int sy, int sh, int y, int h)
            {
                Slice(0, left, 0, left * 2);
                Slice(left, 1, left * 2, Width - (left + right) * 2);
                Slice(480 - right, right, Width - right * 2, right * 2);

                void Slice(int sx, int sw, int x, int w)
                {
                    var image = Region(face, "Housing", x, y, w, h).gameObject.AddComponent<RawImage>();
                    image.texture = texture;
                    image.raycastTarget = false;
                    image.uvRect = new Rect((atlas.x + sx) / texture.width, (atlas.yMax - sy - sh) / texture.height,
                        (float)sw / texture.width, (float)sh / texture.height);
                }
            }
        }

        private static Button Key(Transform parent, string name, string skin, int x, int y, int w, int h,
            string label, string caption, Color color, Action press)
        {
            var key = Box(parent, name, x, y, w, h, Color.white);
            key.sprite = Skin(skin);
            key.preserveAspect = true;
            Label(key.transform, label, caption, 6, 0, w - 12, h - 4, 20, color, false, true);
            return Bind(key, key, press);
        }

        private static Image FilterSurface(Image edge, int w)
        {
            Box(edge.transform, "Bevel", 2, 2, w - 4, 36, Ink);
            var fill = Box(edge.transform, "Fill", 4, 2, w - 8, 32, Panel);
            Box(edge.transform, "Highlight", 8, 2, w - 16, 2, Muted);
            return fill;
        }

        private RawImage Check(Transform parent, int x, int y)
        {
            var box = Box(parent, "Check", x, y, 22, 22, Line);
            Box(box.transform, "Inset", 2, 2, 18, 18, Ink);
            var mark = Region(box.transform, "Mark", 0, 0, 22, 22).gameObject.AddComponent<RawImage>();
            mark.texture = waves.Check;
            mark.raycastTarget = false;
            return mark;
        }

        private void BuildTitle()
        {
            // TMP reports a smaller preferred width while the panel is inactive.
            var titleLabel = Label(face, "Title", L("editor"), 140, 12, 465, 56, 28, Ink, true, true);
            int idX = 204 + Mathf.Min(465, Mathf.CeilToInt(titleLabel.preferredWidth));
            Label(face, "Device", "BD / EDITOR", idX, 12, 146, 56, 17, Line, true, true);
        }

        private void Build()
        {
            face = Region(transform, "Editor", 0, 0, Width, Height);
            face.anchorMin = face.anchorMax = face.pivot = new Vector2(.5f, .5f);
            face.anchoredPosition = Vector2.zero;
            // Native StoreUI is on the root; the face supplies the actual entry in raycast results.
            // A clear, raycastable image catches blank portions without blocking adjacent window controls.
            var hit = face.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            hit.canvasRenderer.cullTransparentMesh = false;
            hit.raycastTarget = true;
            Fit();
            BuildHousing();
            Sprite(face, SpriteKeys.Editor(true), 66, 18, 52, 42);
            var lights = Region(face, "Capacity", Width - 174, 30, 42, 12);
            int capacity = Limit;
            for (int i = 0; i < capacity; i++) Box(lights, "Slot", i * 16, 0, 10, 12, Good);
            Key(face, "Close", "bd-shell-ui-key-close", Width - 90, 14, 48, 48, "X", "×", Paper, DisposePanel);

            Box(face, "Disc", 45, 98, 478, 76, Line);
            Box(face, "Disc background", 47, 100, 474, 72, Ink);
            string native = ShellArt.NativeKey(disc, original, false, false);
            Sprite(face, ShellArt.Resolve(ShellArt.Read(disc), false, false, native, native), 69, 112, 96, 48);
            string title = ConfirmedThemeCatalog.Find(original.Content.PrimaryTheme) is PrimaryDefinition theme
                ? L("primary_theme_" + theme.Id) : disc.GetDisplayName();
            Label(face, "Theme", title, 187, 103, 322, 38, 25, Paper, true, true);
            Label(face, "Type", L(original.Content.IsBlack ? "finished_black" : "finished"), 187, 141, 322, 22, 17, Muted, true);
            status = Label(face, "Issue", "", 539, 102, 817, 68, 20, Warning, true);
            Label(face, "Original", L("editor_original"), 231, 177, 534, 36, 20, Muted, true, true);
            previewTitle = Label(face, "Preview", "", 818, 175, 539, 40, 20, Aqua, true, true);
            previewTitle.enableWordWrapping = true;
            waves = new EditorWaveView(Region(face, "Signal", 45, 216, 1312, 252), original,
                lane => SelectFilter(lane + 2), id => SelectFilter(0, id));
            BuildFilters();
            BuildList();
            Box(face, "Divider", 45, 758, 1312, 2, Line);
            count = Label(face, "Selected", "", 46, 772, 1046, 56, 24, Paper, bold: true);
            count.alignment = TextAlignmentOptions.MidlineRight;
            start = Key(face, "Start", "bd-shell-ui-key-start", 1120, 772, 236, 56, "Action", L("editor_start"), Ink, Submit);
            RefreshInventory();
        }

        private void BuildFilters()
        {
            int[] widths = { 112, 82, 102, 102, 134, 144, 108 };
            int x = 45;
            for (int i = 0; i < tabs.Length; i++)
            {
                int index = i, w = widths[i];
                var edge = Box(face, "Tab", x, 486, w, 40, Line);
                var fill = FilterSurface(edge, w);
                bool icon = i >= 2 && i <= 4;
                if (icon) Icon(edge.transform, i - 2, 8, 7);
                tabs[i] = Label(edge.transform, "Label", i == 0 ? "" : L(Filters[i]),
                    icon ? 34 : 6, 0, w - (icon ? 40 : 12), 35, 18, Paper);
                Bind(edge, fill, () => SelectFilter(index));
                x += w + 10;
            }

            const int right = 1178;
            var field = Box(face, "Search", x, 485, right - x, 42, Line);
            field.raycastTarget = true;
            Box(field.transform, "Inset", 2, 2, right - x - 4, 38, Ink);
            var area = Region(field.transform, "Viewport", 12, 3, right - x - 24, 36);
            area.gameObject.AddComponent<RectMask2D>();
            var placeholder = Label(area, "Placeholder", L("editor_search"), 0, 0, right - x - 24, 36, 18, Muted, true);
            var text = Label(area, "Query", "", 0, 0, right - x - 24, 36, 18, Paper, true);
            text.enableAutoSizing = false;
            text.richText = false;
            text.overflowMode = TextOverflowModes.Overflow;
            search = field.gameObject.AddComponent<TMP_InputField>();
            search.textViewport = area;
            search.textComponent = text;
            search.placeholder = placeholder;
            search.targetGraphic = field;
            search.lineType = TMP_InputField.LineType.SingleLine;
            search.characterLimit = 64;
            search.customCaretColor = true;
            search.caretColor = Aqua;
            search.onValueChanged.AddListener(_ => Filter());

            var toggle = Box(face, "Available", 1190, 486, 167, 40, Line);
            var background = FilterSurface(toggle, 167);
            only = Check(toggle.transform, 11, 7);
            Label(toggle.transform, "Label", L("editor_available"), 40, 0, 119, 35, 18, Paper);
            Bind(toggle, background, () => { onlyAvailable = !onlyAvailable; Filter(); });
        }

        private void BuildList()
        {
            var viewport = Box(face, "Chips", 45, 541, 1312, ListHeight, Screen);
            viewport.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            list = viewport.gameObject.AddComponent<ScrollRect>();
            list.viewport = viewport.rectTransform;
            list.content = Region(viewport.transform, "Cards", 0, 0, 1312, ListHeight);
            list.horizontal = false;
            list.inertia = false;
            list.movementType = ScrollRect.MovementType.Clamped;
            list.scrollSensitivity = RowPitch;
            var track = Box(face, "Scroll", 1366, 541, 10, ListHeight, Ink);
            track.raycastTarget = true;
            var handle = Box(track.transform, "Handle", 0, 0, 0, 0, Muted);
            handle.raycastTarget = true;
            handle.rectTransform.pivot = new Vector2(.5f, .5f);
            var scrollBar = track.gameObject.AddComponent<Scrollbar>();
            scrollBar.direction = Scrollbar.Direction.BottomToTop;
            scrollBar.handleRect = handle.rectTransform;
            scrollBar.targetGraphic = handle;
            list.verticalScrollbar = scrollBar;
            empty = Label(viewport.transform, "Empty", L("editor_empty"), 4, 80, 1304, 44, 20, Muted);
        }

        private Card CreateCard(EditorStockProduct product)
        {
            var edit = product.Edit;
            var sources = catalog[edit];
            bool known = sources.Ordinary > 0 || sources.Programs > 0;
            int lane = EditorWaveView.Channel(edit);
            var repairs = FaultCatalog.RepairedBy(edit);
            var edge = Box(list.content, known ? product.Id : "Unknown", 0, 0, 422, CardHeight, Line);
            var surface = Box(edge.transform, "Fill", 2, 2, 418, CardHeight - 4, Panel);
            var card = new Card
            {
                Edit = edit, Lane = lane, Border = edge, Face = surface,
                Check = Check(edge.transform, 387, 60)
            };
            if (!known)
            {
                // Unknown entries never receive the real sprite, localized name or search terms.
                for (int i = 0; i < 3; i++)
                    Box(edge.transform, "Pins", 17, 28 + 17 * i, 62, 6, Ink);
                Box(edge.transform, "Silhouette", 24, 22, 48, 52, Ink);
                Label(edge.transform, "Question", "?", 24, 21, 48, 52, 30, Muted, false, true);
                Label(edge.transform, "Effect", "???", 97, 0, 260, CardHeight, 22, Muted, true, true);
            }
            else
            {
                string name = L(edit == EditKind.RemoveRental ? "editor_remove" : product.TraitLabel);
                string summary = repairs.Count > 0
                    ? string.Join(L("tape_list_sep"), repairs.Select(id => "[" + L("content_" + id) + "]"))
                    : Summary(edit);
                card.Matched = repairs.Any(original.Content.Faults.Contains);
                if (card.Matched) Box(edge.transform, "Match", 2, 2, 5, CardHeight - 4, Warning);
                card.Terms = name + " " + L(product.Label) + " " + summary;
                Sprite(edge.transform, SpriteKeys.EditChip(edit, true), 16, 16, 64, 64);
                Label(edge.transform, "Effect", name, 97, 8, 260, 39, 22, Paper, true, true)
                    .enableWordWrapping = edit == EditKind.TrackedRental;
                if (sources.Ordinary > 0)
                    card.OrdinaryCount = Label(edge.transform, "Count", "×" + sources.Ordinary,
                        358, sources.Programs > 0 ? 3 : 8, 59, 22, 17, Muted);
                if (sources.Programs > 0)
                {
                    card.Terms += " " + L("program_chip_name");
                    int top = sources.Ordinary > 0 ? 24 : 7;
                    Sprite(edge.transform, ProgrammableEditChip.Sprite, 364, top, 48, 16);
                    card.ProgramCount = Label(edge.transform, "ProgramCount", "×" + sources.Programs,
                        374, top + 15, 43, 19, 16, Muted);
                }
                // Premium editing is in the editing filter but repairs a defect on the visual track.
                int icon = edit == EditKind.PremiumEdit ? 1 : lane;
                if (icon < 3) Icon(edge.transform, icon, 97, 50);
                var detail = Label(edge.transform, "Detail", summary, icon < 3 ? 128 : 97, 44,
                    icon < 3 ? 245 : 276, 42, 17, icon < 3 ? (Color)EditorWaveView.Color(icon) : Muted, true);
                detail.enableWordWrapping = true;
            }
            card.Button = Bind(edge, surface, () => Toggle(card));
            return card;
        }

        private string Summary(EditKind edit)
        {
            if (ExpandedTraits.RequiredExtra(edit) is string source) return "[" + L("content_" + source) + "]";
            switch (edit)
            {
                case EditKind.HiddenAdvertising: return L("editor_hidden_hint");
                case EditKind.ExplicitAdvertising: return L("editor_ad_hint");
                case EditKind.Rental: return L("editor_rent_hint");
                case EditKind.TrackedRental: return L("editor_tracked_hint");
                case EditKind.RemoveRental: return L("editor_remove_hint");
                case EditKind.Mosaic:
                    if (original.Content.IsMosaicked) return L("tape_edit_mosaic");
                    return L(original.Content.IsEffectivelyContraband ? "editor_mosaic_hint" : "editor_mask_hint");
                default: return "";
            }
        }

        private void RefreshInventory()
        {
            foreach (var card in cards)
            {
                card.Border.gameObject.SetActive(false);
                Destroy(card.Border.gameObject);
            }
            cards.Clear();
            selection.Clear();
            var plan = OvernightEditor.PendingPlan(machine);
            var owned = EmporiumEntry.Instance.GetAllOwnedItems(false, true).Concat(HiddenStashHelper.GetParkedItems());
            catalog = new EditorChipCatalog(EditorChipInventory.Available(machine), owned, plan);
            foreach (var product in EditorCommerceRules.RegisteredChips)
                if (product.Edit != EditKind.RoughCut) cards.Add(CreateCard(product));
            cards.Sort((a, b) =>
            {
                int order = b.Matched.CompareTo(a.Matched);
                if (order == 0) order = (FaultCatalog.RepairedBy(b.Edit).Count > 0)
                    .CompareTo(FaultCatalog.RepairedBy(a.Edit).Count > 0);
                if (order == 0) order = a.Lane.CompareTo(b.Lane);
                return order != 0 ? order : a.Edit.CompareTo(b.Edit);
            });
            if (plan != null)
                for (int i = 0; i < plan.Count; i++)
                {
                    var card = cards.Find(c => c.Edit == plan.EditAt(i) &&
                        catalog[c.Edit].Candidates.Any(chip => chip.uniqueId == plan.ChipAt(i)));
                    if (card != null) selection.Add(card);
                }
            Refresh();
        }

        private bool Valid()
        {
            if (submitting || closing) return false;
            if (OvernightEditor.CanOpen(machine) && ReferenceEquals(OvernightEditor.Input(machine), disc) &&
                ReferenceEquals(ReadTape(disc), original)) return true;
            DisposePanel();
            return false;
        }

        private void Toggle(Card card)
        {
            if (!Valid()) return;
            if (!selection.Remove(card))
            {
                if (!card.Button.interactable) return;
                if (Limit == 1) selection.Clear();
                if (selection.Count >= Limit) { status.text = L("editor_limit", Limit); return; }
                selection.Add(card);
            }
            Refresh();
        }

        private void Refresh()
        {
            var operations = selection.Select(c => c.Edit).ToArray();
            var preview = operations.Length == 0 ? original : EditorJob.Preview(original, operations);
            if (preview == null)
            {
                selection.Clear();
                operations = Array.Empty<EditKind>();
                preview = original;
            }
            previewTitle.enabled = operations.Length != 0;
            string shared = EditorPreviewChanges.Text(original.Content, preview.Content, 3, key => L(key));
            previewTitle.text = L("editor_preview") + (shared.Length == 0 ? "" : "   " + shared);
            waves.Preview(original.Content, preview.Content, operations);
            int limit = Limit;
            assigned = catalog.Resolve(operations, chips => EditorChipInventory.CanFit(machine, chips));
            foreach (var card in cards)
            {
                int index = selection.IndexOf(card);
                bool chosen = index >= 0;
                card.Border.color = chosen ? Aqua : card.Matched ? Warning : Line;
                card.Face.color = chosen ? Highlight : Panel;
                card.Check.enabled = chosen;
                if (card.OrdinaryCount != null)
                    card.OrdinaryCount.color = chosen && assigned != null && !ProgrammableEditChip.IsChip(assigned[index]) ? Good : Muted;
                if (card.ProgramCount != null)
                    card.ProgramCount.color = chosen && assigned != null && ProgrammableEditChip.IsChip(assigned[index]) ? Good : Muted;
                card.Button.interactable = chosen || catalog[card.Edit].Candidates.Count > 0 &&
                    Tape.GetEditStatus(limit == 1 ? original : preview, card.Edit) == EditStatus.Ready &&
                    (limit == 1 || selection.Count == limit || catalog.Resolve(operations.Append(card.Edit).ToArray()) != null);
            }
            bool planned = OvernightEditor.PendingPlan(machine) != null;
            bool cancel = planned && selection.Count == 0;
            var issue = cancel ? null : assigned == null
                ? L("editor_slots") : OvernightEditor.StartIssue(machine);
            status.text = issue ?? "";
            count.text = L("editor_selected", selection.Count, limit) + "     " +
                L("shell_work_cost", PreviewWorkload(original, operations));
            start.GetComponentInChildren<TextMeshProUGUI>(true).text =
                L(cancel ? "editor_cancel_plan" : planned ? "editor_update_plan" : "editor_start");
            start.interactable = cancel || (issue == null && selection.Count > 0 && selection.Count <= limit);
            Filter(reset: false);
        }

        internal static int PreviewWorkload(Tape original, EditKind[] operations) =>
            operations.Length == 0 ? 0 : EditorTuning.BatchWorkload(original, operations);

        internal static bool Visible(int filter, int lane, bool matches, bool only, bool usable, string terms, string query) =>
            (!only || usable) && (filter == 0 ? matches : filter == 1 || filter == lane + 2) &&
            terms.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

        internal static int ContentHeight(int shown) =>
            Math.Max(ListHeight, (shown - 1) / Columns * RowPitch + CardHeight);

        internal static bool MatchesFault(bool matched, EditKind edit, string? fault) =>
            matched && (fault == null || FaultCatalog.Repairs(edit, fault));

        private void SelectFilter(int tab, string? fault = null)
        {
            filter = tab;
            selectedFault = fault;
            waves.HighlightFault(fault);
            Filter();
        }

        private void Filter(bool reset = true)
        {
            if (closing) return;
            only.enabled = onlyAvailable;
            string query = search.text.Trim();
            int shown = 0, matches = 0;
            foreach (var card in cards)
            {
                bool matched = MatchesFault(card.Matched, card.Edit, selectedFault);
                bool Pass(int tab) => Visible(tab, card.Lane, matched, onlyAvailable, card.Button.interactable, card.Terms, query);
                if (Pass(0)) matches++;
                bool show = Pass(filter);
                card.Border.gameObject.SetActive(show);
                if (!show) continue;
                card.Border.rectTransform.anchoredPosition = new Vector2((shown % Columns) * 445, -(shown / Columns) * RowPitch);
                shown++;
            }
            empty.gameObject.SetActive(shown == 0);
            list.content.sizeDelta = new Vector2(1312, ContentHeight(shown));
            if (reset) list.content.anchoredPosition = Vector2.zero;
            tabs[0].text = L("editor_matched", matches);
            for (int i = 0; i < tabs.Length; i++)
            {
                tabs[i].color = i == filter ? Aqua : Paper;
                tabs[i].fontStyle = i == filter ? FontStyles.Bold : FontStyles.Normal;
                tabs[i].transform.parent.GetComponent<Image>().color = i == filter ? Aqua : Line;
            }
        }

        private void Submit()
        {
            if (!Valid() || !start.interactable) return;
            submitting = true;
            try
            {
                bool noRoom = false;
                bool ok = selection.Count == 0 ? OvernightEditor.TryCancelPlan(machine) :
                    assigned != null && OvernightEditor.TryStart(machine, original, assigned,
                        selection.Select(c => c.Edit).ToArray(), out noRoom);
                if (ok)
                {
                    if (selection.Count != 0 && AudioManager.Exists) AudioManager.Instance.Play("module_insert");
                    DisposePanel();
                }
                else if (!closing)
                {
                    RefreshInventory();
                    if (status.text.Length == 0) status.text = L(noRoom ? "editor_slots" : "editor_changed");
                }
            }
            finally { submitting = false; }
        }
    }
}
