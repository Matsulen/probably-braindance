using System;
using System.Runtime.CompilerServices;

namespace BraindanceExpansion
{
    internal sealed class OvernightEditor
    {
        private const string JobTag = "braindance_expansion.editor_job_v1";
        private const string ChargedDayTag = "braindance_expansion.editor_charged_day";
        private const string MissingPowerTag = "braindance_expansion.editor_power_starved";
        private readonly GameItem machine;
        private readonly GameSlotInventory battery = new GameSlotInventory();
        private readonly GameGridInventory modules = new GameGridInventory(MachineHelper.DEFAULT_MODULE_BAY_CONFIG, MachineHelper.DEFAULT_MODULE_BAY_WIDTH);
        private readonly GameSlotInventory editChipSlot = NewChipSlot();
        private readonly GameSlotInventory[] chipSlots;
        private readonly EditorChipView chipView;
        private readonly MachineryButton openEditor;
        private GameItem[]? installing;
        private readonly GameSlotInventory workSlot = new GameSlotInventory(SpriteKeys.TapeWidth, SpriteKeys.TapeHeight);
        private readonly MachineryProgressBar bar = new MachineryProgressBar(0f);
        private readonly MachineryText workloadLabel = BraindanceMachineView.CreateWorkloadLabel();
        private readonly MachineryStack progressLayout;
        private readonly BraindanceMachineOutput output = new BraindanceMachineOutput();
        private readonly BraindanceWorkLocks workLocks;
        private string? issue;
        private string? displayedSprite;
        private float displayedProgress = -1;
        private bool processing;
        // Transient only. A completed job clears its progress tags before the tool returns.
        private bool usingTurbo;
        private bool turboAdvanced;
        private static readonly ConditionalWeakTable<GameItem, OvernightEditor> Editors =
            new ConditionalWeakTable<GameItem, OvernightEditor>();

        private OvernightEditor()
        {
            machine = ItemDirectory.CreateEmptyItem(ExpansionMod.OvernightEditorId);
            ApplyLabels();
            EditorCommerce.ApplyPrice(machine, EditorCommerceRules.EditorPrice);
            machine.onLoaded += loaded => EditorCommerce.ApplyPrice(loaded, EditorCommerceRules.EditorPrice);
            machine.SetSpriteAndShapeFromMod(ExpansionMod.Id, SpriteKeys.Editor(fullNativeFootprint: true));
            InventoryArt.SetNewFootprint(machine, SpriteKeys.EditorWidth, SpriteKeys.EditorHeight);
            machine.EnableTag(MachineHelper.STANDARD_MACHINE_TAG, skipValidate: true);

            // Append new storage after the original power, modules, chip, disc, manual and output.
            var manual = BraindanceMachineManual.CreateSlot(BraindanceMachineManual.EditorId);
            var compute = new GameGridInventory(4, 4);
            chipSlots = new[] { editChipSlot, NewChipSlot(), NewChipSlot() };
            var chipLabel = ExpansionMod.L("edit_chip_slot");
            // Create the saved panels first so the visible stack owns the slots' rendering parent.
            var second = new MachineryPanel(chipLabel, chipSlots[1], "edit_chip_2").SetHidden(true);
            var third = new MachineryPanel(chipLabel, chipSlots[2], "edit_chip_3").SetHidden(true);
            chipView = new EditorChipView(chipSlots);
            openEditor = new MachineryButton(ExpansionMod.L("editor_open"), Open);
            progressLayout = MachineryStack.Vertical(bar, workloadLabel, openEditor);
            // Keep the compute bay next to modules and show the manual last without renumbering saved slots.
            var window = MachineHelper.CreateMachineryWindow(true, new[] { 0, 1, 9, 2, 3, 5, 6, 4 },
                MachineHelper.PowerPanel(battery),
                MachineHelper.Panel(ExpansionMod.L("modules"), modules, "modules"),
                MachineHelper.Panel(chipLabel, chipView, "edit_chip"),
                MachineHelper.Panel(ExpansionMod.L("edit_work_slot"), workSlot, "work"),
                MachineHelper.NotePanel(manual),
                MachineHelper.Panel(ExpansionMod.L("editor_overnight_controls"), progressLayout, "controls"),
                output.Panel(),
                // Hidden storage still participates in native save/load at indices 6 and 7.
                second, third,
                MachineHelper.Panel(ExpansionMod.L("advanced_compute_module"), compute, "compute"));
            machine.SetContentWindow(window);
            EditorBodyDrop.Bind(machine, workSlot, output.Grid);
            workLocks = new BraindanceWorkLocks(machine, editChipSlot, workSlot);
            BraindanceMachineOutput.SetPlaceholder(workSlot, "chip-b-horizontal");
            BraindanceMachineOutput.SetPlaceholder(editChipSlot, SpriteKeys.PremiumChipSprite);
            BraindanceMachineManual.Bind(machine, window, manual, BraindanceMachineManual.EditorId);
            editChipSlot.mayInventoryAddItemFunc = (item, inventory) =>
                item.unitCount == 1 && GeneralHelper.IsItemOwned(item) &&
                (ProgrammableEditChip.IsChip(item) || IsEditingChip(item) || (item.identifier == EditorCommerceRules.RoughCutChipId && IsResident(item, inventory)));
            BindChipAccess();
            workSlot.mayInventoryAddItemFunc = (item, inventory) =>
                GeneralHelper.IsItemOwned(item) && ExpansionMod.ReadTape(item) is Tape tape &&
                (tape.Role == TapeRole.Finished || (tape.Role == TapeRole.Raw && IsResident(item, inventory)));
            MachineHelper.SetupBatterySlot(battery, machine);
            MachineryHelper.InitMachinery(machine, EditorTuning.BaseEnergy, isTogglable: false);
            MachineProgressHelper.InitProgressTypeMachine(machine, EditorTuning.BaseSpeed, useDefaultTooltip: false);
            MachineHelper.SetupModuleBay(modules, machine, Refresh);
            AdvancedComputeModule.SetupBay(compute, machine, Refresh);
            MachineHelper.SetupCancelAction(machine, CanCancelAtMachine, _ => Cancel(),
                () => ExpansionMod.L(Active()?.PoweredNights == 0 ? "editor_cancel_job" : "bd_machine_cancel_stalled"));
            BraindanceMachineView.BindInputs(window, Refresh, battery, workSlot);
            output.BindChanges(Refresh);
            BraindanceMachineView.Bind(machine, ReadDisplay);
            machine.onLoaded += _ => OnLoad();
            machine.onCycleEndSlotItemFunc += (owner, inventory, marker) => Cycle();
            BindTurbo(this);
            Refresh();
        }

