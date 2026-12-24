using System;

namespace BraindanceExpansion
{
    internal sealed class Duplicator
    {
        private const string JobTag = "braindance_expansion.copy_job_v1";
        private const string LegacyStarterWornTag = "braindance_expansion.shop_worn_copier_v1";
        private const string PowerStarvedTag = "braindance_expansion.power_starved";
        internal const int QueueCapacity = BraindanceMachineOutput.AutomationRows;
        private readonly GameItem machine;
        private readonly GameSlotInventory battery = new GameSlotInventory();
        private readonly GameGridInventory modules = new GameGridInventory(MachineHelper.DEFAULT_MODULE_BAY_CONFIG, MachineHelper.DEFAULT_MODULE_BAY_WIDTH);
        private readonly GameSlotInventory sourceSlot = new GameSlotInventory(SpriteKeys.TapeWidth, SpriteKeys.TapeHeight);
        // SaveManager restores by storage node index. The former 2x1 slot and
        // all previous grid coordinates stay valid in the larger 2x5 inventory.
        private readonly GameGridInventory carrierSlot = new GameGridInventory(SpriteKeys.TapeWidth, QueueCapacity);
        private readonly MachineryProgressBar bar = new MachineryProgressBar(0f);
        private readonly MachineryText workloadLabel = BraindanceMachineView.CreateWorkloadLabel();
        private readonly MachineryStack progressLayout;
        private readonly BraindanceMachineOutput output = new BraindanceMachineOutput(QueueCapacity, allowIntake: true);
        private readonly BraindanceWorkLocks workLocks;
        private string? issue;
        private string? displayedSprite;
        private bool processing;
        private float displayedProgress = -1f;

        private Duplicator()
        {
            machine = ItemDirectory.CreateEmptyItem(ExpansionMod.MachineId);
            machine.name = ExpansionMod.L("machine");
            machine.SetSpriteAndShapeFromMod(ExpansionMod.Id, SpriteKeys.Copier(fullNativeFootprint: true));
            InventoryArt.SetNewFootprint(machine, SpriteKeys.CopierWidth, SpriteKeys.CopierHeight);
            EditorCommerce.ApplyPrice(machine, EditorCommerceRules.CopierPrice);
            machine.onLoaded += loaded => EditorCommerce.ApplyPrice(loaded, EditorCommerceRules.CopierPrice);
            machine.EnableTag(MachineHelper.STANDARD_MACHINE_TAG, skipValidate: true);

            SetDescription(machine);
            // Keep the battery, module, source, carrier, manual and output indices.
            var manual = BraindanceMachineManual.CreateSlot(BraindanceMachineManual.CopierId);
            progressLayout = MachineryStack.Vertical(bar, workloadLabel);
            var window = MachineHelper.CreateMachineryWindow(true,
                MachineHelper.PowerPanel(battery),
                MachineHelper.Panel(ExpansionMod.L("modules"), modules, "modules"),
                MachineHelper.Panel(ExpansionMod.L("source_slot"), sourceSlot, "master"),
                MachineHelper.Panel(ExpansionMod.L("bd_copy_blank_slot"), carrierSlot, "carrier"),
                MachineHelper.NotePanel(manual),
                MachineHelper.Panel(ExpansionMod.L("controls"), progressLayout, "controls"),
                output.Panel());
            machine.SetContentWindow(window);
            EditorBodyDrop.Bind(machine, sourceSlot, output.Grid);
            workLocks = new BraindanceWorkLocks(machine, sourceSlot, carrierSlot);
            BraindanceMachineOutput.SetPlaceholder(sourceSlot, "chip-b-theme-life-horizontal");
            BraindanceMachineManual.Bind(machine, window, manual, BraindanceMachineManual.CopierId);
            // An older save can already contain a copy in the source slot.
            // Keep it valid in place for recovery, but reject new insertions.
            sourceSlot.mayInventoryAddItemFunc = (inserted, inventory) =>
                GeneralHelper.IsItemOwned(inserted) && ExpansionMod.ReadTape(inserted) is Tape tape &&
                tape.Role == TapeRole.Finished && (tape.Source == Guid.Empty ||
                    (inventory is GameSlotInventory slot && ReferenceEquals(inserted, slot.childItem)));
            // Opt out of the native unrestricted hopper bypass, then admit only an
            // outlet. The normal grid API checks geometry and all other requirements.
            // Native hopper transfers use the same admission rule as manual input.
            carrierSlot.EnableTag(HopperHelper.NO_HOPPER_INVENTORY_TAG);
            carrierSlot.mayInventoryAddItemFunc = (inserted, inventory) =>
                GeneralHelper.IsItemOwned(inserted) && inserted.unitCount == 1 &&
                (HopperHelper.IsOutlet(inserted) ||
                 (!HopperHelper.IsHopper(inserted) && ExpansionMod.ReadTape(inserted) is Tape tape &&
                  (ReferenceEquals(inserted.parentInventory, carrierSlot)
                    ? tape.Role == TapeRole.Blank || tape.Role == TapeRole.Finished
                    : tape.Role == TapeRole.Blank &&
                      CountMedia() < QueueCapacity)));
            MachineHelper.SetupBatterySlot(battery, machine);
            MachineryHelper.InitMachinery(machine, TrialTuning.BaseEnergy, isTogglable: false);
            MachineProgressHelper.InitProgressTypeMachine(machine, TrialTuning.BaseSpeed, useDefaultTooltip: false);
            MachineHelper.SetupModuleBay(modules, machine, Refresh);
            MachineHelper.SetupCancelAction(machine, CanCancel, _ => { End(null); Refresh(); },
                () => ExpansionMod.L("bd_machine_cancel_stalled"));
            BraindanceMachineView.BindInputs(window, Refresh, battery, sourceSlot);
            carrierSlot.onSlotAddItemEndFunc += (_, __, ___) => Refresh();
            carrierSlot.onSlotRemoveItemEndFunc += (_, __, ___) => Refresh();
            output.BindChanges(Refresh);
            BraindanceMachineView.Bind(machine, ReadDisplay);
            machine.onLoaded += loaded => OnLoad();
            machine.onCycleEndSlotItemFunc += (owner, inventory, marker) => Cycle();
            Refresh();
        }

