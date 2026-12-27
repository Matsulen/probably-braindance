using System;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    [Flags]
    internal enum EditKind : uint
    {
        None = 0, Denoise = 1, Mosaic = 2, Stabilization = 4, Dolby = 8, PremiumEdit = 16,
        ExplicitAdvertising = 32, HiddenAdvertising = 64,
        // The four operation constants below do not persist in a recording.
        RoughCut = 128, Rental = 256, TrackedRental = 512, RemoveRental = 1024,
        BiancaStyle = 2048,
        ColorCorrection = 1u << 12,
        ShadowEnhancement = 1u << 13,
        HighlightControl = 1u << 14,
        FrameInterpolation = 1u << 15,
        SlowMotion = 1u << 16,
        FastCut = 1u << 17,
        Replay = 1u << 18,
        SeamlessLoop = 1u << 19,
        MultiAngle = 1u << 20,
        FootageRepair = 1u << 21,
        BreathSuppression = 1u << 22,
        DialogueEnhancement = 1u << 23,
        DirectionalAudio = 1u << 24,
        OriginalScore = 1u << 25,
        HapticBoost = 1u << 26,
        PainReduction = 1u << 27,
        VertigoSuppression = 1u << 28,
        EmotionAmplification = 1u << 29,
        VoiceMasking = 1u << 30,
        SensoryRemapping = 1u << 31
    }

    internal enum RentalMode { None = 0, Standard = 1, Tracked = 2 }
    internal enum EditStatus { Ready, MissingTape, NoNoise, AlreadyApplied, ConflictingAdvertising, RequiresRaw, NoRental, MissingSourceTrait, RequiresFinished, ReadOnly, ThirdPartyRental }

    // Single source for supplemental recordings and chip effects. Enum bits are append-only.
    internal static class ExpandedTraits
    {
        internal static readonly (string Id, int Value)[] Extras =
        {
            ("zero-gravity", 200),
            ("eva", 225),
            ("high-speed-chase", 125),
            ("free-fall", 150),
            ("crowd-cheering", 50),
            ("infrared-vision", 75),
            ("empathic-link", 100),
            ("magnetoreception", 125),
            ("rare-cyberware", 250),
            ("twin-pulse", 75),
            ("echolocation", 50),
            ("real-pain", 225),
            ("tactile-feedback", 175),
            ("temperature-sensation", 100),
            ("taste-data", 200),
            ("adrenaline", 150),
            ("deep-relaxation", 75),
            ("vertigo", 100),
            ("restricted-breathing", 125),
            ("memory-gap", 175),
        };
        internal static readonly (EditKind Kind, string Slug, int Value, string? Required)[] Edits =
        {
            (EditKind.ColorCorrection, "color_correction", 50, null),
            (EditKind.ShadowEnhancement, "shadow_enhancement", 75, null),
            (EditKind.HighlightControl, "highlight_control", 75, null),
            (EditKind.FrameInterpolation, "frame_interpolation", 125, null),
            (EditKind.SlowMotion, "slow_motion", 100, null),
            (EditKind.FastCut, "fast_cut", 50, null),
            (EditKind.Replay, "replay", 100, null),
            (EditKind.SeamlessLoop, "seamless_loop", 125, null),
            (EditKind.MultiAngle, "multi_angle", 200, null),
            (EditKind.FootageRepair, "footage_repair", 175, null),
            (EditKind.BreathSuppression, "breath_suppression", 75, null),
            (EditKind.DialogueEnhancement, "dialogue_enhancement", 125, null),
            (EditKind.DirectionalAudio, "directional_audio", 150, null),
            (EditKind.OriginalScore, "original_score", 150, null),
            (EditKind.HapticBoost, "haptic_boost", 225, null),
            (EditKind.PainReduction, "pain_reduction", 200, "real-pain"),
            (EditKind.VertigoSuppression, "vertigo_suppression", 175, "vertigo"),
            (EditKind.EmotionAmplification, "emotion_amplification", 225, null),
            (EditKind.VoiceMasking, "voice_masking", 100, null),
            (EditKind.SensoryRemapping, "sensory_remapping", 250, null),
        };
        // Old contracts and discs still use these tags. Only Extras participates in new rolls.
        private static readonly (string Id, int Value)[] LegacyExtras =
        {
            ("backstage", 75),
            ("private-box", 100),
            ("limited-tasting", 125),
            ("improvisation", 75),
            ("on-set-mistake", 50),
        };
        private static readonly Dictionary<string, int> ExtraValues = Extras.Concat(LegacyExtras).ToDictionary(x => x.Id, x => x.Value, StringComparer.Ordinal);
        private static readonly Dictionary<EditKind, (EditKind Kind, string Slug, int Value, string? Required)> EditValues =
            Edits.ToDictionary(x => x.Kind);
        internal const EditKind Mask =
            EditKind.ColorCorrection |
            EditKind.ShadowEnhancement |
            EditKind.HighlightControl |
            EditKind.FrameInterpolation |
            EditKind.SlowMotion |
            EditKind.FastCut |
            EditKind.Replay |
            EditKind.SeamlessLoop |
            EditKind.MultiAngle |
            EditKind.FootageRepair |
            EditKind.BreathSuppression |
            EditKind.DialogueEnhancement |
            EditKind.DirectionalAudio |
            EditKind.OriginalScore |
            EditKind.HapticBoost |
            EditKind.PainReduction |
            EditKind.VertigoSuppression |
            EditKind.EmotionAmplification |
            EditKind.VoiceMasking |
            EditKind.SensoryRemapping;
        internal static bool IsExtra(string id) => ExtraValues.ContainsKey(id);
        internal static bool IsEdit(EditKind kind) => EditValues.ContainsKey(kind);
        internal static string? RequiredExtra(EditKind kind) =>
            EditValues.TryGetValue(kind, out var def) ? def.Required : null;
        internal static int Tier(int addedCredits) => (addedCredits - 25) / 25;
        internal static int ExtraValue(string id) => ExtraValues.TryGetValue(id, out var price)
            ? Balance.Int("tape.traitValue." + id, price, 0, 10000, "额外词条估值加价（信用点）。") : 0;
        internal static int ExtraComplexity(string id) => ExtraValues.TryGetValue(id, out var price)
            ? Balance.Int("complexity.trait." + id, Tier(price), 0, 1000, "额外词条的复杂度点数。") : 0;
        internal static int EditValue(EditKind kind) => EditValues.TryGetValue(kind, out var def)
            ? Balance.Int("tape.editValue." + kind, def.Value, 0, 10000, "剪辑词条估值加价（信用点）。") : 0;
        internal static int EditComplexity(EditKind kind) => EditValues.TryGetValue(kind, out var def)
            ? Balance.Int("complexity.edit." + kind, Tier(def.Value), 0, 1000, "剪辑词条复杂度，同时计入添加该剪辑的工作量。") : 0;
    }

    // Existing fault-string save format, shared by valuation, supply and editing.
    internal static class FaultCatalog
    {
        internal static readonly (string Id, int Value, int Complexity, EditKind Repair)[] All =
        {
            ("noise", -100, -2, EditKind.Denoise),
            ("low-picture-quality", -100, -3, EditKind.FootageRepair),
            ("rough-cut", -150, -4, EditKind.PremiumEdit),
            ("poor-quality", -200, -6, EditKind.SensoryRemapping),
            ("screen-tearing", -75, -3, EditKind.FootageRepair),
            ("audio-distortion", -75, -3, EditKind.Dolby),
            ("color-shift", -50, -2, EditKind.ColorCorrection),
            ("motion-stutter", -100, -4, EditKind.FrameInterpolation),
            ("sensory-mismatch", -150, -5, EditKind.SensoryRemapping),
            ("screen-shake", -75, -3, EditKind.Stabilization),
        };
        // Cache identifiers only. Prices and translations can change during a session.
        private static readonly IReadOnlyDictionary<EditKind, IReadOnlyList<string>> RepairIds =
            All.GroupBy(f => f.Repair).ToDictionary(g => g.Key,
                g => (IReadOnlyList<string>)Array.AsReadOnly(g.Select(f => f.Id).ToArray()));

        internal static bool IsKnown(string id)
        {
            foreach (var fault in All) if (fault.Id == id) return true;
            return false;
        }
        internal static int Value(string id)
        {
            foreach(var f in All) if(f.Id==id)
                return Balance.Int("tape.traitValue."+id,f.Value,-10000,10000,"瑕疵估值调整（信用点）。");
            return 0;
        }
        internal static int Complexity(string id)
        {
            foreach(var f in All) if(f.Id==id)
                return Balance.Int("complexity.trait."+id,f.Complexity,-1000,1000,"瑕疵复杂度减值。");
            return 0;
        }
        internal static bool Repairs(EditKind edit, string id)
        {
            foreach (var fault in All) if (fault.Id == id && fault.Repair == edit) return true;
            return false;
        }
        internal static IReadOnlyList<string> RepairedBy(EditKind edit) =>
            RepairIds.TryGetValue(edit, out var ids) ? ids : Array.Empty<string>();
    }

    // Recording data is shared by suppliers, actors, machines and saves.
    internal sealed class RecordingContent
    {
        internal const string Noise = "noise";
        private const EditKind SupportedEdits = EditKind.Denoise | EditKind.Mosaic | EditKind.Stabilization |
            EditKind.Dolby | EditKind.PremiumEdit | EditKind.ExplicitAdvertising | EditKind.HiddenAdvertising | EditKind.BiancaStyle | ExpandedTraits.Mask;
        private const int MaxEntries = 24;
        private static readonly IReadOnlyList<string> NoNames = Array.AsReadOnly(Array.Empty<string>());
        internal string PrimaryTheme { get; }
        internal CinemaRelease? Release { get; }
        internal IReadOnlyList<string> ExtraContent { get; }
        internal IReadOnlyList<string> Faults { get; }
        internal EditKind Edits { get; }
        internal RentalMode Rental { get; }
        // A supplier's implant never grants the shop the right to start a new rental.
        internal bool RentalThirdParty { get; }
        internal bool IsRental => Rental != RentalMode.None;
        internal bool IsBlack { get; }
        internal int? RecordedPrimaryBase { get; }
        internal int OriginalContrabandLevel { get; }
        internal bool HasSpecialTag { get; }
        internal bool IsMosaicked => HasEdit(EditKind.Mosaic);
        internal int EffectiveContrabandLevel => IsMosaicked ? 0 : OriginalContrabandLevel;
        internal bool IsEffectivelyContraband => EffectiveContrabandLevel > 0;
        internal bool HasSpecialPremium => HasSpecialTag && !IsMosaicked;

        private RecordingContent(string primary, string[] extra, string[] faults, EditKind edits, bool black, bool special,
            int? recordedPrimaryBase = null, int? contrabandLevel = null, RentalMode rental = RentalMode.None,
            bool rentalThirdParty = false, CinemaRelease? release = null)
        {
            PrimaryTheme = primary;
            Release = release;
            ExtraContent = extra.Length == 0 ? NoNames : Array.AsReadOnly(extra);
            Faults = faults.Length == 0 ? NoNames : Array.AsReadOnly(faults);
            Edits = edits;
            Rental = rental;
            RentalThirdParty = rentalThirdParty;
            IsBlack = black;
            HasSpecialTag = special;
            RecordedPrimaryBase = recordedPrimaryBase;
            OriginalContrabandLevel = contrabandLevel ?? (black ? 1 : 0);
        }

        internal static RecordingContent Empty { get; } =
            new RecordingContent("", Array.Empty<string>(), Array.Empty<string>(), EditKind.None, false, false);

#if BRAINDANCE_QA
        internal static RecordingContent TestBlack { get; } =
            Read("test-theme", "test-extra", Noise, EditKind.None, true, true)!;
#endif

        // No new named themes are prescribed for this offer yet.
        internal static RecordingContent OrdinarySupplierRaw { get; } =
            Read("", "", Noise, EditKind.None, false, false)!;

        // The seller uses the existing Black flag without adding topics or a new premium.
        internal static RecordingContent BlackSupplierRaw { get; } =
            Read("", "", Noise, EditKind.None, true, false)!;

        internal bool HasExplicitAdvertising => HasEdit(EditKind.ExplicitAdvertising);
        internal bool HasHiddenAdvertising => HasEdit(EditKind.HiddenAdvertising);
        internal bool HasAdvertising => HasExplicitAdvertising || HasHiddenAdvertising;
        private const EditKind AdvertisingModes = EditKind.ExplicitAdvertising | EditKind.HiddenAdvertising;

        internal bool HasNoise => Faults.Contains(Noise);
        internal bool HasEdit(EditKind edit) => (Edits & edit) == edit;

        internal static bool IsSingleEdit(EditKind edit) => edit != EditKind.None &&
            (edit & ~SupportedEdits) == EditKind.None && ((uint)edit & ((uint)edit - 1)) == 0;

        internal static bool IsRentalOperation(EditKind edit) =>
            edit == EditKind.Rental || edit == EditKind.TrackedRental || edit == EditKind.RemoveRental;
        internal static bool IsEditorOperation(EditKind edit) =>
            edit == EditKind.RoughCut || IsSingleEdit(edit) || IsRentalOperation(edit);

        internal RecordingContent? WithRelease(CinemaRelease film)
        {
            if (Release != null || film.Theme != PrimaryTheme || IsBlack || IsEffectivelyContraband ||
                HasSpecialTag || !RecordedPrimaryBase.HasValue || IsRental || Edits != EditKind.None) return null;
            return new RecordingContent(PrimaryTheme, ExtraContent.ToArray(), Faults.ToArray(), Edits,
                false, false, RecordedPrimaryBase, 0, release: film);
        }

        internal EditStatus StatusFor(EditKind edit)
        {
            if (Release != null) return EditStatus.ReadOnly;
            if (RentalThirdParty && (edit == EditKind.Rental || edit == EditKind.TrackedRental)) return EditStatus.ThirdPartyRental;
            if (edit == EditKind.Rental) return IsRental ? EditStatus.AlreadyApplied : EditStatus.Ready;
            if (edit == EditKind.TrackedRental) return Rental == RentalMode.Tracked ? EditStatus.AlreadyApplied : EditStatus.Ready;
            if (edit == EditKind.RemoveRental) return IsRental ? EditStatus.Ready : EditStatus.NoRental;
            if (!IsSingleEdit(edit)) return EditStatus.MissingTape;
            if (HasEdit(edit) && !Faults.Any(id => FaultCatalog.Repairs(edit, id))) return EditStatus.AlreadyApplied;
            if (HasAdvertising && (edit & AdvertisingModes) != 0) return EditStatus.ConflictingAdvertising;
            if (edit == EditKind.Denoise && !HasNoise) return EditStatus.NoNoise;
            var required = ExpandedTraits.RequiredExtra(edit);
            if (required != null && !ExtraContent.Contains(required)) return EditStatus.MissingSourceTrait;
            return EditStatus.Ready;
        }

        internal RecordingContent? Apply(EditKind edit)
        {
            if (StatusFor(edit) != EditStatus.Ready) return null;
            var replaced = ExpandedTraits.RequiredExtra(edit);
            return new RecordingContent(PrimaryTheme, ExtraContent.Where(id => id != replaced).ToArray(),
                Faults.Where(f => !FaultCatalog.Repairs(edit, f)).ToArray(),
                IsRentalOperation(edit) ? Edits : Edits | edit, IsBlack, HasSpecialTag, RecordedPrimaryBase, OriginalContrabandLevel,
                edit == EditKind.Rental ? RentalMode.Standard : edit == EditKind.TrackedRental ? RentalMode.Tracked :
                edit == EditKind.RemoveRental ? RentalMode.None : Rental,
                edit != EditKind.RemoveRental && RentalThirdParty);
        }

        internal RecordingContent? AsThirdPartyRental() => !IsRental ? null : RentalThirdParty ? this :
            new RecordingContent(PrimaryTheme, ExtraContent.ToArray(), Faults.ToArray(), Edits,
                IsBlack, HasSpecialTag, RecordedPrimaryBase, OriginalContrabandLevel, Rental, rentalThirdParty: true);

        internal static RecordingContent? Read(string primary, string extra, string faults, EditKind edits,
            bool black, bool special, int? recordedPrimaryBase = null, int? contrabandLevel = null,
            RentalMode rental = RentalMode.None, bool rentalThirdParty = false)
            => ReadFields(primary.AsSpan(), extra.AsSpan(), faults.AsSpan(), edits, black, special, recordedPrimaryBase,
                contrabandLevel, rental, rentalThirdParty);

        internal static RecordingContent? ReadFields(ReadOnlySpan<char> primary, ReadOnlySpan<char> extra,
            ReadOnlySpan<char> faults, EditKind edits, bool black, bool special, int? recordedPrimaryBase,
            int? contrabandLevel, RentalMode rental, bool rentalThirdParty)
        {
            if (primary.Length != 0 && !ValidName(primary) || (edits & ~SupportedEdits) != EditKind.None || (edits & AdvertisingModes) == AdvertisingModes ||
                (recordedPrimaryBase.HasValue && (primary.Length == 0 || recordedPrimaryBase < 100 || recordedPrimaryBase > 1000000)) ||
                (contrabandLevel.HasValue && (contrabandLevel < 0 || contrabandLevel > 4)) ||
                (rental != RentalMode.None && rental != RentalMode.Standard && rental != RentalMode.Tracked) ||
                (rentalThirdParty && rental == RentalMode.None))
                return null;
            var extraNames = Names(extra);
            var faultNames = Names(faults);
            if (extraNames == null || faultNames == null ||
                Contains(extraNames, primary) ||
                ((edits & EditKind.Denoise) != 0 && Contains(faultNames, Noise.AsSpan())))
                return null;
            return new RecordingContent(primary.ToString(), extraNames, faultNames, edits, black, special, recordedPrimaryBase,
                contrabandLevel, rental, rentalThirdParty);
        }

        private static string[]? Names(ReadOnlySpan<char> field)
        {
            if (field.IsEmpty) return Array.Empty<string>();

            // Preserve insertion order and reject duplicate/empty names without a split array,
            // a second enumerable pass, or a hash set; each saved list is capped at 24 names.
            Span<Range> ranges = stackalloc Range[MaxEntries];
            var remaining = field;
            int count = 0, start = 0;
            while (true)
            {
                int separator = remaining.IndexOf(',');
                if (count == MaxEntries) return null;
                int length = separator == -1 ? remaining.Length : separator;
                var name = remaining.Slice(0, length);
                if (!ValidName(name)) return null;
                for (int i = 0; i < count; i++)
                    if (field[ranges[i]].SequenceEqual(name)) return null;
                ranges[count++] = new Range(start, start + length);
                if (separator == -1) break;
                remaining = remaining.Slice(length + 1);
                start += length + 1;
            }

            var names = new string[count];
            for (int i = 0; i < count; i++)
                names[i] = field[ranges[i]].ToString();
            return names;
        }

        private static bool Contains(string[] names, ReadOnlySpan<char> target)
        {
            foreach (var name in names)
                if (target.SequenceEqual(name.AsSpan())) return true;
            return false;
        }

        private static bool ValidName(ReadOnlySpan<char> value)
        {
            if (value.Length == 0 || value.Length > 48) return false;
            foreach (char ch in value)
                if (!(ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9' || ch == '-' || ch == '_'))
                    return false;
            return true;
        }
    }
}