        internal static GameItem Create() => new OvernightEditor().machine;

        private static GameSlotInventory NewChipSlot() =>
            new GameSlotInventory(ProgrammableEditChip.Width, ProgrammableEditChip.Height).SetMachineryStyle();

        private bool PanelMode => AdvancedComputeModule.Count(machine) >= 2;
        private bool Installing(GameItem chip) => installing != null && Array.IndexOf(installing, chip) >= 0;

        private void BindChipAccess()
        {
            // Body drops and quick transfers can reach hidden slots, too.
            var accepts = editChipSlot.mayInventoryAddItemFunc;
            editChipSlot.mayInventoryAddItemFunc = (item, slot) =>
                (IsResident(item, slot) || Installing(item) || !PanelMode) && accepts(item, slot);
            foreach (var slot in chipSlots)
            {
                if (slot != editChipSlot)
                    slot.mayInventoryAddItemFunc = (item, inventory) => IsResident(item, inventory) ||
                        (Installing(item) && accepts(item, inventory));
                slot.onSlotAddItemEndFunc += (_, __, ___) => Refresh();
                slot.onSlotRemoveItemEndFunc += ChipLeaving;
            }
        }

        private void ChipLeaving(GameItem chip, GameInventory source, SlotMarker marker)
        {
            if (installing != null || SaveManager.IsDecoding) return;
            // Even dropping back on the same slot expels first. Wait for the native
            // transfer to attach the chip before touching its return address or plan.
            void Landed(GameItem item, GameInventory target, SlotMarker _)
            {
                chip.onSlotAddItemFunc -= Landed;
                if (ReferenceEquals(source, target) || !ReferenceEquals(chip.parentInventory, target)) return;
                EditorChipOrigin.Write(chip, "");
                var plan = Active();
                if (plan?.IsPlan == true)
                {
                    var remaining = plan.WithoutChip(chip.uniqueId, ExpansionMod.ReadTape(workSlot.childItem));
                    if (remaining == null) End(null);
                    else if (remaining != plan) StoreJob(remaining);
                }
                Refresh();
            }
            chip.onSlotAddItemFunc += Landed;
        }

        internal static GameSlotInventory[] ChipSlots(GameItem machine) =>
            Editors.TryGetValue(machine, out var editor) ? editor.chipSlots : Array.Empty<GameSlotInventory>();

