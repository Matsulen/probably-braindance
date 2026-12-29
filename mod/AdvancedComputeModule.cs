using System;

namespace BraindanceExpansion
{
    internal static class AdvancedComputeModule
    {
        internal const string Id = EditorCommerceRules.ComputeModuleId;
        private const string ModuleType = "MODULE_TYPE_BRAINDANCE_COMPUTE";
        private const int MaxModules = 4;

        internal static GameItem Create()
        {
            var item = ItemDirectory.CreateEmptyItem(Id);
            ApplyLabels(item);
            // SaveManager restores both strings in the language used when the item was saved.
            item.onLoaded += ApplyLabels;
            item.SetSpriteAndShapeFromMod(ExpansionMod.Id, "advanced-compute-module");
            // Vanilla uses the atlas alpha mask, not the mod sprite's centre samples.
            item.SetShape(GameItem.BuildShapeFromSprite("Items/items_module", "chem_module").Build());
            EditorCommerce.ApplyPrice(item, EditorCommerceRules.ComputeModule.Price);
            ModuleHelper.InitModuleItem(item, ModuleType);
            return item;
        }

        private static void ApplyLabels(GameItem item)
        {
            item.name = ExpansionMod.L("advanced_compute_module");
            item.shortDescription = ExpansionMod.L("advanced_compute_module_desc");
        }

        private static bool Valid(GameItem item) => item.identifier == Id && item.unitCount == 1 &&
            item.IsTag(ModuleType) && GeneralHelper.IsItemOwned(item);

        // Storage positions 0–7 belong to the original editor and its chip slots.
        internal static GameGridInventory? Bay(GameItem machine) => MachineHelper.GetSlot(machine, 8) as GameGridInventory;

        internal static int Count(GameItem machine)
        {
            var bay = Bay(machine);
            if (bay == null) return 0;
            int count = 0;
            foreach (var item in bay.childItems)
                if (Valid(item) && ReferenceEquals(item.parentInventory, bay)) count++;
            return Math.Min(count, MaxModules);
        }

        internal static void SetupBay(GameGridInventory bay, GameItem machine, Action refresh)
        {
            // Like the chemical machine, keep this grid out of universal bonus calculations.
            ContainerHelper.AllowOnlyTaggedItemsOr(bay, new[] { ModuleType }, true);
            bay.slotPriorityFunc = (item, inventory, marker) => 3;
            var native = bay.mayInventoryAddItemFunc;
            bay.mayInventoryAddItemFunc = (item, inventory) => native(item, inventory) &&
                item.identifier == Id && item.unitCount == 1 &&
                (ReferenceEquals(item.parentInventory, bay) || Count(machine) < MaxModules);
            bay.onSlotAddItemEndFunc += (item, _, marker) =>
            {
                // UncheckedAccept also fires on restore. Keep the saved extractor state.
                if (Valid(item) && !item.IsTag(ModuleHelper.MODULE_STUCK_TAG) &&
                    !(PlayerStore.HasInstance && PlayerStore.Instance.IsLoadingSave))
                    ModuleHelper.SetModuleStuck(item);
                refresh();
            };
            bay.onSlotRemoveItemEndFunc += (item, inventory, marker) => refresh();
        }
    }
}