        internal static GameItem Create() => new Duplicator().machine;
        private CopyJob? Active() => CopyJob.Read(machine.ReadTagString(JobTag));
        private int Speed() => TrialTuning.Speed(
            machine.ReadTagInt(ModuleHelper.TOTAL_PERCENTAGE_PERFORMANCE_BONUS_INT),
            machine.ReadTagInt(ModuleHelper.TOTAL_PERCENTAGE_QUALITY_BONUS_INT));
        private static void SetDescription(GameItem item) => item.shortDescription = ExpansionMod.L("bd_machine_copier_desc");

        private int CountMedia()
        {
            int count = 0;
            foreach (var item in carrierSlot.childItems)
                if (!HopperHelper.IsHopper(item)) count++;
            return count;
        }

        private (GameItem? Item, Tape? Tape) Carrier(CopyJob? job)
        {
            // Native grid searches may reorder the list even on a hover. A paid
            // job is pinned to one physical disc until the product is ejected.
            foreach (var item in carrierSlot.childItems)
            {
                var tape = ExpansionMod.ReadTape(item);
                if (tape != null && (job == null ? tape.Role == TapeRole.Blank : tape.Instance == job.CarrierId))
                    return (item, tape);
            }
            return (null, null);
        }

        private bool CanCancel(GameItem item)
        {
            if (processing || !ReferenceEquals(item, machine) || !GeneralHelper.IsItemOwned(item) ||
                !machine.IsTag(JobTag) || Speed() > 0) return false;
            var job = Active();
            if (job == null) return false;
            var progress = MachineProgressHelper.GetProgress(machine);
            return progress.Item1 < job.Workload && !job.CommittedTo(Carrier(job).Tape) &&
                !output.HasCommitted(job.CommittedTo);
        }

