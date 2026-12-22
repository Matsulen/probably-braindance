using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    // Only store a due visit, never a live customer, inventory or dialogue.
    internal sealed class SurplusValueState
    {
#if BRAINDANCE_SURPLUS_VALUE_LOCAL
        internal const int FirstDay = 1;
        private const int FirstChance = 100;
        internal static int NewsDelay(bool rescued) => 1;

        // Persist the last completed day, not an accelerated future appointment.
        // A release build can resume the normal schedule without this field.
        public int LocalVisitDay { get; set; }

        internal bool BringForward(int day)
        {
            if (!CanVisit(day) || Due <= day) return false;
            // Set the real arrival date before stock is listed. Reloads and the
            // seller's transaction callbacks must both see the same due date.
            Due = day;
            return true;
        }
#else
        internal const int FirstDay = 18;
        private const int FirstChance = 25;
        internal static int NewsDelay(bool rescued) => rescued ? 1 : 3;
#endif

        public int Scene { get; set; } = 1;
        public int Due { get; set; }
        public int RollDay { get; set; }
        public int Misses { get; set; }
        public bool OpeningPublished { get; set; }
        public int Listed { get; set; }
        public int LastDelivery { get; set; }
        public string Order { get; set; } = "";
        public HashSet<Guid> Discs { get; set; } = new HashSet<Guid>();
        public Guid Torture { get; set; }
        public Guid Hand { get; set; }
        public Guid Gift { get; set; }
        public bool Recognized { get; set; }
        public bool Informed { get; set; }
        public bool Stopped { get; set; }
        public bool Discount { get; set; }
        public bool Arrested { get; set; }

        internal bool Valid() =>
            (Scene >= 0 && Scene <= 10 || Scene == 12 || Scene >= 20 && Scene <= 23 || Scene == 31 || Scene == 32) &&
            (Scene <= 1 || Due > 0) && Due >= 0 && RollDay >= 0 && Misses >= 0 && Misses <= 3 &&
            Order != null && (Scene == 5) == (Order.Length != 0) &&
            Discs != null && Discs.Count <= 4 && !Discs.Contains(Guid.Empty) &&
            (Torture == Guid.Empty ? !Recognized : Discs.Contains(Torture)) &&
            (Listed == 0 || (Scene == 8 || Scene == 9) && Listed >= Due && Due > 0) &&
            (Scene != 32 || Gift != Guid.Empty);

        internal bool CanVisit(int day)
        {
            if (Scene == 0 || Due <= 0) return false;
#if BRAINDANCE_SURPLUS_VALUE_LOCAL
            if (day <= LocalVisitDay) return false;
            // Keep a day between the warning and Mia, and respect the paid master deadline.
            if (Scene != 1 && Scene != 5) return true;
#endif
            return day >= Due;
        }

        internal bool RecoverListing(int day) =>
            Listed > 0 && day > Listed && (Scene == 8 || Scene == 9) && Advance(Scene, Listed);

        // FirstDay applies to a new lottery only. Existing appointments, including
        // paid orders saved in the local build, keep their actual due date.
        internal bool CanRoll(int day) => Scene == 1 && Due == 0 && day >= FirstDay && day > RollDay;

        public bool Roll(int day, int roll)
        {
            if (!CanRoll(day) || roll < 0 || roll >= 100) return false;
            RollDay = day;
            if (roll < FirstChance || Misses == 3) Due = day;
            else Misses++;
            return true;
        }

        // Existing saves past the first meeting must never get a retrospective warning.
        internal bool NeedsOpening => Scene == 1 && !OpeningPublished;

        internal bool TryOpen(int day, Func<bool> publish)
        {
            if (!NeedsOpening || Due <= 0 || day < Due || day == int.MaxValue || !publish()) return false;
            OpeningPublished = true;
            Due = day + 1;
            return true;
        }

        public static int Reply(int amount) =>
            amount < 152 ? 0 : amount < 160 ? 1 : amount == 160 ? 2 : amount <= 168 ? 3 : 4;

        public bool Advance(int expected, int day, bool yes = false, bool arrest = false)
        {
            if (expected != Scene || NeedsOpening || !CanVisit(day) || day > int.MaxValue - 14) return false;
            bool Next(int scene, int wait)
            {
#if BRAINDANCE_SURPLUS_VALUE_LOCAL
                LocalVisitDay = day;
#endif
                Listed = 0;
                Scene = scene;
                Due = scene == 0 ? 0 : day + wait;
                return true;
            }
            if (arrest)
            {
                if (Scene != 8 && Scene != 9 && Scene != 12 && Scene != 21 && Scene != 23) return false;
                Arrested = true;
                if (Scene == 23) return Next(0, 0);
                if (Scene != 21) return Next(31, 7);
                // A late arrest ends deliveries but cannot undo the missed rescue.
            }
            switch (Scene)
            {
                case 1: return Next(2, 5);
                case 2: return Next(3, 6);
                case 3: return Next(4, 5);
                case 4: return yes ? Next(5, 1) : Next(6, 7);
                case 5: Order = ""; return Next(6, 6);
                case 6: return Next(7, 6);
                case 7: return Next(8, 3);
                case 8: return Next(9, 4);
                case 9: return Next(20, 2);
                case 20: return Next(10, 1); // The missed meeting always precedes the officer.
                case 10: Informed = yes; return Next(12, 3);
                case 12: Discount = yes; return Next(21, 7);
                case 21: Discount = false; LastDelivery = day; return Next(22, 9);
                case 22: return Arrested ? Next(0, 0) : Next(23, Math.Max(1, LastDelivery + 14 - day));
                case 23: return Next(23, 14);
                case 31:
                    if (!yes) return Next(0, 0);
                    Gift = Guid.NewGuid();
                    return Next(32, 7);
                case 32: return Next(0, 0);
                default: return false;
            }
        }
    }
}
