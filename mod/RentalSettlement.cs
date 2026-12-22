using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal enum RentalBatchRecovery { Delivered, Retry, NeedsReview }

    // Small journal stored under a separate mod key. It never contains disc snapshots.
    internal sealed class RentalSettlement
    {
        public int Before { get; set; }
        public int After { get; set; }
        public List<Change> Changes { get; set; } = new List<Change>();

        internal sealed class Change
        {
            public string Id { get; set; } = "";
            public int PaidDays { get; set; }
            public int Fine { get; set; }
            public int Reputation { get; set; }
        }

        internal bool TryMoveCash(int amount)
        {
            long next = (long)After + amount;
            long delta = next - Before;
            if (next < int.MinValue || next > int.MaxValue || delta < int.MinValue || delta > int.MaxValue)
                return false;
            After = (int)next;
            return true;
        }

        internal RentalBatchRecovery Recover(int cash) => cash == After ? RentalBatchRecovery.Delivered :
            cash == Before ? RentalBatchRecovery.Retry : RentalBatchRecovery.NeedsReview;
    }
}
