using System;
using System.Runtime.CompilerServices;

namespace BraindanceExpansion
{
    internal sealed class RoughCutter
    {
        private const string Off = "braindance_shaper_c";
        private const string On = "braindance_shaper_c_on";
        internal static int Cost(int grade) => Math.Min(1000,
            Balance.Int("machines.rough_cutter.energy", 10, 1, 1000, "超梦粗剪机基础耗电量。") +
            grade * Balance.Int("machines.rough_cutter.energy_step", 4, 0, 1000, "每提升一档母带复杂度增加的电量。"));

        private readonly GameItem machine;
        private readonly GameSlotInventory battery = new GameSlotInventory();
        private readonly GameSlotInventory chipSlot = new GameSlotInventory();
        private readonly GameSlotInventory workSlot = new GameSlotInventory(SpriteKeys.TapeWidth, SpriteKeys.TapeHeight);
        private readonly GameGridInventory output = new GameGridInventory(2, 2);
        private readonly MachineryButton start;
        private readonly MachineryText consumption = BraindanceMachineView.CreateWorkloadLabel().SetUppercase(false);
        private readonly MachineryStack controls;
        private readonly PixelWindow window;
        private string? displayed = Off;
        private object? session;
        private GameItem? pending;
        private bool committing;
        private bool outputFull;

        private static readonly ConditionalWeakTable<GameItem, RoughCutter> Instances =
            new ConditionalWeakTable<GameItem, RoughCutter>();

        internal static GameItem Create()
        {
            var cutter = new RoughCutter();
            Instances.Add(cutter.machine, cutter);
            return cutter.machine;
        }

        internal static RoughCutter? Find(GameItem item) =>
            Instances.TryGetValue(item, out var cutter) ? cutter : null;

        private RoughCutter()
        {
            machine = ItemDirectory.CreateEmptyItem(EditorServiceRules.RoughCutterId);
            SetDetails();
            machine.SetSpriteAndShapeFromMod(ExpansionMod.Id, Off);
            InventoryArt.SetNewFootprint(machine, 3, 3);

            start = new MachineryButton(ExpansionMod.L("rough_cutter_start"), Start);
            controls = MachineryStack.Vertical(consumption, start);
            var manual = BraindanceMachineManual.CreateSlot(BraindanceMachineManual.CutterId);
            window = MachineHelper.CreateMachineryWindow(true,
                MachineHelper.PowerPanel(battery),
                MachineHelper.Panel(ExpansionMod.L("rough_cut_chip_slot"), chipSlot, "edit_chip"),
                MachineHelper.Panel(ExpansionMod.L("raw"), workSlot, "work"),
                MachineHelper.Panel(ExpansionMod.L("rough_cutter_controls"), controls, "controls"),
                MachineHelper.Panel(LocHelper.GetLocalizedMechanic("mech_dna_label_output"), output, "eject"),
                MachineHelper.NotePanel(manual)); // Append after output to retain all v0.10.103 storage indices.
            machine.SetContentWindow(window);
            BraindanceMachineManual.Bind(machine, window, manual, BraindanceMachineManual.CutterId);
            BraindanceMachineOutput.SetPlaceholder(chipSlot, SpriteKeys.RoughCutChipSprite);
            BraindanceMachineOutput.SetPlaceholder(workSlot, "chip-b-raw-master-horizontal");
            chipSlot.mayInventoryAddItemFunc = (item, _) => IsChip(item) && GeneralHelper.IsItemOwned(item);
            workSlot.mayInventoryAddItemFunc = (item, _) => (!committing || ReferenceEquals(item, pending)) &&
                item.identifier == ExpansionMod.MasterId &&
                GeneralHelper.IsItemOwned(item) && ExpansionMod.ReadTape(item)?.Role == TapeRole.Raw;
            // SaveManager restores residents via UncheckedAccept. Never admit an external
            // disc here, including through the native quick-transfer or body-drop search.
            // The vanilla hopper bypasses grid filters unless the grid opts out.
            output.EnableTag(HopperHelper.NO_HOPPER_INVENTORY_TAG);
            output.mayInventoryAddItemFunc = (item, _) => item.unitCount == 1 && GeneralHelper.IsItemOwned(item) &&
                ReferenceEquals(item, pending);

            MachineHelper.SetupBatterySlot(battery, machine);
            // This machine has no overnight draw, progress tick, module bay or turbo cycle.
            // The native power source is billed once, only when a completed cut is delivered.
            MachineryHelper.InitMachinery(machine, 0, isTogglable: false);
            BraindanceMachineView.Bind(machine, ReadDisplay);
            BraindanceMachineView.BindInputs(window, Refresh, battery, chipSlot, workSlot);
            output.onSlotRemoveItemEndFunc += (_, __, ___) => Refresh();
            foreach (var slot in new[] { battery, chipSlot, workSlot })
                slot.onSlotRemoveItemFunc += (_, __, ___) => { if (!committing) Cancel(); };
            machine.onSlotRemoveItemFunc += (_, __, ___) => Cancel();
            window.closeCallback += Cancel;
            machine.onLoaded += _ =>
            {
                Cancel();
                SetDetails();
                displayed = null;
                Refresh();
            };
            Refresh();
        }

