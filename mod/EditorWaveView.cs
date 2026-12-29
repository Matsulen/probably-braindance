using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static BraindanceExpansion.EditorPanel;

namespace BraindanceExpansion
{
    // Draw each periodic signal when the selection changes. Scrolling all six
    // views with one UV offset keeps the source and preview sample-aligned.
    internal sealed class EditorWaveView : IDisposable
    {
        private const int Width = 260, Height = 36;
        private static Color32 C(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        private static readonly Color32[] Channels = { C(0x82d8c5), C(0xe7c879), C(0xf18766) };
        private static readonly Color32[] Shadow = { C(0x477e79), C(0x8a7351), C(0x97594f) };
        private static readonly Color32 Screen = C(0x292234), Grid = C(0x41384a), Wall = C(0x53585c),
            Deep = C(0x393444), Warn = C(0xf0b56f), Good = C(0x9cdb73);
        private readonly RawImage[] bands = new RawImage[6];
        private readonly RawImage[] marks = new RawImage[3];
        private readonly GameObject[] previews = new GameObject[3];
        private readonly TextMeshProUGUI[] changes = new TextMeshProUGUI[3];
        private readonly Dictionary<string, Image> faultButtons = new Dictionary<string, Image>();
        private readonly Texture2D[] icons = new Texture2D[3];
        private readonly string[][] faults = new string[3][];
        private readonly Color32[] pixels = new Color32[Width * Height];
        private readonly Texture2D alert, check;
        private readonly int phase;
        private int lastColumn = -1;

        internal static Color32 Color(int lane) => Channels[lane];
        internal Texture2D Icon(int lane) => icons[lane];
        internal Texture2D Check => check;

        // Same lane numbers for the signal, category filters and chip cards.
        internal static int Channel(EditKind edit)
        {
            switch (edit)
            {
                case EditKind.Denoise: case EditKind.Dolby: case EditKind.BreathSuppression:
                case EditKind.DialogueEnhancement: case EditKind.DirectionalAudio:
                case EditKind.OriginalScore: case EditKind.VoiceMasking: return 0;
                case EditKind.Stabilization: case EditKind.ColorCorrection: case EditKind.ShadowEnhancement:
                case EditKind.HighlightControl: case EditKind.FrameInterpolation:
                case EditKind.MultiAngle: case EditKind.FootageRepair: return 1;
                case EditKind.HapticBoost: case EditKind.PainReduction: case EditKind.VertigoSuppression:
                case EditKind.EmotionAmplification: case EditKind.SensoryRemapping: return 2;
                case EditKind.PremiumEdit: case EditKind.SlowMotion: case EditKind.FastCut:
                case EditKind.Replay: case EditKind.SeamlessLoop: case EditKind.BiancaStyle: return 3;
                default: return 4;
            }
        }

        // Editing and function chips that affect the whole disc share a single caption.
        internal static int PreviewLane(EditKind edit) =>
            edit == EditKind.PremiumEdit || edit == EditKind.Mosaic ? 1 : Math.Min(3, Channel(edit));

        internal EditorWaveView(RectTransform parent, Tape original, Action<int> selectLane, Action<string> selectFault)
        {
            phase = (original.Recording.GetHashCode() & int.MaxValue) % Width;
            try
            {
                alert = Mark(false);
                check = Mark(true);
                Build(parent, original, selectLane, selectFault);
            }
            catch { Dispose(); throw; }
        }

        private void Build(RectTransform parent, Tape original, Action<int> selectLane, Action<string> selectFault)
        {
            var art = new RoughCutScreen();
            string[] names = { "editor_audio", "rough_cutter_visual", "editor_sensory" };
            for (int lane = 0; lane < 3; lane++)
            {
                int top = lane * 87;
                var ids = faults[lane] = FaultCatalog.All.Where(f => original.Content.Faults.Contains(f.Id) &&
                    PreviewLane(f.Repair) == lane).Select(f => f.Id).ToArray();
                icons[lane] = MakeIcon(art, lane);
                int index = lane;
                var frame = Box(parent, "ChannelFrame", 0, top, 176, 78, Wall);
                var fill = Box(parent, "ChannelFill", 2, top + 2, 172, 74, Deep);
                Bind(frame, fill, () => selectLane(index));
                ImageAt(parent, "Channel", 4, top + 6, 66, 66, icons[lane]);
                Label(parent, "Lane", ExpansionMod.L(names[lane]), 76, top, 94, 78, 20, Color(lane), true, true);
                var comparison = Region(parent, "Comparison", 720, top, 592, 78);
                previews[lane] = comparison.gameObject;
                EditorPanel.Sprite(comparison, "bd-shell-ui-arrow-right", 10, 23, 32, 32);
                for (int side = 0; side < 2; side++)
                {
                    var host = side == 0 ? parent : comparison;
                    int x = side == 0 ? 185 : 53, y = side == 0 ? top : 0;
                    Box(host, "SignalFrame", x, y, 538, 78, Wall);
                    Box(host, "SignalFill", x + 2, y + 2, 534, 74, Screen);
                    bands[lane + 3 * side] = ImageAt(host, side == 0 ? "Original" : "Preview",
                        x + 9, y + 3, 520, 72, Texture(Width, Height));
                }
                BuildFaultButtons(parent, top, ids, selectFault);
                int captionY = ids.Length > 3 ? 27 : 39;
                changes[lane] = Label(comparison, "Changes", "", 62, captionY, 520, 75 - captionY, 18, Good, true);
                changes[lane].enableWordWrapping = true;
                marks[lane] = ImageAt(comparison, "Status", 551, 8, 28, 28, alert);
                marks[lane].enabled = ids.Length != 0;
                DrawBand(pixels, lane, phase, ids, original.Content.Faults);
                Paint(bands[lane]);
            }

            RawImage ImageAt(Transform host, string name, int x, int y, int w, int h, Texture2D texture)
            {
                var image = Region(host, name, x, y, w, h).gameObject.AddComponent<RawImage>();
                image.raycastTarget = false;
                image.texture = texture;
                return image;
            }
        }

        private void BuildFaultButtons(RectTransform parent, int top, string[] ids, Action<string> selectFault)
        {
            if (ids.Length == 0) return;
            // Up to six visual defects. Keep separate hit areas even for a two-row list.
            int columns = Math.Min(ids.Length, 3);
            int pitch = Math.Min(256, 525 / columns);
            int height = ids.Length > 3 ? 22 : 30;
            for (int i = 0; i < ids.Length; i++)
            {
                string id = ids[i];
                int y = top + (ids.Length > 3 ? 29 : 43) + (i / columns) * (height + 2);
                var frame = Box(parent, "Fault", 194 + i % columns * pitch, y, pitch - 5, height, Wall);
                var fill = Box(frame.transform, "Fill", 2, 2, pitch - 9, height - 4, Deep);
                Label(frame.transform, "Trait", "[" + ExpansionMod.L("content_" + id) + "]",
                    5, 0, pitch - 15, height, 17, Warn).fontSizeMin = 10;
                Bind(frame, fill, () => selectFault(id));
                faultButtons.Add(id, frame);
            }
        }

        internal void HighlightFault(string? selected)
        {
            foreach (var pair in faultButtons) pair.Value.color = pair.Key == selected ? Warn : Wall;
        }

        internal static bool Affects(EditKind edit, int lane)
        {
            int index = PreviewLane(edit);
            return index == 3 || index == lane;
        }

        internal void Preview(RecordingContent original, RecordingContent result, EditKind[] operations)
        {
            for (int lane = 0; lane < 3; lane++)
            {
                bool show = Array.Exists(operations, edit => Affects(edit, lane));
                previews[lane].SetActive(show);
                string text = show ? EditorPreviewChanges.Text(original, result, lane, key => ExpansionMod.L(key)) : "";
                // Keep both signals aligned and leave room below them only when there are traits.
                int height = faults[lane].Length > 3 ? 24 : (faults[lane].Length > 0 || text.Length > 0 ? 36 : 72);
                bands[lane].rectTransform.sizeDelta = bands[lane + 3].rectTransform.sizeDelta = new Vector2(520, height);
                if (!show) continue;
                changes[lane].text = text;
                bool pending = DrawBand(pixels, lane, phase, faults[lane], result.Faults);
                Paint(bands[lane + 3]);
                marks[lane].texture = pending ? alert : check;
            }
        }

        private void Paint(RawImage image)
        {
            var texture = (Texture2D)image.texture;
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
        }

        internal void Tick()
        {
            int column = (int)(Time.unscaledTime * 15) % Width;
            if (column == lastColumn) return;
            lastColumn = column;
            var uv = new Rect((float)column / Width, 0, 1, 1);
            foreach (var band in bands) band.uvRect = uv;
        }

        // Slots are assigned to the original faults. Removing one fault must
        // leave other defects on this track at their original time indices.
        internal static bool DrawBand(Color32[] target, int lane, int phase, string[] source, IReadOnlyList<string> remaining)
        {
            int intervals = Math.Max(source.Length, lane == 1 ? 4 : 2);
            bool pending = false;
            for (int slot = 0; slot < intervals; slot++)
            {
                bool damaged = source.Length > 0 && remaining.Contains(source[slot % source.Length]);
                pending |= damaged;
                int start = slot * Width / intervals, end = (slot + 1) * Width / intervals;
                int left = start + (end - start) * (slot % 2 == 0 ? 2 : 4) / 10;
                int right = left + (end - start) * (lane == 1 ? 2 : 3) / 10;
                for (int x = start; x < end; x++)
                {
                    for (int y = 0; y < Height; y++)
                        target[y * Width + x] = x % 20 == 0 || y % 9 == 0 ? Grid : Screen;
                    bool bad = damaged && x >= left && x <= right;
                    if (bad)
                    {
                        target[x] = target[(Height - 1) * Width + x] = Warn;
                        if (x == left || x == right)
                            for (int y = 1; y <= 4; y++) target[(Height - 1 - y) * Width + x] = Warn;
                    }
                    if ((x & 1) == 1 && lane != 2) continue;
                    double t = (x + phase) * (2 * Math.PI / Width);
                    int mid = Height / 2, h;
                    if (lane == 2)
                    {
                        h = bad ? (slot % 2 == 0 ? (int)(13 * Math.Sin(t * 13)) : 0)
                            : (int)(8 * Math.Sin(t * 3) + 4 * Math.Sin(t * 5));
                        if ((x & 1) == 0)
                            for (int y = Math.Min(h, 0); y <= Math.Max(h, 0); y++)
                                target[(mid + y) * Width + x] = Shadow[lane];
                        target[(mid + h) * Width + x] = target[(mid + h - 1) * Width + x] = Color(lane);
                        continue;
                    }
                    if (lane == 0)
                        h = bad ? 14 : 3 + (int)(Math.Abs(Math.Sin(t * 6)) * (7 + 4 * Math.Sin(t * 37)));
                    else
                        h = bad ? ((x - left) / 4 % 2 == 0 ? 15 : 1) : 3 + (int)(10 * Math.Abs(Math.Sin((x / 7 + phase) * .58)));
                    for (int y = -h; y <= h; y++)
                        target[(mid + y) * Width + x] = Math.Abs(y) * 3 <= h * 2 ? Color(lane) : Shadow[lane];
                }
            }
            return pending;
        }

        private static Texture2D Texture(int w, int h) => new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            name = "Braindance.Editor.Signal", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat
        };