        private void Cycle()
        {
            if (processing || !GeneralHelper.IsItemOwned(machine)) return;
            processing = true;
            try
            {
                if (workLocks.HasUnpaidInput())
                {
                    if (machine.IsTag(JobTag)) End("invalid_job");
                    return;
                }
                var original = ExpansionMod.Single(sourceSlot);
                var source = ExpansionMod.ReadTape(original);
                var job = Active();
                var (held, carrier) = Carrier(job);
                bool starting = job == null;
                if (starting)
                {
                    if (machine.IsTag(JobTag)) { End("invalid_job"); return; }
                    job = CopyJob.Start(Guid.NewGuid(), source, carrier);
                    if (job == null || held == null) { DiscardWarning(); return; }
                }
                else if (output.HasCommitted(job!.CommittedTo))
                {
                    End(null);
                    return;
                }
                else if (held != null && job.CommittedTo(carrier))
                {
                    EjectCommitted(held);
                    return;
                }

                if (job == null || held == null || !job.Matches(source, carrier))
                {
                    End("invalid_job");
                    return;
                }

                (int Current, int Target) progress = starting ? (0, job.Workload) : MachineProgressHelper.GetProgress(machine);
                if (progress.Target != job.Workload || progress.Current < 0)
                {
                    End("invalid_job");
                    return;
                }

                if (!output.HasSpace(held)) { issue = null; return; }
                if (progress.Current < progress.Target)
                {
                    var speed = Speed();
                    if (speed == 0)
                    {
                        issue = "no_progress";
                        machine.DisableTag(PowerStarvedTag, skipValidate: true);
                        return;
                    }
                    if (!BraindanceMachinePower.CanPower(machine, battery))
                    {
                        LowPower();
                        return;
                    }
                    if (!workLocks.StillOwns(original, held)) { End("invalid_job"); return; }
                    if (!MachineHelper.TryDrawCyclePower(machine, battery))
                    {
                        LowPower();
                        return;
                    }
                    if (starting)
                    {
                        MachineProgressHelper.StartProgressTypeMachine(machine, job.Workload);
                        progress = MachineProgressHelper.GetProgress(machine);
                        if (progress.Current != 0 || progress.Target != job.Workload) { End("invalid_job"); return; }
                        machine.ModifyTag(JobTag, tag => { tag.SetEnabled(true); tag.SetString(job.Encode()); }, skipValidate: true);
                        workLocks.SetCarrier(held);
                    }
                    DiscardWarning();
                    BraindanceMachineView.SyncEffectiveSpeed(machine, speed);
                    MachineProgressHelper.ContinueProgressTypeMachine(machine);
                    progress = MachineProgressHelper.GetProgress(machine);
                    MachineHelper.OnMachineActioned(machine, modules);
                    if (progress.Target != job.Workload || progress.Current < 0) { End("invalid_job"); return; }
                    if (progress.Current < progress.Target) return;
                }

                var copy = Tape.Finish(job, ExpansionMod.ReadTape(ExpansionMod.Single(sourceSlot)), ExpansionMod.ReadTape(held));
                if (copy == null || !workLocks.StillOwns(original, held))
                {
                    End("invalid_job");
                    return;
                }
                ExpansionMod.WriteTape(held, copy);
                if(ShellArt.Supports(copy)) ShellArt.Apply(held, ShellArt.Read(original));
                EjectCommitted(held);
            }
            finally
            {
                processing = false;
                Refresh();
            }
        }

        private void EjectCommitted(GameItem item)
        {
            BraindanceWorkLocks.Release(item);
            bool ejected = false;
            try { ejected = output.TryEject(item, carrierSlot); }
            finally { if (!ejected && ReferenceEquals(item.parentInventory, carrierSlot)) BraindanceWorkLocks.Lock(item); }
            if (ejected) End(null);
        }

        private void DiscardWarning()
        {
            issue = null;
            if (machine.IsTag(PowerStarvedTag)) machine.DisableTag(PowerStarvedTag, skipValidate: true);
        }

        private void LowPower()
        {
            issue = "no_power";
            machine.EnableTag(PowerStarvedTag, skipValidate: true);
        }

        private void End(string? reason)
        {
            DiscardWarning();
            issue = reason;
            machine.ModifyTag(JobTag, tag => { tag.SetString(""); tag.SetEnabled(false); }, skipValidate: true);
            MachineProgressHelper.FinishProgressTypeMachine(machine);
            workLocks.SetActive(false);
        }

        private void OnLoad()
        {
            machine.name = ExpansionMod.L("machine");
            // Migrate only the affected former starter copiers; normal machines are unchanged.
            if (machine.IsTag(LegacyStarterWornTag))
            {
                if (!ItemFeatureHelper.IsShabby(machine)) ItemFeatureHelper.SetShabby(machine);
                machine.DisableTag(LegacyStarterWornTag, skipValidate: true);
            }
            SetDescription(machine);
            machine.RemoveGameItemType(TypeHelper.LOWTECH);
            machine.DisableTag(ExpansionMod.CategoryTag, skipValidate: true);
            BraindanceMachinePower.Restore(machine, modules, TrialTuning.BaseEnergy);
            displayedSprite = null; // Restored items can retain an older visual key.
            if (machine.IsTag(JobTag))
            {
                var job = Active();
                if (job == null || workLocks.HasUnpaidInput()) End("invalid_job");
                else if (ExpansionMod.ReadTape(sourceSlot.childItem)?.IsCopyProtected == true &&
                    !job.CommittedTo(Carrier(job).Tape))
                {
                    // Restore the saved removal delegates before releasing unfinished work.
                    workLocks.SetCarrier(Carrier(job).Item);
                    End(null);
                }
            }
            Refresh();
        }

