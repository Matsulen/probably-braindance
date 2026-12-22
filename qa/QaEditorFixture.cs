using System;

namespace BraindanceExpansion
{
    // Built only with -p:BraindanceQa=true. It never runs from loading a save or a normal gameplay hook.
    internal static class QaEditorFixture
    {
        private static bool running;
        private const string FixtureTag = "braindance_expansion.qa_overnight_fixture";
        internal const string EnergyTag = "power_source_item_energy";
        private const string NativeBatteryId = "energy_credit";

        internal static void Run(ModLog? log, EditKind operation)
        {
            if (running || log == null || !PlayerStore.HasInstance) return;
            running = true;
            try
            {
                log.Log($"[BD QA] {operation}: checked inventory fixture. Fresh test save only; no screen drag.");
                var root = EmporiumEntry.Instance?.invElement;
                Require(root != null, "Visible player backpack not available");
                if (root == null) return;

                var machine = NewInInventory(root, ExpansionMod.OvernightEditorId);
                var tape = NewInInventory(root, ExpansionMod.MasterId);
                var chip = NewInInventory(root, operation == EditKind.Mosaic
                    ? ExpansionMod.MosaicChipId : ExpansionMod.EditChipId);

                var chipSlot = MachineHelper.GetSlot(machine, 2);
                var workSlot = MachineHelper.GetSlot(machine, 3);
                Require(chipSlot is GameSlotInventory && workSlot is GameSlotInventory, "Missing editor slots");
                if (!(chipSlot is GameSlotInventory) || !(workSlot is GameSlotInventory)) return;

                var input = ExpansionMod.ReadTape(tape);
                Require(input?.Role == TapeRole.Raw && input.Content.HasNoise, "Wrong raw fixture");
                if (input == null) return;

                if (operation == EditKind.Mosaic)
                {
                    ExpansionMod.WriteTape(tape, Tape.Raw(input.Instance, input.Complexity, RecordingContent.TestBlack));
                    input = ExpansionMod.ReadTape(tape);
                    Require(input?.Content.IsBlack == true && ContrabandHelper.IsContraband(tape) &&
                        tape.unitBaseValue == TrialTuning.MasterValue + TrialTuning.FixtureSpecialPremium,
                        "Black fixture lacks expected native contraband tag or trial premium");
                    if (input == null) return;
                }

                input = Tape.Edit(input, EditKind.RoughCut, Guid.NewGuid()) ??
                    throw new InvalidOperationException("Fixture rough cut failed");
                ExpansionMod.WriteTape(tape, input);
                Require(ReferenceEquals(machine.parentInventory, root), "Editor left the visible backpack");
                CheckedInsert(chip, root, chipSlot, "chip");
                CheckedInsert(tape, root, workSlot, "finished disc");
                log.Log("[BD QA] Checked chip and tape slots accepted one unit each.");

                Require(ExpansionMod.ReadTape(tape)?.Encode() == input.Encode(), "Insertion edited the tape before night");
                string tapeId = input.Instance.ToString("N");
                // The item readers inspect modifiedState; refresh it after marking the QA fixture.
                machine.ModifyTag(FixtureTag, tag => { tag.SetEnabled(true); tag.SetString(tapeId); tag.SetInt((int)operation); }, skipValidate: false);
                Require(machine.IsTag(FixtureTag) && machine.ReadTagString(FixtureTag) == tapeId &&
                    machine.ReadTagInt(FixtureTag) == (int)operation, "QA marker did not validate into readable item state");
                log.Log($"[BD QA] READY {operation}: add a charged battery and end the day through the normal game. " +
                    $"Tape {input.Instance:N}, native chip ID {OvernightEditor.ChipId(chip)}. Rough cut only.");
            }
            catch (Exception ex)
            {
                log.Warning("[BD QA] STOP: " + ex.Message +
                    ". Only newly spawned fixtures may be present; no existing items were moved.");
            }
            finally { running = false; }
        }