        private void SetDetails()
        {
            machine.name = ExpansionMod.L("rough_cutter");
            machine.shortDescription = ExpansionMod.L("rough_cutter_desc");
            EditorCommerce.ApplyPrice(machine, EditorServiceRules.RoughCutterPrice);
        }

        private static bool IsChip(GameItem item) =>
            item.unitCount == 1 && EditorCommerceRules.IsRoughCutChip(item.identifier);

        // CurrentConverterHelper.CanSupply queries the player's cash. Saved child
        // inventories can be reattached before that singleton is available.
        private static bool CanPower(GameItem cell, int cost) =>
            !CurrentConverterHelper.isNightCycle &&
            (!CurrentConverterHelper.IsCurrentConverter(cell) || PlayerStore.HasInstance) &&
            PowerHelper.CanDrawPowerSource(cell, cost);

        private SlotMarker? FindOutput(GameItem disc)
        {
            var previous = pending;
            pending = disc;
            try
            {
                var slot = output.TryFindOneValidInventorySlot(disc);
                return slot != null && ReferenceEquals(slot.inventory, output) && slot.targetItem == null &&
                    slot.numTransfer >= 1 ? slot : null;
            }
            finally { pending = previous; }
        }

        private MachineReadout ReadDisplay() => ReadDisplay(out _);

