using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    // Split the reversible prefix from the destructive phase. Mark even a failed
    // detach as attempted because an inventory callback may throw after removal.
    internal static class MarketDeliveryTransaction
    {
        internal static bool Run<T>(IReadOnlyList<T> chosen, Func<T, bool> detach, Action<T> restore,
            Func<bool> credit, Action<T> consume, Action rewardFeedback, Action<Exception> error)
        {
            if (chosen.Count == 0) return false;
            int attempted = 0;
            bool credited = false;
            try
            {
                while (attempted < chosen.Count)
                {
                    T item = chosen[attempted++];
                    if (!detach(item)) return false;
                }
                credited = credit();
                if (!credited) return false;

                // Credit and request removal form the commit boundary. A post-commit
                // display/evidence exception must never reissue credits or restore discs.
                foreach (T item in chosen)
                    try { consume(item); }
                    catch (Exception e) { error(e); }
                try { rewardFeedback(); }
                catch (Exception e) { error(e); }
                return true;
            }
            catch (Exception e)
            {
                error(e);
                return credited;
            }
            finally
            {
                if (!credited)
                    while (attempted > 0)
                        try { restore(chosen[--attempted]); }
                        catch (Exception e) { error(e); }
            }
        }
    }
}