        internal static void ChargeDenoise(ModLog? log)
        {
            if (running || log == null || !PlayerStore.HasInstance) return;
            running = true;
            try
            {
                var root = EmporiumEntry.Instance?.invElement;
                var owned = EmporiumEntry.Instance?.GetAllOwnedItems(false, true);
                if (root == null || owned == null) return;
                // Never add power to a regular editor or to the deliberately unpowered mosaic control.
                GameItem? fixture = null;
                GameSlotInventory? slot = null;
                foreach (var item in owned)
                {
                    if (item == null || item.identifier != ExpansionMod.OvernightEditorId) continue;
                    var chip = MachineHelper.GetSlot(item, 2) as GameSlotInventory;
                    var work = MachineHelper.GetSlot(item, 3) as GameSlotInventory;
                    var power = MachineHelper.GetSlot(item, 0) as GameSlotInventory;
                    var tape = work == null ? null : ExpansionMod.ReadTape(ExpansionMod.Single(work));
                    var chipKind = chip == null ? EditKind.None : ExpansionMod.GetEditKind(ExpansionMod.Single(chip));
                    bool inBackpack = ReferenceEquals(item.parentInventory, root);
                    bool isOwned = GeneralHelper.IsItemOwned(item);
                    bool marked = item.IsTag(FixtureTag);
                    int markerKind = item.ReadTagInt(FixtureTag);
                    bool sameTape = tape != null && tape.Instance.ToString("N") == item.ReadTagString(FixtureTag);
                    bool emptyPower = power != null && power.childItems.Count == 0;
                    log.Log($"[BD QA] CHARGE candidate backpack={inBackpack} owned={isOwned} marker={marked} " +
                        $"markerOp={markerKind} markerMatchesTape={sameTape} powerSlot={power != null} emptyPower={emptyPower} " +
                        $"chip={chipKind} tapeRole={tape?.Role.ToString() ?? "-"} noise={tape?.Content.HasNoise}");
                    if (!inBackpack || !isOwned || !marked || markerKind != (int)EditKind.Denoise ||
                        !emptyPower || chipKind != EditKind.Denoise || !sameTape ||
                        tape == null || tape.Role != TapeRole.Finished || !tape.Content.HasNoise) continue;
                    if (fixture != null) throw new InvalidOperationException("Multiple empty denoise QA fixtures; no power added");
                    fixture = item;
                    slot = power;
                }
                if (fixture == null || slot == null)
                {
                    log.Log("[BD QA] CHARGE skipped: no eligible marked empty denoise QA editor in visible backpack.");
                    return;
                }
                var nativeBattery = NewInInventory(root, NativeBatteryId);
                Require(nativeBattery.unitCount == 1 && nativeBattery.ReadTagInt(EnergyTag) >= 2 * EditorTuning.BaseEnergy,
                    "Native factory battery does not have enough initial charge for both test nights");
                Require(slot.childItems.Count == 0, "Fixture battery slot is no longer empty");
                CheckedInsert(nativeBattery, root, slot, "native fixture battery");
                Require(MachineHelper.CanPower(fixture, slot), "Native battery cannot power this editor");
                log.Log("[BD QA] CHARGED denoise fixture: " + OvernightEditor.DescribeQaState(fixture));
                log.Log("[BD QA] Mosaic fixtures remain unpowered. No day or charge was consumed by this command.");
            }
            catch (Exception ex)
            {
                log.Warning("[BD QA] CHARGE STOP: " + ex.Message + ". Only an explicitly marked QA denoise fixture/new battery may have changed.");
            }
            finally { running = false; }
        }

        internal static void Inspect(ModLog? log)
        {
            if (log == null || !PlayerStore.HasInstance) return;
            var owned = EmporiumEntry.Instance?.GetAllOwnedItems(false, true);
            if (owned == null) { log.Warning("[BD QA] No loaded player inventory to inspect."); return; }
            int found = 0;
            int day = StoreStation.Instance == null ? -1 : StoreStation.GetDayCounter();
            foreach (var item in owned)
            {
                if (item == null || item.identifier != ExpansionMod.OvernightEditorId) continue;
                log.Log($"[BD QA] INSPECT day={day} editor={++found}: " + OvernightEditor.DescribeQaState(item));
                if (found >= 4) break;
            }
            if (found == 0) log.Log($"[BD QA] INSPECT day={day}: no owned overnight editor.");
        }

        private static GameItem NewInInventory(GameInventory playerInventory, string id)
        {
            var item = ModHelper.SpawnItem(id);
            Require(item != null && item.identifier == id && item.parentInventory == null, "Fixture creation failed: " + id);
            if (item == null) throw new InvalidOperationException("Missing fixture: " + id);
            ModHelper.SetItemOwnerShip(item, true);
            Require(GeneralHelper.IsItemOwned(item) && GeneralHelper.MayPlayerInsertInto(playerInventory) &&
                playerInventory.MayHaveValidInventorySlot(item), "Visible backpack preflight rejected " + id);
            var slot = playerInventory.TryFindOneValidInventorySlot(item);
            Require(slot != null && ReferenceEquals(slot.inventory, playerInventory) && slot.targetItem == null &&
                slot.numTransfer >= 1, "No free visible backpack space for " + id);
            // Commit to the exact slot checked above; do not search a second inventory.
            if (slot == null) throw new InvalidOperationException("Missing checked backpack slot for " + id);
            Require(slot.TryAcceptOnce(1) == 1 && ReferenceEquals(item.parentInventory, playerInventory) &&
                GeneralHelper.IsItemOwned(item), "Checked insertion did not enter the visible backpack: " + id);
            return item;
        }

        private static void CheckedInsert(GameItem item, GameInventory source, GameInventory target, string label)
        {
            Require(ReferenceEquals(item.parentInventory, source) && GeneralHelper.IsItemOwned(item) && item.MayRemove() &&
                item.MaxNumRemove() >= 1 && GeneralHelper.MayPlayerInsertInto(target) &&
                target.MayHaveValidInventorySlot(item), "Native checked preflight rejected " + label);
            var slot = target.TryFindOneValidInventorySlot(item);
            Require(slot != null && ReferenceEquals(slot.inventory, target) && slot.targetItem == null &&
                slot.numTransfer >= 1, "No empty checked target for " + label);
            if (slot == null) throw new InvalidOperationException("Missing target slot for " + label);
            Require(slot.TryAcceptOnce(1) == 1 && ReferenceEquals(item.parentInventory, target),
                "Native transfer did not accept one unit of " + label);
        }

        private static void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }
    }
}