        private MachineReadout ReadDisplay(out int cost)
        {
            var chip = ExpansionMod.Single(chipSlot);
            var disc = ExpansionMod.Single(workSlot);
            var cell = ExpansionMod.Single(battery);
            var raw = ExpansionMod.ReadTape(disc);
            cost = raw != null && raw.Role == TapeRole.Raw ? Cost(RoughCutSession.GradeFor(TapeComplexity.Score(raw))) : 0;
            if (session != null)
                return new MachineReadout(MachineUiPhase.Running, ExpansionMod.L("rough_cutter_running"));
            if (chip == null || !IsChip(chip) || disc == null || raw == null || raw.Role != TapeRole.Raw)
                return new MachineReadout(MachineUiPhase.Idle, ExpansionMod.L("rough_cutter_missing"));
            if (!GeneralHelper.IsItemOwned(machine) || !GeneralHelper.IsItemOwned(chip) ||
                !GeneralHelper.IsItemOwned(disc) || (cell != null && !GeneralHelper.IsItemOwned(cell)) ||
                GeneralHelper.IsItemLocked(disc) || !disc.MayRemove())
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("bd_machine_unowned_input"));
            if (cell == null || !CanPower(cell, cost))
                return new MachineReadout(MachineUiPhase.Paused, ExpansionMod.L("rough_cutter_power", cost));
            if (outputFull)
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("bd_machine_output_full"));
            return new MachineReadout(MachineUiPhase.Ready, ExpansionMod.L("rough_cutter_ready", cost));
        }

        private void Refresh()
        {
            if (committing) return;
            // Native slot searches sort the grid. Never run one while building a tooltip.
            if (session == null)
                outputFull = ExpansionMod.Single(workSlot) is GameItem disc && FindOutput(disc) == null;
            var state = ReadDisplay(out int cost);
            var text = ExpansionMod.L("rough_cutter_consumption", cost > 0 ? cost.ToString() : "—");
            if (consumption.GetText() != text)
            {
                consumption.SetText(text);
                controls.Validate();
            }
            start.SetDescription(state.Label);
            start.SetDisabled(state.Phase != MachineUiPhase.Ready);
            BraindanceMachineView.SyncSprite(machine, ref displayed, session != null ? On : Off);
        }

        private void Cancel()
        {
            if (session == null) return;
            session = null;
            RoughCutPanel.Close(machine);
            Refresh();
        }

        private static bool StillInstalled(GameSlotInventory slot, GameItem item) =>
            ReferenceEquals(ExpansionMod.Single(slot), item) && ReferenceEquals(item.parentInventory, slot) &&
            GeneralHelper.IsItemOwned(item);

        // The customer's recording stays in their custody. Reuse the same machine,
        // power draw and puzzle without placing a temporary, sellable disc in a grid.
        internal bool HasAutoChip => machine.parentInventory != null && GeneralHelper.IsItemOwned(machine) &&
            ExpansionMod.Single(chipSlot) is GameItem chip && StillInstalled(chipSlot, chip) &&
            chip.identifier == EditorCommerceRules.AutoRoughCutChipId && IsChip(chip);

        internal bool ReadyForClient(int cost, bool automatic = false) =>
            (!automatic || HasAutoChip) &&
            session == null && !committing && machine.parentInventory != null &&
            GeneralHelper.IsItemOwned(machine) && !GeneralHelper.IsItemLocked(machine) &&
            workSlot.childItem == null &&
            ExpansionMod.Single(chipSlot) is GameItem chip && StillInstalled(chipSlot, chip) && IsChip(chip) &&
            ExpansionMod.Single(battery) is GameItem cell && StillInstalled(battery, cell) && CanPower(cell, cost);

        internal void EndForClient(Guid id)
        {
            if (session is Guid key && key == id) Cancel();
        }

        internal bool OpenForClient(Guid id, int grade, Func<bool> active, Action reward, Action closed, bool automatic = false)
        {
            if (id == Guid.Empty || (uint)grade > 3) return false;
            int cost = Cost(grade);
            if (!ReadyForClient(cost, automatic) || !active()) return false;
            var parent = machine.parentInventory;
            var chip = ExpansionMod.Single(chipSlot)!;
            var cell = ExpansionMod.Single(battery)!;
            object token = id;
            session = token;
            bool opened = false, delivered = false, disposed = false;
            bool Valid() => !delivered && !committing && ReferenceEquals(session, token) && active() &&
                ReferenceEquals(machine.parentInventory, parent) && GeneralHelper.IsItemOwned(machine) &&
                !GeneralHelper.IsItemLocked(machine) && workSlot.childItem == null &&
                StillInstalled(chipSlot, chip) && IsChip(chip) && (!automatic || HasAutoChip) && StillInstalled(battery, cell) &&
                Cost(grade) == cost && CanPower(cell, cost);

            bool Commit()
            {
                if (!Valid()) return false;
                committing = true;
                try
                {
                    if (!PowerHelper.DrawPowerSource(cell, cost)) return false;
                    delivered = true;
                    reward();
                    return true;
                }
                finally { committing = false; }
            }

            void Closed()
            {
                if (disposed) return;
                disposed = true;
                if (ReferenceEquals(session, token)) session = null;
                Refresh();
                if (opened) closed();
            }

            try
            {
                if (automatic) return Commit();
                opened = Valid() && RoughCutPanel.Open(machine, id, grade, cost, Valid, Commit, Closed);
                if (opened) Refresh();
                return opened;
            }
            finally { if (!opened) Closed(); }
        }

        private void Start()
        {
            if (session != null || committing || !window.IsVisible()) return;
            var parent = machine.parentInventory;
            var cell = ExpansionMod.Single(battery);
            var chip = ExpansionMod.Single(chipSlot);
            var disc = ExpansionMod.Single(workSlot);
            var raw = ExpansionMod.ReadTape(disc);
            if (parent == null || cell == null || chip == null || disc == null || raw == null || raw.Role != TapeRole.Raw)
            {
                Refresh();
                return;
            }

            int grade = RoughCutSession.GradeFor(TapeComplexity.Score(raw));
            int cost = Cost(grade);
            string original = raw.Encode();
            var token = new object();
            session = token;

            bool Installed() => ReferenceEquals(session, token) && ReferenceEquals(machine.parentInventory, parent) &&
                GeneralHelper.IsItemOwned(machine) && window.IsVisible() &&
                StillInstalled(chipSlot, chip) && IsChip(chip) && StillInstalled(battery, cell) &&
                Cost(grade) == cost && CanPower(cell, cost);

            bool InputValid() => !committing && Installed() && StillInstalled(workSlot, disc) &&
                !GeneralHelper.IsItemLocked(disc) && disc.MayRemove() &&
                ExpansionMod.ReadTape(disc)?.Encode() == original;

            bool Valid() => InputValid() && FindOutput(disc) != null;

            void Closed()
            {
                if (!ReferenceEquals(session, token)) return;
                session = null;
                Refresh();
            }

            bool Commit() => InputValid() && Deliver(disc, raw, cell, cost, Installed);
            bool opened = false;
            try
            {
                if (chip.identifier == EditorCommerceRules.AutoRoughCutChipId)
                {
                    if (Valid()) Commit();
                    return;
                }
                opened = Valid() && RoughCutPanel.Open(machine, raw.Instance, grade, cost, Valid, Commit, Closed);
                if (opened) Refresh();
            }
            finally { if (!opened) Closed(); }
        }

        private bool Deliver(GameItem disc, Tape raw, GameItem cell, int cost, Func<bool> installed)
        {
            var target = FindOutput(disc);
            if (target == null) return false;
            var finished = Tape.Edit(raw, EditKind.RoughCut, Guid.NewGuid());
            if (finished == null) return false;

            var originalShape = disc.modifiedShape;
            bool written = false, paid = false;
            void Restore()
            {
                try
                {
                    if (ReferenceEquals(disc.parentInventory, output)) output.Expel(disc);
                }
                finally
                {
                    try { if (written) ExpansionMod.WriteTape(disc, raw); }
                    finally
                    {
                        // TryAcceptOnce can rotate and expel without successfully attaching.
                        if (disc.parentInventory == null && workSlot.childItem == null)
                        {
                            disc.modifiedShape = originalShape;
                            workSlot.UncheckedAccept(disc);
                        }
                    }
                }
            }

            committing = true;
            pending = disc;
            try
            {
                // Transfer the same physical master. Native callbacks can fire between
                // expulsion and acceptance, so check both sides again before charging.
                if (target.TryAcceptOnce(1) != 1 || !ReferenceEquals(disc.parentInventory, output) ||
                    workSlot.childItem != null || !installed() || ExpansionMod.ReadTape(disc)?.Encode() != raw.Encode())
                    return false;
                written = true;
                ExpansionMod.WriteTape(disc, finished);
                if (!installed() || !ReferenceEquals(disc.parentInventory, output) || !GeneralHelper.IsItemOwned(disc) ||
                    ExpansionMod.ReadTape(disc)?.Encode() != finished.Encode()) return false;
                paid = PowerHelper.DrawPowerSource(cell, cost);
                return paid;
            }
            finally
            {
                try
                {
                    if (paid) session = null;
                    else Restore();
                }
                finally
                {
                    pending = null;
                    committing = false;
                    Refresh();
                }
            }
        }
    }
}
