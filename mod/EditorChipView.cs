using UnityEngine;

namespace BraindanceExpansion
{
    internal sealed class EditorChipView
    {
        private const int Size = 16, Gap = 4;
        private readonly GameSlotInventory primary;
        private readonly MachineryText preview = new MachineryText("").SetMinHeight(Size);
        private readonly TreeNodeRender[] icons = new TreeNodeRender[3];
        private bool refreshing;

        internal MachineryStack Layout { get; }

        internal EditorChipView(GameSlotInventory primary)
        {
            this.primary = primary;
            // The empty three-cell slot still has its full width before Hide or a chip insertion.
            preview.ResizePixels(primary.widthPixels, Size);
            preview.handler.gameObject.SetActive(false);
            Layout = MachineryStack.Vertical(primary, preview);
            for (int i = 0; i < icons.Length; i++)
            {
                var icon = icons[i] = TreeNodeRender.Instantiate().SetParent(preview.handler);
                icon.image.raycastTarget = false;
                icon.image.enabled = false;
                icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = icon.rectTransform.pivot = new Vector2(0, 1);
            }
        }

        internal void Refresh(PixelWindow window, bool advanced, EditorJob? job)
        {
            if (refreshing || (!advanced && !primary.isHidden)) return;
            refreshing = true;
            try
            {
                int count = job?.Count ?? 0;
                int height = Size + Mathf.Max(0, count - 1) * (Size + Gap);
                bool resize = preview.heightPixels != height;
                bool toggle = primary.isHidden != advanced;
                if (resize) preview.SetMinHeight(height);
                if (toggle)
                {
                    preview.handler.gameObject.SetActive(advanced);
                    // Hide/Show also update the slot's native visibility flag across validation.
                    if (advanced) primary.Hide(); else primary.Show();
                }
                if (toggle || resize) window.Validate();
                if (!advanced) return;

                int x = (preview.widthPixels - Size) / 2;
                for (int i = 0; i < icons.Length; i++)
                {
                    var icon = icons[i];
                    var sprite = job != null && i < count ? CustomUIManager.Instance?.GetModSprite(ExpansionMod.Id,
                        SpriteKeys.EditChip(job.EditAt(i), true), true) : null;
                    if (sprite == null) { icon.image.enabled = false; continue; }
                    MachineryStyle.SetSimple(icon, sprite, Color.white);
                    MachineryStyle.Place(icon, x, i * (Size + Gap), Size, Size);
                }
            }
            finally { refreshing = false; }
        }
    }
}
