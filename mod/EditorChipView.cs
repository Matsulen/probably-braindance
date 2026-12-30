using System.Collections.Generic;

namespace BraindanceExpansion
{
    // All three native slots share one visual column. The reserve slots are already
    // registered by their own panels at storage indices 6 and 7 in existing saves.
    internal sealed class EditorChipView : MachineryStack, MachineryContainer
    {
        private readonly GameSlotInventory[] slots;

        internal EditorChipView(GameSlotInventory[] slots) : base(true, 4)
        {
            this.slots = slots;
            foreach (var slot in slots) Add(slot);
        }

        void MachineryContainer.CollectStorage(List<GraphNodeStorage> storage) => storage.Add(slots[0]);

        internal void Refresh(PixelWindow window, bool advanced)
        {
            bool changed = false;
            foreach (var slot in slots)
            {
                bool hide = slot.childItem == null && (advanced || slot != slots[0]);
                if (slot.isHidden == hide) continue;
                if (hide) slot.Hide(); else slot.Show();
                changed = true;
            }
            if (changed) window.Validate();
        }
    }
}
