using System.Text.Json;
using BraindanceExpansion;

int count = 0;
void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
    ++count;
}

static SurplusValueState Reload(SurplusValueState state) =>
    JsonSerializer.Deserialize<SurplusValueState>(JsonSerializer.Serialize(state))!;

const string order = "1;11111111111111111111111111111111|6|tower-cleaning|125||mia";

SurplusValueState Visit(SurplusValueState saved, int day, int scene, int next, int due,
    bool yes = false, bool arrest = false)
{
    var s = Reload(saved);
    string where = $"day {day}, scene {scene} -> {next}";
    Check(s.Valid() && s.Scene == scene && s.CanVisit(day), $"Visit unavailable on {where}");
    bool early = day < s.Due;
    Check(s.BringForward(day) == early && s.Due <= day && !s.BringForward(day),
        $"Only an early visit should move its date, once on {where}");
    s = Reload(s);
    if (scene is 8 or 9) s.Listed = day;
    Check(s.Valid() && s.Advance(scene, day, yes, arrest), $"Transition failed on {where}");
    if (next == 5) s.Order = order;
    s = Reload(s);
    Check(s.Valid() && s.Scene == next && s.Due == due && s.Listed == 0,
        $"Wrong saved scene or unaccelerated date on {where}");
    Check(!s.CanVisit(day) && !s.BringForward(day) && !s.Advance(scene, day, yes, arrest),
        $"Repeated same-day transition on {where}");
    if (next == 0)
        Check(!s.Roll(day + 1, 0) && !s.CanVisit(day + 1) && !s.NeedsOpening,
            $"Completed story reopened after {where}");
    return s;
}

Check(SurplusValueState.FirstDay == 1 && SurplusValueState.NewsDelay(true) == 1 &&
    SurplusValueState.NewsDelay(false) == 1, "Local schedule unavailable");
var state = new SurplusValueState();
Check(!state.Roll(0, 0) && state.Roll(1, 99) && state.Due == 1 && !state.Roll(1, 0),
    "Even roll 99 must start the local story on the first day");
int printed = 0;
bool Publish() { ++printed; return true; }
Check(!state.Advance(1, 1) && !state.TryOpen(1, () => false) && state.NeedsOpening &&
    state.TryOpen(1, Publish) && state.Due == 2, "A refused newspaper must remain pending");
state = Reload(state);
Check(!state.CanVisit(1) && !state.BringForward(1) && !state.Advance(1, 1) &&
    !state.TryOpen(2, Publish) && printed == 1 && state.Due == 2,
    "Opening warning must precede the first visit and survive reload");

state = Visit(state, 2, 1, 2, 7);
state = Visit(state, 3, 2, 3, 9);
state = Visit(state, 4, 3, 4, 9);
var declined = Visit(state, 5, 4, 6, 12);
Check(declined.Order.Length == 0 && declined.CanVisit(6), "Declining must skip payment and delivery");
state = Visit(state, 5, 4, 5, 6, yes: true);
Check(state.Order == order && !state.Advance(5, 5), "Prepayment cannot deliver its own master");
state = Visit(state, 6, 5, 6, 12);
Check(state.Order.Length == 0, "Completed delivery must clear the order");
state = Visit(state, 7, 6, 7, 13);
state = Visit(state, 8, 7, 8, 11);

foreach (int scene in new[] { 8, 9 })
{
    int day = scene + 1;
    Visit(state, day, scene, 31, day + 7, arrest: true);
    var listed = Reload(state);
    Check(listed.CanVisit(day) && listed.BringForward(day), "An early seller must keep a valid listing date");
    listed.Listed = day;
    listed = Reload(listed);
    Check(listed.Valid() && !listed.RecoverListing(day) && listed.RecoverListing(day + 1) &&
        !listed.RecoverListing(day + 1) && listed.Listed == 0 && listed.CanVisit(day + 1),
        $"Interrupted listing {scene} should resolve once and permit tomorrow's visitor");
    state = Visit(state, day, scene, scene == 8 ? 9 : 20, scene == 8 ? 13 : 12);
    Check(listed.Scene == state.Scene && listed.Due == state.Due,
        "A recovered listing must have the same schedule as a normal dismissal");
}

state = Visit(state, 11, 20, 10, 12);
var silent = Visit(state, 12, 10, 12, 15);
Check(!Visit(silent, 13, 12, 21, 20).Discount, "Ordinary dismissal must not grant a discount");
state = Visit(state, 12, 10, 12, 15, yes: true);
Check(state.Informed, "Giving the officer the seller's name should survive reload");

var rescue = Visit(state, 13, 12, 31, 20, arrest: true);
Visit(rescue, 14, 31, 0, 0);
var reward = Visit(rescue, 14, 31, 32, 21, yes: true);
Check(reward.Gift != Guid.Empty && Reload(reward).Gift == reward.Gift, "A retry must keep its gift ID");
Visit(reward, 15, 32, 0, 0, yes: true);
Visit(reward, 15, 32, 0, 0);

state = Visit(state, 13, 12, 21, 20, yes: true);
Check(state.Discount, "The discount must survive until the first delivery");
var lateArrest = Visit(state, 14, 21, 22, 23, arrest: true);
Visit(lateArrest, 15, 22, 0, 0);
state = Visit(state, 14, 21, 22, 23);
Check(!state.Discount && state.LastDelivery == 14, "The discount expires on the actual delivery day");
state = Visit(state, 15, 22, 23, 28);
state = Visit(state, 16, 23, 23, 30);
Visit(state, 17, 23, 0, 0, arrest: true);

var old = JsonSerializer.Deserialize<SurplusValueState>("""{"Scene":6,"Due":80}""")!;
Check(!old.NeedsOpening && !old.TryOpen(77, Publish) && printed == 1,
    "Old saves past the opening never receive the warning");
Visit(old, 77, 6, 7, 83);
var pending = new SurplusValueState { Scene = 5, Due = 6, Order = order };
Check(!pending.CanVisit(4) && !pending.BringForward(4) && !pending.Advance(5, 4) &&
    pending.Due == 6 && pending.Order == order,
    "An older prepaid order cannot arrive before its actual due date");
Visit(pending, 8, 5, 6, 14);

Console.WriteLine($"Passed {count} Surplus Value local schedule checks.");
