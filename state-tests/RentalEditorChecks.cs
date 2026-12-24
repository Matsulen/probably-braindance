using BraindanceExpansion;

internal static class RentalEditorChecks
{
    internal static void Run(Action<bool, string> check)
    {
        int falseLabelTotal = RentalRules.AddFalseLabelSale(0, 100);
        check(RentalRules.SplitFalseLabelSales(falseLabelTotal) == (0, 100) &&
            RentalRules.SplitFalseLabelSales(299) == (0, 299) &&
            RentalRules.SplitFalseLabelSales(300) == (1, 0) &&
            RentalRules.SplitFalseLabelSales(RentalRules.AddFalseLabelSale(falseLabelTotal, 562)) == (2, 62) &&
            RentalRules.SplitFalseLabelSales(62) == (0, 62) &&
            RentalRules.AddFalseLabelSale(int.MaxValue - 1, 100) == int.MaxValue,
            "false labels accrue independently in 300-credit steps and keep only the uncharged remainder");
        var options = new[] {EditKind.Rental, EditKind.TrackedRental, EditKind.RemoveRental};
        var catalog = EditorCommerceRules.RegisteredChips.Where(c => options.Contains(c.Edit)).ToArray();
        check(catalog.Length == 3 && catalog.Select(c => c.Id).Distinct().Count() == 3 &&
            catalog.Single(p => p.Edit == EditKind.Rental).Price == 100 &&
            catalog.Single(p => p.Edit == EditKind.TrackedRental).Price == 500 &&
            catalog.Single(p => p.Edit == EditKind.RemoveRental).Price == 500 &&
            catalog.All(p => EditorCommerceRules.NormalChips.Contains(p) && !p.IsAdvertising),
            "all three individually priced implants/remover are ordinary reusable editor stock");
        foreach (var catalogued in new[] {false, true})
        {
            var c = RecordingContent.Read("dream", "single-pov", "noise", EditKind.None, true, true,
                catalogued ? 800 : (int?)null, catalogued ? 3 : 1)!;
            var raw = Tape.Raw(Guid.NewGuid(), 3, c);
            var finished = Tape.Edit(raw, EditKind.RoughCut, Guid.NewGuid())!;
            var blank = Tape.Blank(Guid.NewGuid());
            check(Tape.Read(finished.Encode())!.Content.Rental == RentalMode.None &&
                finished.Encode().StartsWith(catalogued ? "4|" : "3|") &&
                options.All(op => Tape.GetEditStatus(blank, op) == EditStatus.MissingTape) &&
                options.All(op => RecordingContent.IsEditorOperation(op) && !RecordingContent.IsSingleEdit(op)),
                "ordinary media stays backward-compatible; blank disks and content-edit bits cannot hold an implant");

            var standard = Tape.Edit(finished, EditKind.Rental, Guid.NewGuid())!;
            var tracked = Tape.Edit(standard, EditKind.TrackedRental, Guid.NewGuid())!;
            var restored = Tape.Read(tracked.Encode())!;
            check(options.All(op => Tape.GetEditStatus(raw, op) == EditStatus.RequiresFinished &&
                Tape.Edit(raw, op, Guid.NewGuid()) == null && EditorJob.Start(Guid.NewGuid(), raw, 57, op) == null),
                "install, upgrade and removal all require a finished tape even on older masters");
            check(standard.Content.IsRental && standard.Content.Rental == RentalMode.Standard &&
                restored.Content.Rental == RentalMode.Tracked && restored.Instance == finished.Instance &&
                restored.Content.Edits == finished.Content.Edits && restored.Content.IsBlack &&
                restored.Content.HasNoise && restored.Content.OriginalContrabandLevel == c.OriginalContrabandLevel &&
                restored.Content.RecordedPrimaryBase == c.RecordedPrimaryBase && restored.Encode() == tracked.Encode(),
                "installing and upgrading a rental implant on a rough cut preserves the recording fields");
            check(Tape.Edit(standard, EditKind.Rental, Guid.NewGuid()) == null &&
                Tape.Edit(tracked, EditKind.Rental, Guid.NewGuid()) == null &&
                Tape.Edit(tracked, EditKind.TrackedRental, Guid.NewGuid()) == null &&
                Tape.GetEditStatus(finished, EditKind.RemoveRental) == EditStatus.NoRental &&
                Tape.Edit(tracked, EditKind.Mosaic, Guid.NewGuid())!.Content.Rental == RentalMode.Tracked,
                "implants do not stack; basic implant cannot downgrade a tracker; ordinary edits preserve the tracker");
            var copying = CopyJob.Start(Guid.NewGuid(), tracked, blank)!;
            var duplicate = Tape.Finish(copying, tracked, blank)!;
            check(duplicate.Instance == blank.Instance && duplicate.Instance != tracked.Instance &&
                duplicate.Revision == tracked.Revision && Tape.Read(duplicate.Encode())!.Content.Rental == RentalMode.Tracked,
                "a copy reproduces the rental mode on a distinct physical item and has no contract field");

            var standardRemoval = EditorJob.Start(Guid.NewGuid(), standard, 57, EditKind.RemoveRental)!;
            var remove = EditorJob.Start(Guid.NewGuid(), tracked, 57, EditKind.RemoveRental)!;
            var resumed = EditorJob.Read(remove.AdvanceNight().Encode())!;
            var output = resumed.Finish(tracked, 57, EditKind.RemoveRental, resumed.Workload, resumed.Workload)!;
            check(standardRemoval.Workload == EditorTuning.Workload(standard,EditKind.RemoveRental) &&
                remove.Workload == standardRemoval.Workload * EditorTuning.TrackedRemovalWorkMultiplier &&
                remove.Workload > standardRemoval.Workload && resumed.Workload == remove.Workload &&
                !resumed.Matches(tracked, 58, EditKind.RemoveRental) && !resumed.Matches(standard, 57, EditKind.RemoveRental) &&
                resumed.Finish(tracked, 57, EditKind.RemoveRental, resumed.Workload-1, resumed.Workload) == null &&
                resumed.CommittedTo(output) && !resumed.CommittedTo(tracked) && output.Instance == tracked.Instance &&
                !output.Content.IsRental && output.Content.Edits == finished.Content.Edits &&
                Tape.Read(output.Encode())!.Content.Rental == RentalMode.None,
                "removal restores only rental state; paid tracked work is longer, saveable, exact-input and idempotent");
            foreach (var operation in new[] {EditKind.Rental, EditKind.TrackedRental})
            {
                var job = EditorJob.Start(Guid.NewGuid(), finished, 201, operation)!;
                var paid = EditorJob.Read(job.AdvanceNight().Encode())!;
                var edited = paid.Finish(finished, 201, operation, paid.Workload, paid.Workload)!;
                check(paid.CommittedTo(Tape.Read(edited.Encode())) && !paid.CommittedTo(finished) &&
                    job.Workload == standardRemoval.Workload, "install job persists and recognizes its exact commit");
            }
            var fields = tracked.Encode().Split('|');
            fields[16] = "3";
            check(Tape.Read(string.Join("|", fields)) == null &&
                Tape.Read(tracked.Encode() + "|foreign-contract") == null &&
                RecordingContent.Read("dream", "", "", EditKind.None, false, false, rental: (RentalMode)99) == null,
                "reject unknown modes, contract fields and malformed saved rental payloads");

            var thirdParty = standard.AsThirdPartyRental()!;
            var upgraded = tracked.AsThirdPartyRental()!;
            check(Tape.GetEditStatus(thirdParty, EditKind.TrackedRental) == EditStatus.ThirdPartyRental &&
                Tape.Edit(thirdParty, EditKind.TrackedRental, Guid.NewGuid()) == null &&
                Tape.Edit(upgraded, EditKind.Rental, Guid.NewGuid()) == null &&
                EditorJob.Start(Guid.NewGuid(), thirdParty, 57, EditKind.TrackedRental) == null,
                "third-party implants cannot be changed until explicitly removed");
            var denoised = Tape.Edit(upgraded, EditKind.Denoise, Guid.NewGuid())!;
            var copiedVendorTape = Tape.Finish(CopyJob.Start(Guid.NewGuid(), denoised, blank)!, denoised, blank)!;
            check(plainShopTape(standard) && plainShopTape(tracked) &&
                raw.AsThirdPartyRental() == null && blank.AsThirdPartyRental() == null && finished.AsThirdPartyRental() == null &&
                thirdParty.Content.RentalThirdParty && thirdParty.Instance == standard.Instance &&
                thirdParty.Revision == standard.Revision && thirdParty.AsThirdPartyRental() == thirdParty &&
                thirdParty.Encode().StartsWith("6|") && Tape.Read(thirdParty.Encode())?.Content.RentalThirdParty == true,
                "supplier provenance is explicit, idempotent, backwards-compatible and only allowed on rental tapes");
            check(upgraded.Content.RentalThirdParty && denoised.Content.RentalThirdParty &&
                copiedVendorTape.Instance == blank.Instance && Tape.Read(copiedVendorTape.Encode())?.Content.RentalThirdParty == true,
                "legacy tracked implants, editing any other content and copying all preserve supplier ownership");
            var cleaned = Tape.Edit(copiedVendorTape, EditKind.RemoveRental, Guid.NewGuid())!;
            var newlyOwnedRental = Tape.Edit(cleaned, EditKind.Rental, Guid.NewGuid())!;
            check(!cleaned.Content.IsRental && !cleaned.Content.RentalThirdParty && plainShopTape(newlyOwnedRental),
                "only removing the implant clears provenance; newly installing on cleaned media permits a new shop rental");
            static bool Eligible(Tape t) => RentalRules.CanStartLease(t.Content.IsRental, t.Content.RentalThirdParty);
            check(new[] { standard, tracked, duplicate, newlyOwnedRental }.All(Eligible) &&
                !new[] { finished, thirdParty, upgraded, denoised, copiedVendorTape, cleaned }.Any(Eligible),
                "new shop leases require the shop's own implant, including after copying and tracking upgrades");
            check(Tape.Read(thirdParty.Encode()[..^1] + "0") == null &&
                RecordingContent.Read("dream", "", "", EditKind.None, false, false, rentalThirdParty: true) == null,
                "reject missing or invalid implant provenance states");
        }
    }

    private static bool plainShopTape(Tape tape) => tape.Content.IsRental && !tape.Content.RentalThirdParty &&
        tape.Encode().StartsWith("5|") && Tape.Read(tape.Encode())?.Content.RentalThirdParty == false;
}
