namespace BraindanceExpansion
{
    internal static class SpriteKeys
    {
        internal const string SurplusValueDisc = "bd-surplus-value-torture";
        internal const int TapeWidth = 2;
        internal const int TapeHeight = 1;
        internal const int CopierWidth = 3;
        internal const int CopierHeight = 3;
        internal const int EditorWidth = 3;
        internal const int EditorHeight = 3;
        internal const int EditChipWidth = 1;
        internal const int EditChipHeight = 1;
        internal const string PremiumChipSprite = "edit-chip-e-premium-cut";
        internal const string RoughCutChipSprite = "edit-chip-e-rough-cut";
        internal const string AutoRoughCutChipSprite = "edit-chip-e-auto-rough-cut";

        internal static string EditChip(EditKind edit, bool fullNativeFootprint)
        {
            if (edit == EditKind.RoughCut) return RoughCutChipSprite;
            if (!fullNativeFootprint) return PremiumChipSprite;

            switch (edit)
            {
                case EditKind.Stabilization: return "edit-chip-a-stabilization";
                case EditKind.Dolby: return "edit-chip-a-dolby";
                case EditKind.PremiumEdit: return "edit-chip-a-premium-edit";
                case EditKind.BiancaStyle: return "edit-chip-a-bianca-style";
                case EditKind.ColorCorrection: return "edit-chip-a-color-correction";
                case EditKind.ShadowEnhancement: return "edit-chip-a-shadow-enhancement";
                case EditKind.HighlightControl: return "edit-chip-a-highlight-control";
                case EditKind.FrameInterpolation: return "edit-chip-a-frame-interpolation";
                case EditKind.SlowMotion: return "edit-chip-a-slow-motion";
                case EditKind.FastCut: return "edit-chip-a-fast-cut";
                case EditKind.Replay: return "edit-chip-a-replay";
                case EditKind.SeamlessLoop: return "edit-chip-a-seamless-loop";
                case EditKind.MultiAngle: return "edit-chip-a-multi-angle";
                case EditKind.FootageRepair: return "edit-chip-a-footage-repair";
                case EditKind.BreathSuppression: return "edit-chip-a-breath-suppression";
                case EditKind.DialogueEnhancement: return "edit-chip-a-dialogue-enhancement";
                case EditKind.DirectionalAudio: return "edit-chip-a-directional-audio";
                case EditKind.OriginalScore: return "edit-chip-a-original-score";
                case EditKind.HapticBoost: return "edit-chip-a-haptic-boost";
                case EditKind.EmotionAmplification: return "edit-chip-a-emotion-amplification";
                case EditKind.VoiceMasking: return "edit-chip-a-voice-masking";
                case EditKind.SensoryRemapping: return "edit-chip-a-sensory-remapping";
                case EditKind.Denoise: return "edit-chip-c-denoise";
                case EditKind.Mosaic: return "edit-chip-c-mosaic";
                case EditKind.ExplicitAdvertising: return "edit-chip-c-explicit-ad";
                case EditKind.HiddenAdvertising: return "edit-chip-c-hidden-ad";
                case EditKind.Rental: return "edit-chip-c-rental";
                case EditKind.TrackedRental: return "edit-chip-c-tracked-rental";
                case EditKind.RemoveRental: return "edit-chip-c-remove-rental";
                case EditKind.PainReduction: return "edit-chip-c-pain-reduction";
                case EditKind.VertigoSuppression: return "edit-chip-c-vertigo-suppression";
                default: return PremiumChipSprite;
            }
        }

        internal static string TapeForFootprint(TapeRole role, bool horizontal, bool vertical, RecordingContent? content = null)
        {
            // Horizontal is the new base footprint, not a legacy vertical chip rotated in the inventory.
            if (role == TapeRole.Finished && content?.Release is CinemaRelease film)
                return film.Sprite + (horizontal ? "" : vertical ? "-vertical" : "-square");
            if (horizontal) return Tape(role, fullNativeFootprint: true, content: content) + "-horizontal";
            return Tape(role, fullNativeFootprint: vertical, content: content);
        }

        // Unity pixel arrays start in the bottom left. Only the sprite changes on a legacy carrier.
        internal static T[] LegacyCinemaPixels<T>(T[] source, bool vertical)
        {
            var output = new T[vertical ? 512 : 256];
            if (vertical)
            {
                for (int y = 0; y < 16; y++)
                    for (int x = 0; x < 32; x++) output[(31 - x) * 16 + y] = source[y * 32 + x];
            }
            else
            {
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 16; x++) output[(y + 4) * 16 + x] = source[2 * y * 32 + 2 * x + 1];
            }
            return output;
        }

        internal static string Tape(TapeRole role, bool fullNativeFootprint, RecordingContent? content = null)
        {
            // These textures are sized for older saved footprints. Never change an item's shape when recoloring it.
            if (!fullNativeFootprint)
                return role == TapeRole.Raw ? "legacy-master" :
                       role == TapeRole.Blank ? "legacy-carrier" : "legacy-finished-placeholder";

            if (role == TapeRole.Blank)
                return "chip-b-gray-blank";

            if (role == TapeRole.Raw)
                return "chip-b-raw-master";

            // A mosaic can change the effective contraband rating without turning a black recording into an ordinary one.
            if (content?.IsBlack == true)
                return "chip-b-black-red";

            switch (content?.PrimaryTheme)
            {
                case "sex":
                case "luxury-life":
                case "real-meat-feast":
                case "food":
                case "barefoot-snow":
                case "shopping":
                case "vacation":
                case "romance":
                case "paid-drug-trial":
                    return "chip-b-theme-life";

                case "arena-headliner":
                case "performance":
                case "star-date":
                case "celebrity-social":
                case "sky-banquet":
                case "party":
                case "dynasty-wedding":
                case "interview":
                    return "chip-b-theme-social";

                case "extreme-sports":
                case "racing":
                case "combat-sports":
                case "diving":
                case "whale-swim":
                case "space-exploration":
                case "space-racing":
                case "tower-cleaning":
                case "train-surfing":
                case "flooded-tunnels":
                case "pit-fight":
                case "pressure-loss-test":
                case "mine-blast":
                case "loan-shark-chase":
                case "courier-run":
                    return "chip-b-theme-action";

                case "spaceship-piloting":
                case "orbital-drop":
                case "emergency-rescue":
                case "sight-restored":
                case "medical":
                case "cyberflight":
                case "cyberware-modification":
                case "dual-body":
                case "scientific-experiment":
                case "scrap-eva":
                case "prosthetic-trial":
                case "tear-gas":
                case "furnace-shift":
                case "awake-surgery":
                case "live-grid":
                case "gravity-test":
                    return "chip-b-theme-tech";

                case "lucid-dream":
                case "dream":
                    return "chip-b-theme-dream";

                default:
                    return "chip-b";
            }
        }

        internal static string Copier(bool fullNativeFootprint, bool working = false) =>
            fullNativeFootprint ? (working ? "braindance_duplicator_a_on" : "braindance_duplicator_a") : "legacy-duplicator";

        internal static string Editor(bool fullNativeFootprint, bool working = false) =>
            fullNativeFootprint ? (working ? "braindance_editor_a_on" : "braindance_editor_a") : "editor-placeholder";
    }
}
