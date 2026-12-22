using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BraindanceExpansion
{
    // Scope is one game run, not a Steam/user preference or a save-slot number.
    internal readonly struct BlackBuyerDay
    {
        internal BlackBuyerDay(int day, int chance, bool arrived)
        { Day = day; Chance = chance; Arrived = arrived; }

        internal int Day { get; }
        internal int Chance { get; }
        internal bool Arrived { get; }

        internal string Encode() => string.Join("|", "2", Day.ToString(CultureInfo.InvariantCulture),
            Chance.ToString(CultureInfo.InvariantCulture), Arrived ? "1" : "0");

        internal static bool TryRead(string raw, out BlackBuyerDay? state)
        {
            state = null;
            if (raw.Length == 0) return true; // Old stores start at the next eligible opening.
            var parts = raw.Split('|');
            if (parts.Length != 4 || (parts[0] != "1" && parts[0] != "2") || parts[3] != "0" && parts[3] != "1" ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int day) || day <= 0 ||
                !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int chance) ||
                chance < 0 || chance > 100 ||
                (parts[0] == "1" && chance != 100 && (chance < 3 || (chance - 3) % 4 != 0)))
                return false;
            state = new BlackBuyerDay(day, chance, parts[3] == "1");
            return true;
        }
    }

    internal static class BlackBuyerOdds
    {
        internal static int FirstChance => Balance.Int("buyers.black_first_chance", 3, 0, 100, "黑市超梦买家解锁后首次及重置后的来访概率（%）");
        internal static int MissStep => Balance.Int("buyers.black_miss_step", 4, 0, 100, "未等到黑市超梦买家时下次来访概率提升（百分点）");
        private const string Domain = "braindance_expansion/black_buyer/open_day/v1\n";

        internal static BlackBuyerDay? ForOpening(BlackBuyerDay? prev, bool unlocked, int day)
        {
            if (!unlocked || day <= 0) return null;
            if (!prev.HasValue) return new BlackBuyerDay(day, FirstChance, false);
            var prior = prev.Value;
            if (prior.Day > day) return null;
            if (prior.Day == day) return prior;
            // Only observed open days advance this tally; a calendar jump cannot add misses.
            return new BlackBuyerDay(day, prior.Arrived ? FirstChance : Math.Min(100, prior.Chance + MissStep), false);
        }

        internal static BlackBuyerDay? AcknowledgeArrival(BlackBuyerDay? state, int day, int roll)
        {
            if (!state.HasValue || state.Value.Day != day || !Wins(state.Value, roll)) return null;
            return new BlackBuyerDay(day, state.Value.Chance, true);
        }

        internal static bool Wins(BlackBuyerDay day, int roll) => !day.Arrived && roll >= 0 && roll < day.Chance;

        internal static int StableRoll(string runId, int day)
        {
            if (string.IsNullOrWhiteSpace(runId) || day <= 0) throw new ArgumentException("A valid run and game day are required.");
            var prefix = Domain + day.ToString(CultureInfo.InvariantCulture) + "\n";
            using var sha = SHA256.Create();
            for (int counter = 0; ; counter++)
            {
                byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(prefix +
                    counter.ToString(CultureInfo.InvariantCulture) + "\n" + runId));
                // Big-endian samples and rejection keep the 0-99 buckets exactly even.
                for (int index = 0; index < digest.Length; index += 2)
                {
                    int value = digest[index] * 256 + digest[index + 1];
                    if (value < 65500) return value % 100;
                }
            }
        }
    }
}
