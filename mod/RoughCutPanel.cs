using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;
using static BraindanceExpansion.RoughCutSession;

namespace BraindanceExpansion
{
    // The native paper canvas handles focus, Escape and blocking inventory clicks.
    internal sealed class RoughCutPanel : MonoBehaviour
    {
        private static RoughCutPanel? active;
        private GameItem owner = null!;
        private RoughCutSession game = null!;
        private RoughCutScreen art = null!;
        private RectTransform face = null!;
        private Texture2D texture = null!;
        private TextMeshProUGUI[] names = null!;
        private TextMeshProUGUI speed = null!;
        private GameObject trim = null!, finish = null!;
        private Func<bool> valid = null!, commit = null!;
        private Action? closed;
        private Hit pressed;
        private int pointer, mouseX = -1, mouseY = -1;
        private double openedAt;
        private bool closing, submitting;
        private float nextTick;

        // Start already has MachineryButton's native click. Use the game's SFX
        // channels and settings for all other actions too.
        private static void Play(string sound, bool secondary = false)
        {
            if (!AudioManager.Exists) return;
            if (secondary) AudioManager.Instance.Play2(sound);
            else AudioManager.Instance.Play(sound);
        }

        private void Changed(Hit action, bool wasReady, int x, int y)
        {
            Draw(x,y);
            if (action == Hit.Select || action == Hit.Speed) Play("effect_button2");
            else if (action == Hit.Cut) Play("small_module_drop");
            else if (!wasReady && game.Current.Ready)
            {
                Play("module_insert", true);
                nextTick = Time.unscaledTime + .12f;
            }
            else if (Time.unscaledTime >= nextTick)
            {
                Play("light_click");
                nextTick = Time.unscaledTime + .065f;
            }
        }

        internal static bool Open(GameItem machine, Guid masterId, int grade, int energy, Func<bool> stillValid,
            Func<bool> commit, Action closed)
        {
            var canvas = StoreUIManager.Instance?.paperUICanvasObject;
            if (canvas == null || !canvas.activeInHierarchy || !stillValid()) return false;
            CloseAll();
            var root = new GameObject("Braindance.RoughCut", typeof(RectTransform));
            root.SetActive(false);
            try
            {
                ModPaperWindow.Attach(root, (RectTransform)canvas.transform, Width * 2, Height * 2, 1f, 1f, "rough_cut", 28f);
                var panel = root.AddComponent<RoughCutPanel>();
                panel.owner = machine;
                panel.game = new RoughCutSession(masterId, grade);
                panel.art = new RoughCutScreen();
                panel.valid = stillValid;
                panel.commit = commit;
                panel.closed = closed;
                active = panel;
                panel.Build(energy);
                root.SetActive(true);
                PaperPanelFocusStamp.BumpPanel(root);
                return true;
            }
            catch (Exception e)
            {
                var panel = root.GetComponent<RoughCutPanel>();
                if (panel != null) panel.DisposePanel();
                else Destroy(root);
                Debug.LogWarning("[Braindance Expansion] Rough cutter UI: " + e.GetType().Name + " " + e.Message);
                return false;
            }
        }

        internal static void Close(GameItem machine)
        {
            if (active != null && ReferenceEquals(machine, active.owner)) active.DisposePanel();
        }

        internal static void CloseAll()
        {
            if (active == null) return;
            // Scene teardown or switching machines must not reopen a client conversation.
            ClosingAll = true;
            try { active.DisposePanel(); }
            finally { ClosingAll = false; }
        }

        internal static bool ClosingAll { get; private set; }

        // CloseTopmostEscapeTarget hides the direct child of the paper canvas.
        private void OnDisable() => DisposePanel();

        private void DisposePanel()
        {
            if (closing) return;
            closing = true;
            if (ReferenceEquals(this, active)) active = null;
            var notify = closed;
            closed = null;
            if (gameObject.activeSelf) gameObject.SetActive(false);
            if (texture != null) Destroy(texture);
            Destroy(gameObject);
            notify?.Invoke();
        }

