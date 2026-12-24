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
        private readonly GameSlotInventory editChipSlot = new GameSlotInventory(ProgrammableEditChip.Width, ProgrammableEditChip.Height);
        private readonly GameSlotInventory workSlot = new GameSlotInventory(SpriteKeys.TapeWidth, SpriteKeys.TapeHeight);
        private readonly MachineryProgressBar bar = new MachineryProgressBar(0f);
        private readonly MachineryText workloadLabel = BraindanceMachineView.CreateWorkloadLabel();
        private readonly MachineryStack progressLayout;
        private readonly BraindanceMachineOutput output = new BraindanceMachineOutput(BraindanceMachineOutput.AutomationRows, allowIntake: true);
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
            machine.name = ExpansionMod.L("editor");
            EditorCommerce.ApplyPrice(machine, EditorCommerceRules.EditorPrice);
            machine.onLoaded += loaded => EditorCommerce.ApplyPrice(loaded, EditorCommerceRules.EditorPrice);
            machine.SetSpriteAndShapeFromMod(ExpansionMod.Id, SpriteKeys.Editor(fullNativeFootprint: true));
            InventoryArt.SetNewFootprint(machine, SpriteKeys.EditorWidth, SpriteKeys.EditorHeight);
            machine.EnableTag(MachineHelper.STANDARD_MACHINE_TAG, skipValidate: true);

            SetDescription(machine);
            // Keep power/modules/chip/work in the old indexes; append only the new manual storage.
            var manual = BraindanceMachineManual.CreateSlot(BraindanceMachineManual.EditorId);
            progressLayout = MachineryStack.Vertical(bar, workloadLabel);
            var window = MachineHelper.CreateMachineryWindow(true,
                MachineHelper.PowerPanel(battery),
                MachineHelper.Panel(ExpansionMod.L("modules"), modules, "modules"),
                MachineHelper.Panel(ExpansionMod.L("edit_chip_slot"), editChipSlot, "edit_chip"),
                MachineHelper.Panel(ExpansionMod.L("edit_work_slot"), workSlot, "work"),
                MachineHelper.NotePanel(manual),
                MachineHelper.Panel(ExpansionMod.L("editor_overnight_controls"), progressLayout, "controls"),
                output.Panel());
            machine.SetContentWindow(window);
            EditorBodyDrop.Bind(machine, workSlot, output.Grid);
            workLocks = new BraindanceWorkLocks(machine, editChipSlot, workSlot);
            BraindanceMachineOutput.SetPlaceholder(workSlot, "chip-b-horizontal");
            BraindanceMachineOutput.SetPlaceholder(editChipSlot, SpriteKeys.PremiumChipSprite);
            BraindanceMachineManual.Bind(machine, window, manual, BraindanceMachineManual.EditorId);
            editChipSlot.mayInventoryAddItemFunc = (item, inventory) =>
                item.unitCount == 1 && GeneralHelper.IsItemOwned(item) &&
                (ProgrammableEditChip.IsChip(item) || IsEditingChip(item) || (item.identifier == EditorCommerceRules.RoughCutChipId && IsResident(item, inventory)));
            workSlot.mayInventoryAddItemFunc = (item, inventory) =>
                GeneralHelper.IsItemOwned(item) && ExpansionMod.ReadTape(item) is Tape tape &&
                (tape.Role == TapeRole.Finished || (tape.Role == TapeRole.Raw && IsResident(item, inventory)));
            MachineHelper.SetupBatterySlot(battery, machine);
            MachineryHelper.InitMachinery(machine, EditorTuning.BaseEnergy, isTogglable: false);
            MachineProgressHelper.InitProgressTypeMachine(machine, EditorTuning.BaseSpeed, useDefaultTooltip: false);
            MachineHelper.SetupModuleBay(modules, machine, Refresh);
            MachineHelper.SetupCancelAction(machine, CanCancel, _ => { End(null); Refresh(); },
                () => ExpansionMod.L("bd_machine_cancel_stalled"));
            BraindanceMachineView.BindInputs(window, Refresh, battery, editChipSlot, workSlot);
            output.BindChanges(Refresh);
            BraindanceMachineView.Bind(machine, ReadDisplay);
            machine.onLoaded += _ => OnLoad();
            machine.onCycleEndSlotItemFunc += (owner, inventory, marker) => Cycle();
            BindTurbo(this);
            Refresh();
        }

        internal static GameItem Create() => new OvernightEditor().machine;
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
        private int Speed() => EditorTuning.Speed(
            machine.ReadTagInt(ModuleHelper.TOTAL_PERCENTAGE_PERFORMANCE_BONUS_INT),
            machine.ReadTagInt(ModuleHelper.TOTAL_PERCENTAGE_QUALITY_BONUS_INT));

        private bool CanCancel(GameItem item)
        {
            if (processing || !ReferenceEquals(item, machine) || !GeneralHelper.IsItemOwned(item) ||
                !machine.IsTag(JobTag) || Speed() > 0) return false;
            var job = Active();
            if (job == null) return false;
            var progress = MachineProgressHelper.GetProgress(machine);
            return progress.Item1 < job.Workload && !job.CommittedTo(ExpansionMod.ReadTape(workSlot.childItem)) &&
                !output.HasCommitted(job.CommittedTo);
        }

        internal static void BindTurbo(OvernightEditor editor) => Editors.Add(editor.machine, editor);

        private static OvernightEditor? Host(GameItem chip)
        {
            var owner = GraphUtils.FindParentType<GameItem>(chip);
            return owner != null && Editors.TryGetValue(owner, out var editor) &&
                ReferenceEquals(editor.editChipSlot.childItem, chip) ? editor : null;
        }

        internal static bool ProgramLocked(GameItem chip)
        {
            var editor = Host(chip);
            return editor != null && (editor.processing || editor.usingTurbo || editor.machine.IsTag(JobTag));
        }

        internal static void ProgramChanged(GameItem chip) => Host(chip)?.Refresh();

        internal static bool CanUseTurbo(GameItem target) =>
            Editors.TryGetValue(target, out var editor) && editor.CanAdvanceNow();

        private bool CanAdvanceNow()
        {
            if (processing || usingTurbo || StoreStation.Instance == null || StoreStation.GetDayCounter() < 0 ||
                !workLocks.StillOwns(editChipSlot.childItem, workSlot.childItem)) return false;
            var job = Active();
            if (job == null && machine.IsTag(JobTag)) return false;
            var state = ReadDisplay(job);
            return state.Phase == MachineUiPhase.Ready || state.UseWorkingSprite;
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
                var chip = ExpansionMod.Single(editChipSlot);
                var held = ExpansionMod.Single(workSlot);
                var edit = ExpansionMod.GetEditKind(chip);
                int id = ChipId(chip);
                var tape = ExpansionMod.ReadTape(held);
                var job = Active();
                bool starting = job == null;
                if (starting)
                {
                    if (machine.IsTag(JobTag)) { End("edit_invalid_job"); return; }
                    job = EditorJob.Start(Guid.NewGuid(), tape, id, edit);
                    if (job == null || held == null || chip == null) { ClearIssue(); return; }
                }
                else if (job!.IsLegacyMaster || output.HasCommitted(job.CommittedTo))
                {
                    End(null);
                    return;
                }
                else if (held != null && job.CommittedTo(tape))
                {
                    EjectCommitted(held);
                    return;
                }

                if (job == null || held == null || chip == null || !job.Matches(tape, id, edit))
                {
                    End("edit_invalid_job");
                    return;
                }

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
                    // Both exact slots and unchanged physical inputs must be verified before native billing.
                    if (!workLocks.StillOwns(chip, held)) { End("edit_invalid_job"); return; }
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

                var currentChip = ExpansionMod.Single(editChipSlot);
                var currentTape = ExpansionMod.Single(workSlot);
                if (!ReferenceEquals(chip, currentChip) || !ReferenceEquals(held, currentTape) || !workLocks.StillOwns(chip, held))
                {
                    End("edit_invalid_job");
                    return;
                }
                var result = job.Finish(ExpansionMod.ReadTape(currentTape), ChipId(currentChip),
                    ExpansionMod.GetEditKind(currentChip), progress.Current, progress.Target);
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
            machine.ModifyTag(JobTag, tag => { tag.SetEnabled(true); tag.SetString(job.Encode()); }, skipValidate: true);
            workLocks.SetActive(true);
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
            workLocks.SetActive(false);
        }

        private static void SetDescription(GameItem item) => item.shortDescription = ExpansionMod.L("bd_machine_editor_desc");

        private void OnLoad()
        {
            SetDescription(machine);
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
            if (!invalid && !blockedRental && !job!.IsLegacyMaster && tape?.IsSurplusValueOriginal != true && tape?.Content.Release == null &&
                !job.CommittedTo(tape) && !output.HasCommitted(job.CommittedTo)) return;

            // Interrupted master and story disc jobs cannot run here. Leave both inputs and any
            // committed product exactly where they were saved, available for pickup.
            // Capture any native removal blocker restored before the machine callback.
            if (editChipSlot.childItem is GameItem chip && GeneralHelper.IsItemLocked(chip)) BraindanceWorkLocks.Lock(chip);
            if (workSlot.childItem is GameItem held && GeneralHelper.IsItemLocked(held)) BraindanceWorkLocks.Lock(held);
            End(blockedRental ? "rental_edit_third_party" : invalid ? "edit_invalid_job" : null);
        }

        private void Refresh()
        {
            if (processing) return; // The cycle refreshes once after ejection.
            var job = Active();
            workLocks.SetActive(job != null);
            output.RefreshSpace(ExpansionMod.Single(workSlot));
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
            var tape = ExpansionMod.ReadTape(ExpansionMod.Single(workSlot));
            var edit = ExpansionMod.GetEditKind(chip);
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
            // Hovering must never allocate a native item ID. An active job already identified this chip.
            if (Tape.GetEditStatus(tape, edit) == EditStatus.ThirdPartyRental)
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("rental_edit_third_party"), showLabelInPanel: true);
            if (job != null && !job.Matches(tape, chip?.uniqueId ?? 0, edit))
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("edit_invalid_job"));

            if (job != null)
            {
                (int Current, int Target) p = MachineProgressHelper.GetProgress(machine);
                if (p.Target != job.Workload || p.Current < 0)
                    return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("edit_invalid_job"));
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