        internal static GameItem? Input(GameItem machine) =>
            Editors.TryGetValue(machine, out var editor) ? ExpansionMod.Single(editor.workSlot) : null;

        private void Open()
        {
            if (CanOpen(machine)) EditorPanel.Open(machine);
        }

        internal static EditorJob? PendingPlan(GameItem machine) =>
            Editors.TryGetValue(machine, out var editor) && editor.Active() is { IsPlan: true } plan ? plan : null;

        internal static bool TryCancelPlan(GameItem machine) =>
            Editors.TryGetValue(machine, out var editor) && editor.Active()?.IsPlan == true && editor.Cancel();

        private bool Cancel()
        {
            if (!CanCancel(machine)) return false;
            End(null);
            Refresh();
            return true;
        }

        private bool CanPlan() => !machine.IsTag(JobTag) || Active()?.IsPlan == true;

        internal static bool CanOpen(GameItem machine) =>
            Editors.TryGetValue(machine, out var editor) && !editor.processing && !editor.usingTurbo &&
            editor.CanPlan() && GeneralHelper.IsItemOwned(machine) && editor.PanelMode &&
            !editor.workLocks.HasUnpaidInput() && ExpansionMod.Single(editor.workSlot) is GameItem disc &&
            !GeneralHelper.IsItemLocked(disc) && ExpansionMod.ReadTape(disc) is Tape tape &&
            tape.Role == TapeRole.Finished && !tape.IsSurplusValueOriginal && tape.Content.Release == null;

        internal static string? StartIssue(GameItem machine)
        {
            if (!CanOpen(machine) || !Editors.TryGetValue(machine, out var editor))
                return ExpansionMod.L("bd_machine_not_ready");
            if (editor.output.Blocked) return ExpansionMod.L("bd_machine_output_full");
            if (editor.Speed() <= 0) return ExpansionMod.L("no_progress");
            return BraindanceMachinePower.CanPower(machine, editor.battery) ? null : ExpansionMod.L("no_power");
        }

        internal static bool TryStart(GameItem machine, Tape original, GameItem[] chips, EditKind[] operations,
            out bool noRoom)
        {
            noRoom = false;
            if (StartIssue(machine) != null || !Editors.TryGetValue(machine, out var editor) ||
                chips.Length == 0 || chips.Length != operations.Length ||
                chips.Length > EditorJob.SelectionLimit(AdvancedComputeModule.Count(machine))) return false;
            var held = ExpansionMod.Single(editor.workSlot);
            if (held == null || ExpansionMod.ReadTape(held)?.Encode() != original.Encode() ||
                !editor.output.HasSpace(held)) return false;
            var ids = new int[chips.Length];
            for (int i = 0; i < chips.Length; i++)
            {
                if (!EditorChipInventory.Usable(chips[i], operations[i])) return false;
                ids[i] = chips[i].GetUniqueID();
            }
            var job = EditorJob.StartPanel(original, ids, operations, AdvancedComputeModule.Count(machine));
            if (job == null) return false;
            editor.processing = true;
            editor.installing = chips;
            try
            {
                return EditorChipInventory.TryInstall(machine, editor.chipSlots, chips, operations,
                    () => editor.Queue(job, held), out noRoom);
            }
            finally
            {
                editor.installing = null;
                editor.processing = false;
                editor.Refresh();
            }
        }

        private bool Queue(EditorJob job, GameItem held)
        {
            // Moving each chip invokes native inventory callbacks. Check the live
            // graph again before replacing the plan. No progress or work locks yet.
            if (!CanPlan() || NeedsModules(job) || workLocks.HasUnpaidInput() ||
                !InputsMatch(job, held, ExpansionMod.ReadTape(held)) || !output.HasSpace(held) ||
                Speed() <= 0 || !BraindanceMachinePower.CanPower(machine, battery)) return false;
            var previous = machine.IsTag(JobTag) ? machine.ReadTagString(JobTag) : null;
            ClearIssue();
            try { StoreJob(job); }
            catch
            {
                // Native validation runs after the tag write. Restore it before the chip transaction unwinds.
                machine.ModifyTag(JobTag, tag => { tag.SetEnabled(previous != null); tag.SetString(previous ?? ""); }, skipValidate: true);
                machine.SyncModifiedState();
                throw;
            }
            return true;
        }

        // SaveManager loads through UncheckedAccept. Subsequent native checks must allow
        // the exact restored occupant to remain until withdrawn, never a new insertion.
        private static bool IsResident(GameItem item, GameInventory inventory) =>
            inventory is GameSlotInventory slot && ReferenceEquals(slot.childItem, item);

