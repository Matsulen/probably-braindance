using System;

namespace BraindanceExpansion
{
    // Bit 1 is reserved for legacy deliveries. New equipment has separate entitlements.
    [Flags]
    internal enum StarterGift { None = 0, Chip = 2, Handbook = 4, All = Chip | Handbook }

    // Values persisted in editor_service_equipment_v2. Keep 0–2 for existing promises.
    internal enum EditorPlan
    {
        LegacyCutter = 0, LegacyEditorPending = 1, LegacyEditorDelivered = 2,
        EditorPending = 3, EditorDelivered = 4
    }

    internal static class EditorServiceRules
    {
        // Registered by PaperBookRegistry from Books/editor_handbook.json.
        internal const string HandbookId = "braindance_expansion_editor_handbook";
        internal const string RoughCutterId = "braindance_rough_cutter";
        internal static int RoughCutterPrice => Balance.Int("items.rough_cutter_price", 500, 1, 1000000, "超梦粗剪机基础价（信用点）");

        // Explicit game-credit costs set by the user. Item retail prices are not implied by them.
        internal static int ApprenticeIntroduction => Balance.Int("services.apprentice_unlock", 400, 0, 1000000, "王尔德解锁超梦剪辑学徒服务的费用（信用点）");
        internal static int EditorIntroduction => Balance.Int("services.editor_unlock", 650, 0, 1000000, "王尔德解锁超梦编辑师服务的费用（信用点）");
        internal static int UpperIntroduction => Balance.Int("services.upper_actor_unlock", 500, 0, 1000000, "王尔德解锁上层区演员介绍服务的费用（信用点）");
        internal static int DarkIntroduction => Balance.Int("services.dark_actor_unlock", 800, 0, 1000000, "王尔德解锁暗网演员介绍服务的费用（信用点）");
        internal static int CopyLicenseIntroduction => Balance.Int("services.copy_license_unlock", 800, 0, 1000000, "王尔德解锁超梦复制执照的费用（信用点）");
        internal static int UpperBooking => Balance.Int("services.upper_actor_booking", 50, 0, 100000, "夜间预约上层区演员的费用（信用点）");
        internal static int DarkBooking => Balance.Int("services.dark_actor_booking", 200, 0, 100000, "夜间预约暗网演员的费用（信用点）");
        internal static int UpperInterval => Balance.Int("services.upper_actor_cooldown", 4, 1, 365, "上层区演员两次预约的冷却期（游戏天）");
        internal static int DarkInterval => Balance.Int("services.dark_actor_cooldown", 7, 1, 365, "暗网演员两次预约的冷却期（游戏天）");

        internal static string StarterChipId(bool roughCutGeneration) =>
            roughCutGeneration ? EditorCommerceRules.RoughCutChipId : "braindance_edit_chip_test";

        internal static StarterGift PendingGifts(bool editorUnlocked, int delivered, EditorPlan plan)
        {
            if (!editorUnlocked) return StarterGift.None;
            bool promisedBook = plan == EditorPlan.LegacyCutter || plan == EditorPlan.LegacyEditorPending ||
                plan == EditorPlan.LegacyEditorDelivered;
            return (promisedBook ? StarterGift.All : StarterGift.Chip) & ~(StarterGift)delivered;
        }

        internal static int MarkDelivered(int previous, StarterGift gift, bool nativePlacementConfirmed) =>
            nativePlacementConfirmed && (gift == StarterGift.Chip || gift == StarterGift.Handbook)
                ? previous | (int)gift : previous;

        internal static bool MayRegisterAuthorsUpgrade(bool nativeStoreExists, bool runtimeRegistryReady) =>
            nativeStoreExists && runtimeRegistryReady;

        internal static bool NeedsWildRegistration(bool definitionInThisProcess, bool runtimeRowPresent) =>
            !definitionInThisProcess || !runtimeRowPresent;

        internal static bool CanPay(int cash, int credits) => cash >= credits && credits >= 0;

        internal static int CooldownRemaining(int today, int lastPaidDay, int interval)
        {
            if (lastPaidDay < 0 || interval <= 0) return 0;
            return (int)Math.Max(0L, Math.Min(int.MaxValue, (long)lastPaidDay + interval - today));
        }

        internal static bool CanSchedule(int today, int lastPaidDay, int interval, bool alreadyPending) =>
            !alreadyPending && today >= 0 && interval > 0 && CooldownRemaining(today, lastPaidDay, interval) == 0;

        internal static int NextDay(int today) => checked(today + 1);
    }
}