        private static Texture2D MakeIcon(RoughCutScreen art, int lane)
        {
            const int size = 22;
            int x = lane * size;
            art.Icon(lane, x + 11, 11, Color(lane), default);
            var data = new Color32[size * size];
            for (int y = 0; y < size; y++)
                Array.Copy(art.Pixels, (RoughCutSession.Height - size + y) * RoughCutSession.Width + x, data, y * size, size);
            var icon = Texture(size, size);
            icon.SetPixels32(data);
            icon.Apply(false, true);
            return icon;
        }

        private static Texture2D Mark(bool ok)
        {
            var data = new Color32[14 * 14];
            for (int y = 0; y < 14; y++)
                for (int x = 0; x < 14; x++)
                {
                    bool ink = ok ? x >= 3 && x <= 10 && Math.Abs(y - 3 - Math.Abs(x - 5)) <= 1 :
                        (x == 6 || x == 7) && y >= 3 && y <= 10 && y != 5;
                    data[y * 14 + x] = x == 0 || x == 13 || y == 0 || y == 13 || ink ? (ok ? Good : Warn) : Screen;
                }
            var mark = Texture(14, 14);
            mark.SetPixels32(data);
            mark.Apply(false, true);
            return mark;
        }

        public void Dispose()
        {
            foreach (var band in bands) if (band != null) UnityEngine.Object.Destroy(band.texture);
            foreach (var icon in icons) UnityEngine.Object.Destroy(icon);
            UnityEngine.Object.Destroy(alert);
            UnityEngine.Object.Destroy(check);
        }
    }
}