        private void Build(int energy)
        {
            face = (RectTransform)new GameObject("Shaper", typeof(RectTransform)).transform;
            face.SetParent(transform, false);
            face.anchorMin = face.anchorMax = face.pivot = new Vector2(.5f, .5f);
            face.anchoredPosition = Vector2.zero;
            face.sizeDelta = new Vector2(Width * 2, Height * 2);
            texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Braindance.RoughCut.Display"
            };
            var image = face.gameObject.AddComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = true;
            face.gameObject.AddComponent<PuzzleInput>().Owner = this;
            // Only genuine bezel and noninteractive title gaps. Speed, Close,
            // the animated tracks, gain dial, meter and Finish remain puzzle inputs.
            ModPaperWindow.Handle(face, 0, 0, Width * 2, 8);
            ModPaperWindow.Handle(face, 12, 8, 430, 54);
            ModPaperWindow.Handle(face, 554, 8, 40, 54);
            ModPaperWindow.Handle(face, 0, 62, 17, Height * 2 - 84);
            ModPaperWindow.Handle(face, Width * 2 - 17, 62, 17, Height * 2 - 84);
            ModPaperWindow.Handle(face, 0, Height * 2 - 24, Width * 2, 24);
            var ink = new Color32(41,34,52,255);
            var light = new Color32(222,219,192,255);
            Label("Title", ExpansionMod.L("rough_cutter"), 63, 5, 153, 27, 27, ink, true);
            speed = Label("Speed", "1×", SpeedX, SpeedY, SpeedWidth, SpeedHeight - 3, 24, ink);
            Label("Energy", energy + " kJ", 318, 9, 66, 19, 21, light);
            string[] keys = { "rough_cutter_audio", "rough_cutter_visual", "rough_cutter_thermal" };
            names = new TextMeshProUGUI[3];
            for (int i=0; i<3; i++)
                names[i] = Label(keys[i], ExpansionMod.L(keys[i]), 17, FirstRow + i*RowStep + 27, 51, 19, 21, light);
            trim = Label("Trim", ExpansionMod.L("rough_cutter_trim"), 64, 220, 220 - 22*game.Current.GapCount, 29, 24, light).gameObject;
            finish = Label("Finish", ExpansionMod.L("rough_cutter_finish"), 314, 218, 105, 33, 24, ink).gameObject;
            openedAt = Time.unscaledTimeAsDouble;
            Draw(-1,-1);
        }