        private static bool IsEditingChip(GameItem item)
        {
            var kind = ExpansionMod.GetEditKind(item);
            return kind != EditKind.None && kind != EditKind.RoughCut;
        }

        internal static int ChipId(GameItem? chip) => chip == null || chip.unitCount != 1 ||
            !IsEditingChip(chip) ? 0 : chip.GetUniqueID();
        private EditorJob? Active() => machine.IsTag(JobTag) ? EditorJob.Read(machine.ReadTagString(JobTag)) : null;
        private int Speed() => EditorTuning.EffectiveSpeed(
            machine.ReadTagInt(ModuleHelper.TOTAL_PERCENTAGE_PERFORMANCE_BONUS_INT),
            machine.ReadTagInt(ModuleHelper.TOTAL_PERCENTAGE_QUALITY_BONUS_INT), AdvancedComputeModule.Count(machine));

        private bool CanCancelAtMachine(GameItem item) =>
            CanCancel(item) && (!PanelMode || Active()?.IsPlan != true);

        private bool CanCancel(GameItem item)
        {
            if (processing || usingTurbo || !ReferenceEquals(item, machine) || !GeneralHelper.IsItemOwned(item) ||
                !machine.IsTag(JobTag)) return false;
            var job = Active();
            if (job == null || (job.PoweredNights > 0 && Speed() > 0)) return false;
            var progress = MachineProgressHelper.GetProgress(machine);
            return progress.Item1 < job.Workload && !job.CommittedTo(ExpansionMod.ReadTape(workSlot.childItem)) &&
                !output.HasCommitted(job.CommittedTo);
        }

        internal static void BindTurbo(OvernightEditor editor) => Editors.Add(editor.machine, editor);

        private static OvernightEditor? Host(GameItem chip)
        {
            var owner = GraphUtils.FindParentType<GameItem>(chip);
            if (owner != null && Editors.TryGetValue(owner, out var editor))
                foreach (var slot in editor.chipSlots)
                    if (ReferenceEquals(slot.childItem, chip)) return editor;
            return null;
        }

        internal static bool ProgramLocked(GameItem chip)
        {
            var editor = Host(chip);
            return editor != null && (editor.processing || editor.usingTurbo ||
                editor.Active() is { IsPlan: false } job && job.Uses(chip.uniqueId));
        }

        internal static void ProgramChanged(GameItem chip) => Host(chip)?.Refresh();

        internal static bool CanUseTurbo(GameItem target) =>
            Editors.TryGetValue(target, out var editor) && editor.CanAdvanceNow();

        private bool CanAdvanceNow()
        {
            if (processing || usingTurbo || StoreStation.Instance == null || StoreStation.GetDayCounter() < 0) return false;
            var job = Active();
            if (job == null && (machine.IsTag(JobTag) || !workLocks.StillOwns(editChipSlot.childItem, workSlot.childItem))) return false;
            var state = ReadDisplay(job);
            return state.Phase == MachineUiPhase.Ready || state.UseWorkingSprite;
        }

        private bool NeedsModules(EditorJob job) =>
            job.FromPanel && job.Count > EditorJob.SelectionLimit(AdvancedComputeModule.Count(machine));

        private bool InputsMatch(EditorJob job, GameItem? held, Tape? tape)
        {
            if (!job.FromPanel)
            {
                var chip = ExpansionMod.Single(editChipSlot);
                return workLocks.StillOwns(chip, held) &&
                    job.Matches(tape, chip?.uniqueId ?? 0, ExpansionMod.GetEditKind(chip));
            }
            if (held == null || !ReferenceEquals(held, ExpansionMod.Single(workSlot)) ||
                !GeneralHelper.IsItemOwned(machine) || !GeneralHelper.IsItemOwned(held) || !job.MatchesTape(tape) ||
                job.IsPlan && GeneralHelper.IsItemLocked(held)) return false;
            for (int i = 0; i < job.Count; i++)
            {
                bool found = false;
                foreach (var slot in chipSlots)
                {
                    var chip = ExpansionMod.Single(slot);
                    if (chip == null || chip.uniqueId != job.ChipAt(i)) continue;
                    if (found || !ReferenceEquals(chip.parentInventory, slot) || !GeneralHelper.IsItemOwned(chip) ||
                        job.IsPlan && !EditorChipInventory.Selectable(chip) ||
                        ExpansionMod.GetEditKind(chip) != job.EditAt(i)) return false;
                    found = true;
                }
                if (!found) return false;
            }
            return true;
        }

