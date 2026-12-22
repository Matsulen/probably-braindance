using BraindanceExpansion;

internal static class BlackBuyerOddsChecks
{
    internal static void Run(Action<bool,string> check)
    {
        BlackBuyerDay? previous = null;
        check(Enumerable.Range(1, 50).All(day => BlackBuyerOdds.ForOpening(previous, false, day) == null),
            "the first 50 locked openings do not record black buyer misses");
        check(BlackBuyerDay.TryRead("", out previous) && previous == null, "legacy slot has no black buyer history");
        var start = BlackBuyerOdds.ForOpening(previous, true, 51)!.Value;
        check(start.Day == 51 && start.Chance == 3 && !start.Arrived, "first eligible opening starts at 3 even in old save");
        var same = BlackBuyerOdds.ForOpening(start, true, 51)!.Value;
        check(same.Encode() == start.Encode(), "same day reopen doesn't add a miss");
        var next = BlackBuyerOdds.ForOpening(start, true, 58)!.Value;
        check(next.Chance == 7, "unopened days do not contribute even across calendar gaps");
        check(BlackBuyerOdds.ForOpening(next, true, 57) == null, "invalid rewind doesn't mutate future record");
        check(BlackBuyerOdds.ForOpening(next, true, 0) == null, "uninitialized calendar cannot start a record");
        check(BlackBuyerOdds.Wins(start, 0) && BlackBuyerOdds.Wins(start, 2) &&
            !BlackBuyerOdds.Wins(start, 3) && !BlackBuyerOdds.Wins(start, -1), "3 percent uses 0/1/2 inclusive only");
        check(!BlackBuyerOdds.AcknowledgeArrival(start, 51, 99).HasValue &&
            !BlackBuyerOdds.AcknowledgeArrival(start, 50, 0).HasValue &&
            !BlackBuyerOdds.AcknowledgeArrival(null, 51, 0).HasValue, "failed, wrong-day and untracked visits cannot reset");
        var wonButPending = BlackBuyerOdds.ForOpening(next, true, 58)!.Value;
        check(BlackBuyerOdds.Wins(wonButPending, 2) &&
            BlackBuyerOdds.ForOpening(wonButPending, true, 59)!.Value.Chance == 11,
            "queued winner skipped at the counter counts as a missed opening");
        var arrived = BlackBuyerOdds.AcknowledgeArrival(next, 58, 2)!.Value;
        check(arrived.Arrived && !BlackBuyerOdds.Wins(arrived, 2) &&
            !BlackBuyerOdds.AcknowledgeArrival(arrived, 58, 2).HasValue, "one genuine arrival per day");
        check(BlackBuyerOdds.ForOpening(arrived, true, 58)!.Value.Arrived &&
            BlackBuyerOdds.ForOpening(arrived, true, 60)!.Value.Chance == 3,
            "reset only after visit and next opening returns to 3 percent");
        check(BlackBuyerDay.TryRead(arrived.Encode(), out var restored) && restored!.Value.Arrived &&
            BlackBuyerOdds.ForOpening(restored, true, 59)!.Value.Chance == 3,
            "arrived state roundtrip keeps same-day gate and next-day reset");
        check(BlackBuyerDay.TryRead(next.Encode(), out var pending) && pending!.Value.Encode() == next.Encode(),
            "pending state roundtrip leaves the eligible result unchanged");
        foreach (var illegal in new[] { "0|58|7|0", "1|0|7|0", "1|58|8|0", "1|58|101|0", "1|58|7|-1", "1|58|7|0|x" })
            check(!BlackBuyerDay.TryRead(illegal, out _), "damaged state fails closed");
        var cap = start;
        for (int i = 1; i <= 30; i++)
        {
            cap = BlackBuyerOdds.ForOpening(cap, true, 51 + i)!.Value;
            check(cap.Chance == Math.Min(100, 3 + i * 4), "add precisely 4 points per operated miss, cap at 100");
        }
        check(BlackBuyerOdds.Wins(cap, 99) && BlackBuyerDay.TryRead(cap.Encode(), out _), "cap truly covers all valid rolls and persists");
        const string one = "c7162ddb-fae9-48c9-89a1-62feb62e6b92";
        const string two = "785834ad-077c-4fe2-a301-fedabf64dc5a";
        var week = Enumerable.Range(1, 20).Select(i => BlackBuyerOdds.StableRoll(one, i)).ToArray();
        check(week.All(r => r >= 0 && r < 100) && week.Distinct().Count() >= 12 &&
            Enumerable.Range(1, 20).Select(i => BlackBuyerOdds.StableRoll(one, i)).SequenceEqual(week), "same run/day stable, bounded and varies over dates");
        check(!Enumerable.Range(1, 20).Select(i => BlackBuyerOdds.StableRoll(two, i)).SequenceEqual(week),
            "a different run in same slot cannot inherit the roll");
    }
}
