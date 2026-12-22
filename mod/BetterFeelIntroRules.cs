namespace BraindanceExpansion
{
    internal static class BetterFeelIntroRules
    {
        internal static int DueOnEntry(int today, int previousDue, bool existingSave, bool migrated, bool delivered)
        {
            if (delivered || today < 0) return previousDue;
            // The explicit new-game event wins even if initialized with a load callback first.
            if (!existingSave) return checked(today + Balance.Int("betterfeel.intro_delay_days", 1, 1, 365, "新档倍感首次递名片的延迟（游戏天；老档导入规则不变）"));
            if (previousDue < 0) return !migrated ? today : checked(today + Balance.Int("betterfeel.intro_delay_days", 1, 1, 365, "新档倍感首次递名片的延迟（游戏天；老档导入规则不变）"));
            return !migrated && today < previousDue ? today : previousDue;
        }

        internal static bool MayEnqueue(int today, int due, bool needsCard, bool alreadyQueuedOrCurrent) =>
            due >= 0 && today >= due && needsCard && !alreadyQueuedOrCurrent;
    }
}