        internal static bool TryUseTurbo(GameItem target)
        {
            if (!Editors.TryGetValue(target, out var editor) || !editor.CanAdvanceNow()) return false;
            editor.usingTurbo = true;
            editor.turboAdvanced = false;
            try
            {
                // The disposable tool inlines these same two native cycle callbacks,
                // but destroys itself unconditionally afterwards.
                MachineTurboBoosterAdv.BoostMachine(target);
                return editor.turboAdvanced;
            }
            finally
            {
                editor.usingTurbo = false;
                editor.turboAdvanced = false;
            }
        }

        private void Cycle()
        {
            if (processing || (usingTurbo && turboAdvanced) || !GeneralHelper.IsItemOwned(machine) || StoreStation.Instance == null) return;
            processing = true;
            try
            {
                int day = StoreStation.GetDayCounter();
                if (day < 0) return;
                if (workLocks.HasUnpaidInput())
                {
                    if (machine.IsTag(JobTag)) End("edit_invalid_job");
                    return;
                }
                var held = ExpansionMod.Single(workSlot);
                var tape = ExpansionMod.ReadTape(held);
                var job = Active();
                bool starting = job == null || job.IsPlan;
                if (job == null)
                {
                    if (machine.IsTag(JobTag)) { End("edit_invalid_job"); return; }
                    // A cancelled panel selection must not silently run its first chip.
                    if (PanelMode) return;
                    var chip = ExpansionMod.Single(editChipSlot);
                    job = EditorJob.Start(Guid.NewGuid(), tape, ChipId(chip), ExpansionMod.GetEditKind(chip));
                    if (job == null) { ClearIssue(); return; }
                }
                else if (job.IsLegacyMaster || output.HasCommitted(job.CommittedTo))
                {
                    End(null);
                    return;
                }
                else if (held != null && job.CommittedTo(tape))
                {
                    EjectCommitted(held);
                    return;
                }

                if (job == null || held == null || !InputsMatch(job, held, tape))
                {
                    End("edit_invalid_job");
                    return;
                }

                // Removing compute modules pauses the same plan without charging or falling back to slot one.
                if (NeedsModules(job)) return;
                (int Current, int Target) progress = starting ? (0, job.Workload) : MachineProgressHelper.GetProgress(machine);
                if (!output.HasSpace(held)) { issue = null; return; }
                var speed = Speed();
                bool boosted = usingTurbo || EditorTurboCycle.IsBoosting(machine);
                bool paid = !boosted && machine.IsTag(ChargedDayTag) && machine.ReadTagInt(ChargedDayTag) == day;
                var step = EditorTuning.Plan(progress.Current, progress.Target, job.Workload, speed, paid, hasPower: false);
                if (step == EditNightStep.Invalid) { End("edit_invalid_job"); return; }
                if (step == EditNightStep.AlreadySpent) return;
                if (step == EditNightStep.Stalled) { ClearIssue(); issue = "no_progress"; return; }

                if (step == EditNightStep.PowerNeeded)
                {
                    if (!InputsMatch(job, held, ExpansionMod.ReadTape(held))) { End("edit_invalid_job"); return; }
                    if (!BraindanceMachinePower.CanPower(machine, battery) || !MachineHelper.TryDrawCyclePower(machine, battery))
                    {
                        issue = "no_power";
                        machine.EnableTag(MissingPowerTag, skipValidate: true);
                        return;
                    }
                    if (!boosted)
                        machine.ModifyTag(ChargedDayTag, tag => { tag.SetEnabled(true); tag.SetInt(day); }, skipValidate: true);
                    if (starting)
                    {
                        MachineProgressHelper.StartProgressTypeMachine(machine, job.Workload);
                        progress = MachineProgressHelper.GetProgress(machine);
                        if (progress.Current != 0 || progress.Target != job.Workload) { End("edit_invalid_job"); return; }
                    }
                    job = job.AdvanceNight();
                    StoreJob(job);
                    ClearIssue();
                    BraindanceMachineView.SyncEffectiveSpeed(machine, speed);
                    int before = progress.Current;
                    MachineProgressHelper.ContinueProgressTypeMachine(machine);
                    progress = MachineProgressHelper.GetProgress(machine);
                    MachineHelper.OnMachineActioned(machine, modules);
                    if (progress.Target != job.Workload || progress.Current < 0) { End("edit_invalid_job"); return; }
                    if (usingTurbo && progress.Current > before) turboAdvanced = true;
                    if (progress.Current < progress.Target) return;
                }

                var currentTape = ExpansionMod.ReadTape(held);
                if (!InputsMatch(job, held, currentTape))
                {
                    End("edit_invalid_job");
                    return;
                }
                var result = job.FinishWork(currentTape, progress.Current, progress.Target);
                if (result == null) { End("edit_invalid_job"); return; }
                // Same physical media; native price/content refresh is the existing edit presentation path.
                ExpansionMod.WriteTape(held, result);
                EjectCommitted(held);
            }
            finally
            {
                processing = false;
                Refresh();
            }
        }