        private TextMeshProUGUI Label(string name, string text, int x, int y, int w, int h, int size,
            Color color, bool left=false)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(face, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0,1);
            rt.anchoredPosition = new Vector2(2*x,-2*y);
            rt.sizeDelta = new Vector2(2*w,2*h);
            var tmp = go.AddComponent<TextMeshProUGUI>();
            var font = FontLoader.Instance?.GetFontByRole(FontLoader.FontRole.Noto_Sans, LocalizationSettings.SelectedLocale);
            if (font != null) tmp.font = font;
            tmp.fontSize = tmp.fontSizeMax = size;
            tmp.fontSizeMin = 12;
            tmp.enableAutoSizing = true;
            tmp.enableWordWrapping = false;
            tmp.alignment = left ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Midline;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = color;
            tmp.raycastTarget = false;
            tmp.text = text;
            return tmp;
        }

        // Process the EventSystem's clicks against the last frame before scrolling.
        private void LateUpdate()
        {
            if (!closing && game.AdvanceWave(Time.unscaledTimeAsDouble - openedAt)) Paint();
        }

        private void Paint()
        {
            art.Draw(game,mouseX,mouseY);
            texture.SetPixels32(art.Pixels);
            texture.Apply(false,false);
        }

        private void Draw(int x,int y)
        {
            mouseX=x;
            mouseY=y;
            Paint();
            for (int i=0;i<3;i++) names[i].color = i==game.Selected ?
                new Color32(41,34,52,255) : new Color32(222,219,192,255);
            speed.text = game.Speed == 1 ? "1×" : "2×";
            trim.SetActive(!game.Current.Trimmed);
            finish.SetActive(game.Ready);
        }

        private bool Point(PointerEventData e, out int x, out int y)
        {
            x = y = -1;
            if (closing || face == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                face, e.position, e.enterEventCamera, out var point)) return false;
            x = Mathf.FloorToInt((point.x + Width)*.5f);
            y = Mathf.FloorToInt((Height - point.y)*.5f);
            return true;
        }

        // Own the puzzle's body events separately from the native root drag.
        private sealed class PuzzleInput : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
            IPointerMoveHandler, IPointerExitHandler, IDragHandler, IScrollHandler
        {
            internal RoughCutPanel Owner = null!;
            public void OnPointerDown(PointerEventData e) => Owner.OnPointerDown(e);
            public void OnPointerUp(PointerEventData e) => Owner.OnPointerUp(e);
            public void OnPointerMove(PointerEventData e) => Owner.OnPointerMove(e);
            public void OnPointerExit(PointerEventData e) => Owner.OnPointerExit(e);
            public void OnDrag(PointerEventData e) => Owner.OnDrag(e);
            public void OnScroll(PointerEventData e) => Owner.OnScroll(e);
        }

        public void OnPointerMove(PointerEventData e) => Point(e,out mouseX,out mouseY);
        public void OnPointerExit(PointerEventData e) => mouseX = mouseY = -1;
        public void OnPointerDown(PointerEventData e)
        {
            if (submitting || pressed!=Hit.None || e.button!=PointerEventData.InputButton.Left ||
                !Point(e,out int x,out int y)) return;
            pressed = game.At(x,y);
            pointer = e.pointerId;
            if (pressed == Hit.None || pressed == Hit.Close) return;
            if (!valid()) { DisposePanel(); return; }
            bool wasReady = game.Current.Ready;
            if (pressed != Hit.Finish && game.Click(x,y)) Changed(pressed,wasReady,x,y);
        }
        public void OnDrag(PointerEventData e)
        {
            if (pointer!=e.pointerId || !Point(e,out int x,out int y)) return;
            bool wasReady = game.Current.Ready;
            if ((pressed==Hit.Dial && game.Turn(x,y)) || (pressed==Hit.Meter && game.Slide(x))) Changed(pressed,wasReady,x,y);
        }
        public void OnScroll(PointerEventData e)
        {
            if (pressed != Hit.None || !Point(e,out int x,out int y) || e.scrollDelta.y==0 ||
                y<210 || y>262 || x<18 || x>297 || !game.Current.Trimmed) return;
            if (!valid()) { DisposePanel(); return; }
            bool wasReady = game.Current.Ready;
            if (game.Current.Tune(game.Current.Level+(e.scrollDelta.y>0?1:-1))) Changed(Hit.Dial,wasReady,x,y);
            e.Use();
        }
        public void OnPointerUp(PointerEventData e)
        {
            if (pointer!=e.pointerId || closing || submitting) return;
            var down=pressed;
            pressed=Hit.None;
            if (!Point(e,out int x,out int y)) return;
            if (down==Hit.Close && game.At(x,y)==Hit.Close) { DisposePanel(); Play("interface_click"); return; }
            if (down!=Hit.Finish || game.At(x,y)!=Hit.Finish || !game.Ready) return;
            submitting = true;
            try
            {
                // A failed delivery with unchanged inputs can be retried without repeating the puzzle.
                if (!valid()) { DisposePanel(); return; }
                if (commit()) { DisposePanel(); Play("cassette_remove"); }
                else if (!valid()) DisposePanel();
            }
            finally { submitting = false; }
        }
    }
}