        private void ShowProgress(float value)
        {
            value = Math.Max(0f, Math.Min(1f, value));
            if (displayedProgress == value) return;
            displayedProgress = value;
            bar.SetValue(value);
        }

        private void Refresh()
        {
            if (processing) return; // The cycle refreshes once after ejection.
            var job = Active();
            var carrier = Carrier(job);
            // UncheckedAccept can restore the source (and reserve blanks) first.
            // Retain the saved source and module locks until the pinned blank
            // arrives. OnLoad rechecks the full graph, including a missing blank.
            if (job != null && carrier.Item == null && SaveManager.IsDecoding)
            {
                workLocks.SetActive(true);
                return;
            }
            workLocks.SetCarrier(job == null ? null : carrier.Item);
            output.RefreshSpace(carrier.Item);
            BraindanceMachineView.SyncEffectiveSpeed(machine, Speed());
            var state = ReadDisplay(job, carrier.Tape);
            BraindanceMachineView.SyncSprite(machine, ref displayedSprite, SpriteKeys.Copier(
                true, state.UseWorkingSprite));
            ShowProgress(state.Ratio);
            BraindanceMachineView.UpdateWorkload(progressLayout, workloadLabel, state);
        }

        private MachineReadout ReadDisplay()
        {
            var job = Active();
            return ReadDisplay(job, Carrier(job).Tape);
        }

        private MachineReadout ReadDisplay(CopyJob? job, Tape? carrier)
        {
            if (workLocks.HasUnpaidInput())
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("bd_machine_unowned_input"));
            var source = ExpansionMod.ReadTape(ExpansionMod.Single(sourceSlot));
            if (job != null && job.CommittedTo(carrier))
                return new MachineReadout(MachineUiPhase.Paused, ExpansionMod.L("bd_machine_output_full"), job.Workload, job.Workload);
            if (source?.IsCopyProtected == true)
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("sv_disc_no_copy"), showLabelInPanel: true);
            if (job == null && source?.Role == TapeRole.Finished && source.Source != Guid.Empty)
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("bd_copy_original_only"));
            if (job == null && carrier == null && carrierSlot.childItems.Exists(item => ExpansionMod.ReadTape(item)?.Role == TapeRole.Finished))
                return new MachineReadout(MachineUiPhase.Complete, ExpansionMod.L("take_copy"));
            if (job != null && !job.Matches(source, carrier))
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("invalid_job"));
            if (source?.Role != TapeRole.Finished || carrier?.Role != TapeRole.Blank)
                return new MachineReadout(MachineUiPhase.Idle, ExpansionMod.L("bd_machine_not_ready"));

            (int Current, int Target) progress = job == null ? (0, TrialTuning.Workload(source)) : MachineProgressHelper.GetProgress(machine);
            if (job != null && (progress.Target != job.Workload || progress.Current < 0))
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L("invalid_job"));
            if (output.Blocked)
                return new MachineReadout(MachineUiPhase.Paused, ExpansionMod.L("bd_machine_output_full"), progress.Current, progress.Target);
            if (job == null || progress.Current < progress.Target)
            {
                if (Speed() <= 0)
                    return new MachineReadout(MachineUiPhase.Paused, ExpansionMod.L("no_progress"), progress.Current, progress.Target);
                if (!BraindanceMachinePower.CanPower(machine, battery))
                    return new MachineReadout(MachineUiPhase.Paused, ExpansionMod.L("no_power"), progress.Current, progress.Target);
            }

            if (job != null)
                return new MachineReadout(MachineUiPhase.Running, ExpansionMod.L("working", progress.Current, progress.Target),
                    progress.Current, progress.Target, ExpansionMod.L("bd_machine_copier_working"));
            if (issue == "invalid_job")
                return new MachineReadout(MachineUiPhase.Blocked, ExpansionMod.L(issue));
            return new MachineReadout(MachineUiPhase.Ready, ExpansionMod.L("ready"), progress.Current, progress.Target);
        }
    }
}