        private void StoreJob(EditorJob job)
        {
            // A plan has no native progress update to refresh modifiedState before it is reopened.
            machine.ModifyTag(JobTag, tag => { tag.SetEnabled(true); tag.SetString(job.Encode()); }, skipValidate: false);
            if (!job.IsPlan) SetJobLocks(job);
        }

        private void SetJobLocks(EditorJob? job)
        {
            if (job?.IsPlan == true) job = null;
            workLocks.SetEditorInputs(job != null, job?.FromPanel != true || job.Uses(editChipSlot.childItem?.uniqueId ?? 0));
            if (AdvancedComputeModule.Bay(machine) is GameGridInventory compute)
            {
                if (job != null) compute.LockInv();
                else compute.UnlockInv();
            }
            for (int i = 1; i < chipSlots.Length; i++)
            {
                if (!(chipSlots[i].childItem is GameItem chip)) continue;
                if (job?.FromPanel == true && job.Uses(chip.uniqueId) && GeneralHelper.IsItemOwned(chip))
                    BraindanceWorkLocks.Lock(chip);
                else BraindanceWorkLocks.Release(chip);
            }
        }

        private void EjectCommitted(GameItem item)
        {
            BraindanceWorkLocks.Release(item);
            bool ejected = false;
            try { ejected = output.TryEject(item, workSlot); }
            finally { if (!ejected && ReferenceEquals(item.parentInventory, workSlot)) BraindanceWorkLocks.Lock(item); }
            if (ejected) End(null);
        }

        private void ClearIssue()
        {
            issue = null;
            if (machine.IsTag(MissingPowerTag)) machine.DisableTag(MissingPowerTag, skipValidate: true);
        }

        private void End(string? warning)
        {
            ClearIssue();
            issue = warning;
            machine.ModifyTag(JobTag, tag => { tag.SetString(""); tag.SetEnabled(false); }, skipValidate: true);
            MachineProgressHelper.FinishProgressTypeMachine(machine);
            SetJobLocks(null);
        }

        private void ApplyLabels()
        {
            machine.name = ExpansionMod.L("editor");
            machine.shortDescription = ExpansionMod.L("bd_machine_editor_desc");
        }

        private void OnLoad()
        {
            ApplyLabels();
            displayedSprite = null; // Restored items can retain an older visual key.
            BraindanceMachinePower.Restore(machine, modules, EditorTuning.BaseEnergy);
            RestoreJob();
            Refresh();
        }

        private void RestoreJob()
        {
            if (!machine.IsTag(JobTag)) return;
            var job = Active();
            bool invalid = job == null || workLocks.HasUnpaidInput();
            var tape = ExpansionMod.ReadTape(workSlot.childItem);
            bool blockedRental = job != null && Tape.GetEditStatus(tape, job.Operation) == EditStatus.ThirdPartyRental;
            bool resume = !invalid && !blockedRental && !job!.IsLegacyMaster && tape?.IsSurplusValueOriginal != true &&
                tape?.Content.Release == null && !job.CommittedTo(tape) && !output.HasCommitted(job.CommittedTo);
            if (resume && !job!.IsPlan) return;

            // Interrupted master and story disc jobs cannot run here. Leave both inputs and any
            // committed product exactly where they were saved, available for pickup.
            // Capture any native removal blocker restored before the machine callback.
            foreach (var slot in chipSlots)
                if (slot.childItem is GameItem chip && GeneralHelper.IsItemLocked(chip)) BraindanceWorkLocks.Lock(chip);
            if (workSlot.childItem is GameItem held && GeneralHelper.IsItemLocked(held)) BraindanceWorkLocks.Lock(held);
            if (resume)
            {
                // Earlier builds started native progress and locked inputs at confirmation.
                // A saved zero-night job has no paid work and remains an editable plan.
                SetJobLocks(null);
                MachineProgressHelper.FinishProgressTypeMachine(machine);
                if (InputsMatch(job!, workSlot.childItem, tape)) return;
                invalid = true;
            }
            End(blockedRental ? "rental_edit_third_party" : invalid ? "edit_invalid_job" : null);
        }

