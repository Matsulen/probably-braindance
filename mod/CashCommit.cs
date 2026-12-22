using System;

namespace BraindanceExpansion
{
    // Vanilla mod data is synchronous and belongs to the active store. No save, dialogue or
    // audio callbacks between staging the transition and the silent native cash subtraction.
    internal static class CashCommit
    {
        private static bool busy;

        private static string Read(string key) => ModHelper.GetModData(ExpansionMod.Id, key, "");
        private static void Put(string key, string value)
        {
            if (value.Length == 0) ModHelper.RemoveModData(ExpansionMod.Id, key);
            else ModHelper.SetModData(ExpansionMod.Id, key, value);
        }

        internal static bool TryPay(PlayerStore store, int amount, params (string Key, string Value)[] changes)
        {
            if (busy || changes.Length == 0 || amount < 0 || !PlayerStore.HasInstance ||
                !ReferenceEquals(store, PlayerStore.Instance) || !store.CanPay(amount)) return false;
            int before = store.GetCash();
            var previous = new string[changes.Length];
            int staged = 0;
            bool committed = false;
            busy = true;
            try
            {
                for (int i = 0; i < changes.Length; ++i)
                {
                    var change = changes[i];
                    previous[i] = Read(change.Key);
                    if (i == 0 && previous[i] == change.Value) return false;
                    staged++;
                    Put(change.Key, change.Value);
                    if (Read(change.Key) != change.Value) return false;
                }

                // PayMoney(false) has only the subtraction. A postfix may still throw.
                try { store.PayMoney(amount, false); }
                catch (Exception) when ((long)before - store.GetCash() == amount) { }
                committed = (long)before - store.GetCash() == amount;
                if (!committed) return false;
                try { EmporiumAudioPlayer.Instance?.PlayRegister(); }
                catch (Exception) { /* Audio is optional once the sale is committed. */ }
                return true;
            }
            catch (Exception) when (store.GetCash() == before) { return false; }
            finally
            {
                try
                {
                    if (!committed && store.GetCash() == before && ReferenceEquals(store, PlayerStore.Instance))
                        for (int i = staged - 1; i >= 0; --i)
                            if (Read(changes[i].Key) != previous[i]) Put(changes[i].Key, previous[i]);
                }
                finally { busy = false; }
            }
        }
    }
}