        private void Refresh()
        {
            if (processing) return; // The cycle refreshes once after ejection.
            var job = Active();
            // During decode the child slots attach one by one. RestoreJob handles
            // a pending plan only after the complete machine has been loaded.
            if (job?.IsPlan != true || !SaveManager.IsDecoding) SetJobLocks(job);
            if (job?.IsPlan == true && !SaveManager.IsDecoding &&
                !InputsMatch(job, workSlot.childItem, ExpansionMod.ReadTape(workSlot.childItem)))
            {
                End("edit_invalid_job");
                job = null;
            }
            output.RefreshSpace(ExpansionMod.Single(workSlot));
            if (machine.contentWindow != null)
            {
                bool advanced = PanelMode;
                bool show = (job == null || job.IsPlan) && advanced;
                openEditor.SetHidden(!show);
                if (show) openEditor.SetDisabled(!CanOpen(machine));
                chipView?.Refresh(machine.contentWindow, advanced);
            }
            BraindanceMachineView.SyncEffectiveSpeed(machine, Speed());
            var state = ReadDisplay(job);
            BraindanceMachineView.SyncSprite(machine, ref displayedSprite, SpriteKeys.Editor(
                true, state.UseWorkingSprite));
            SetDisplay(state.Ratio);
            BraindanceMachineView.UpdateWorkload(progressLayout, workloadLabel, state);
        }

        private MachineReadout ReadDisplay() => ReadDisplay(Active());

        private MachineReadout ReadDisplay(EditorJob? job)
        {
            if (workLocks.HasUnpaidInput())
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("bd_machine_unowned_input"));
            var chip = ExpansionMod.Single(editChipSlot);
            var held = ExpansionMod.Single(workSlot);
            var tape = ExpansionMod.ReadTape(held);
            var edit = job?.Operation ?? ExpansionMod.GetEditKind(chip);
            if (tape?.Content.Release == CinemaRelease.Gold)
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("cinema_gold_locked"), showLabelInPanel: true);
            if (tape?.Content.Release != null)
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("cinema_locked"));
            if (job != null && job.CommittedTo(tape))
                return new MachineReadout(MachineUiPhase.Paused, ExpansionMod.L("bd_machine_output_full"), job.Workload, job.Workload);
            if (tape?.IsSurplusValueOriginal == true)
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("sv_disc_no_edit"), showLabelInPanel: true);
            if (tape?.Role == TapeRole.Raw || edit == EditKind.RoughCut)
                return new MachineReadout(MachineUiPhase.Blocked,
                    ExpansionMod.L(tape?.Role == TapeRole.Raw ? "edit_requires_finished" : "rough_cut_edited"));
            if (job == null && PanelMode)
                return new MachineReadout(MachineUiPhase.Idle, ExpansionMod.L(tape == null ? "bd_machine_not_ready" : "editor_open"));
            // Hovering must never allocate a native item ID. An active job already identified its chips.
            if (Tape.GetEditStatus(tape, edit) == EditStatus.ThirdPartyRental)
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("rental_edit_third_party"), showLabelInPanel: true);
            if (job != null && !InputsMatch(job, held, tape))
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("edit_invalid_job"));

            if (job != null)
            {
                (int Current, int Target) p = job.IsPlan ? (0, job.Workload) : MachineProgressHelper.GetProgress(machine);
                if (p.Target != job.Workload || p.Current < 0)
                    return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("edit_invalid_job"));
                if (NeedsModules(job))
                    return new MachineReadout(MachineUiPhase.Paused,
                        ExpansionMod.L("editor_plan_modules", Math.Max(0, job.Count + 1 - AdvancedComputeModule.Count(machine))), p.Current, p.Target);
                if (output.Blocked)
                    return new MachineReadout(MachineUiPhase.Paused, ExpansionMod.L("bd_machine_output_full"), p.Current, p.Target);
                int speed = Speed();
                if (p.Current < p.Target)
                {
                    if (speed <= 0)
                        return new MachineReadout(MachineUiPhase.Paused, ExpansionMod.L("no_progress"), p.Current, p.Target);
                    if (!BraindanceMachinePower.CanPower(machine, battery))
                        return new MachineReadout(MachineUiPhase.Paused, ExpansionMod.L("no_power"), p.Current, p.Target);
                }
                int remaining = EditorTuning.Remaining(p.Current, p.Target, speed);
                if (job.IsPlan)
                    return new MachineReadout(MachineUiPhase.Ready, ExpansionMod.L("edit_overnight_ready", remaining), 0, p.Target);
                return new MachineReadout(MachineUiPhase.Running,
                    ExpansionMod.L("edit_overnight_progress", p.Current, p.Target, job.PoweredNights, remaining),
                    p.Current, p.Target, ExpansionMod.L("bd_machine_editor_working", remaining));
            }

            if (edit == EditKind.None && ProgrammableEditChip.IsChip(chip))
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("program_chip_select"), showLabelInPanel: true);
            var state = Tape.GetEditStatus(tape, edit);
            if (state == EditStatus.AlreadyApplied)
                return new MachineReadout(MachineUiPhase.Complete, ExpansionMod.L("edit_done_reusable"));
            if (state == EditStatus.NoNoise)
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("edit_no_noise"));
            if (state == EditStatus.MissingSourceTrait)
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("edit_chip_missing_source", ExpansionMod.L("content_" + ExpandedTraits.RequiredExtra(edit))));
            if (state == EditStatus.NoRental)
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("rental_edit_not_installed"));
            if (state == EditStatus.ConflictingAdvertising)
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("edit_ad_conflict"));
            if (state != EditStatus.Ready || tape == null)
                return new MachineReadout(MachineUiPhase.Idle, ExpansionMod.L("bd_machine_not_ready"));
            int target = EditorTuning.Workload(tape, edit);
            if (output.Blocked)
                return new MachineReadout(MachineUiPhase.Paused, ExpansionMod.L("bd_machine_output_full"), 0, target);
            int readySpeed = Speed();
            if (readySpeed <= 0)
                return new MachineReadout(MachineUiPhase.Paused, ExpansionMod.L("no_progress"), 0, target);
            if (!BraindanceMachinePower.CanPower(machine, battery))
                return new MachineReadout(MachineUiPhase.Paused, ExpansionMod.L("no_power"), 0, target);
            if (issue == "edit_invalid_job")
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L(issue));
            return new MachineReadout(MachineUiPhase.Ready,
                ExpansionMod.L("edit_overnight_ready", EditorTuning.Remaining(0, target, readySpeed)), 0, target);
        }

#if BRAINDANCE_QA
        // Read-only: do not allocate chip IDs or draw power.
        internal static string DescribeQaState(GameItem item)
        {
            var power = MachineHelper.GetSlot(item, 0) as GameSlotInventory;
            var chip = MachineHelper.GetSlot(item, 2) as GameSlotInventory;
            var work = MachineHelper.GetSlot(item, 3) as GameSlotInventory;
            var batteryItem = power == null ? null : ExpansionMod.Single(power);
            var chipItem = chip == null ? null : ExpansionMod.Single(chip);
            var held = work == null ? null : ExpansionMod.Single(work);
            var tape = ExpansionMod.ReadTape(held);
            var job = item.IsTag(JobTag) ? EditorJob.Read(item.ReadTagString(JobTag)) : null;
            var (current, target) = MachineProgressHelper.GetProgress(item);
            var last = item.IsTag(ChargedDayTag) ? item.ReadTagInt(ChargedDayTag).ToString() : "-";
            var canPower = batteryItem != null && power != null && MachineHelper.CanPower(item, power);
            return $"tape={tape?.Instance.ToString("N") ?? "-"} role={tape?.Role.ToString() ?? "-"} " +
                $"complexity={tape?.Complexity ?? 0} noise={tape?.Content.HasNoise} black={tape?.Content.IsBlack} " +
                $"mosaic={tape?.Content.IsMosaicked} edits={tape?.Content.Edits.ToString() ?? "-"} " +
                $"nativeContraband={(held != null && ContrabandHelper.IsContraband(held))} base={held?.unitBaseValue ?? 0} " +
                $"chip={ExpansionMod.GetEditKind(chipItem)} battery={batteryItem?.identifier ?? "-"} " +
                $"batteryEnergy={(batteryItem == null ? 0 : batteryItem.ReadTagInt(QaEditorFixture.EnergyTag))} canPower={canPower} " +
                $"powerStarved={item.IsTag(MissingPowerTag)} job={job?.Operation.ToString() ?? "none"} " +
                $"progress={current}/{target} paidNights={job?.PoweredNights ?? 0} lastChargedDay={last}";
        }
#endif

        private void SetDisplay(float ratio)
        {
            ratio = Math.Max(0f, Math.Min(1f, ratio));
            if (ratio != displayedProgress) { displayedProgress = ratio; bar.SetValue(ratio); }
        }
    }
}
