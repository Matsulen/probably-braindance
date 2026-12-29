using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

var dir = args[0];
AssemblyLoadContext.Default.Resolving += (c,n) =>
{
    string path = Path.Combine(dir, n.Name + ".dll");
    return File.Exists(path) ? c.LoadFromAssemblyPath(path) : null;
};
var native = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir, "Assembly-CSharp.dll"));
var mod = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[1]));
var flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
Type Get(string name) => mod.GetType("BraindanceExpansion." + name, true)!;
int count = 0;
void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
    count++;
    Console.WriteLine("PASS " + message);
}
// Validate the actual DLL, not a second compilation of the scheduling source.
// A local test assembly must never pass the standard package audit.
void CheckStorySchedule()
{
    var state = Get("SurplusValueState");
    bool local = args.Contains("--surplus-value-local");
    Check((state.GetProperty("LocalVisitDay", flags) != null) == local &&
        (state.GetMethod("BringForward", flags) != null) == local,
        local ? "Surplus Value local test build" : "Surplus Value release has no local scheduling overrides");
    var roll = state.GetMethod("Roll", flags)!;
    var due = state.GetProperty("Due", flags)!;
    int first = local ? 1 : 18;
    int hits = 0;
    for (int i = 0; i < 100; i++)
    {
        var sample = Activator.CreateInstance(state)!;
        if ((bool)roll.Invoke(sample, new object[]{first - 1, i})! ||
            !(bool)roll.Invoke(sample, new object[]{first, i})!)
            throw new InvalidOperationException("Incorrect first eligible day");
        if ((int)due.GetValue(sample)! == first) hits++;
    }
    Check(hits == (local ? 100 : 25), $"Surplus Value day {first}: {hits}/100 native rolls trigger the opening news");
    if (local) return;
    var missed = Activator.CreateInstance(state)!;
    for (int day = 18; day <= 21; day++)
    {
        roll.Invoke(missed, new object[]{day, 99});
        if ((int)due.GetValue(missed)! != (day == 21 ? 21 : 0))
            throw new InvalidOperationException("Incorrect fourth-day guarantee");
    }
    var canVisit = state.GetMethod("CanVisit", flags)!;
    Check(!(bool)canVisit.Invoke(missed, new object[]{20})! && (bool)canVisit.Invoke(missed, new object[]{21})!,
        "Surplus Value fourth eligible opening guaranteed, no early visits");
}
void CheckEditorSignals()
{
    var view = Get("EditorWaveView");
    bool Affects(string edit, int lane) => (bool)view.GetMethod("Affects", flags)!
        .Invoke(null, new object[]{Enum.Parse(Get("EditKind"), edit), lane})!;
    Check(Affects("Dolby", 0) && !Affects("Dolby", 1) && Affects("PremiumEdit", 1) &&
        !Affects("PremiumEdit", 2) && Affects("SensoryRemapping", 2) && !Affects("Mosaic", 0) &&
        Enumerable.Range(0, 3).All(i => Affects("Replay", i)),
        "editor preview follows selected tracks and timeline edits");
    var draw = view.GetMethod("DrawBand", flags)!;
    int width = (int)view.GetField("Width", flags)!.GetRawConstantValue()!;
    int height = (int)view.GetField("Height", flags)!.GetRawConstantValue()!;
    var pixels = Array.CreateInstance(draw.GetParameters()[0].ParameterType.GetElementType()!, width * height);
    string[][] faults = [["noise", "audio-distortion"], ["screen-shake", "low-picture-quality"], ["poor-quality", "sensory-mismatch"]];
    for (int lane = 0; lane < faults.Length; lane++)
    {
        object[] Render(params string[] remaining)
        {
            bool warning = (bool)draw.Invoke(null, new object[] { pixels, lane, 17, faults[lane], remaining })!;
            if (warning != (remaining.Length != 0)) throw new InvalidOperationException("Incorrect signal warning");
            return pixels.Cast<object>().ToArray();
        }
        var source = Render(faults[lane]);
        var first = Render(faults[lane][0]);
        var second = Render(faults[lane][1]);
        var clean = Render();
        Check(!first.SequenceEqual(clean) && !second.SequenceEqual(clean) && source.SequenceEqual(Render(faults[lane])) &&
            Enumerable.Range(0, source.Length).All(i => source[i].Equals(first[i]) && clean[i].Equals(second[i])
                || source[i].Equals(second[i]) && clean[i].Equals(first[i])),
            $"editor signal {lane} keeps unresolved faults at their original samples");
    }
}
CheckEditorSignals();
CheckStorySchedule();
Check(mod.GetType("BraindanceExpansion.CinemaCollectionLocal") == null,
    "Release excludes the cinema collection starter");
var tracker = Get("NativeVisitTracker");
var compact = tracker.GetMethod("Compact", flags)!;
string rental = (string)tracker.GetField("RentalReturn", flags)!.GetRawConstantValue()!;
string ads = (string)tracker.GetField("AdComplaint", flags)!.GetRawConstantValue()!;
string old1 = rental + "." + Guid.NewGuid().ToString("N"), old2 = ads + "." + Guid.NewGuid().ToString("N");
var sample = new Dictionary<string,int> { [old1] = 1, [old2] = 2, [rental] = 4, ["foreign."+Guid.NewGuid().ToString("N")] = 9,
    [rental + ".not-our-key"] = 3 };
var cooldowns = new Dictionary<string, int>(sample);
compact.Invoke(null,new object[]{sample,true});
compact.Invoke(null,new object[]{cooldowns,false});
Check(sample.Count == 4 && !sample.ContainsKey(old1) && !sample.ContainsKey(old2) && sample[rental] == 5 && sample[ads] == 2,
    "old tracker keys compact into native visit counts without changing unrelated keys");
Check(cooldowns.Count == 3 && cooldowns[rental] == 4 && !cooldowns.ContainsKey(ads), "historical per-contract cooldowns are discarded only");
compact.Invoke(null,new object[]{sample,true});
Check(sample[rental] == 5 && sample[ads] == 2,"migration is idempotent");

var merge = Get("ShowcaseRanking").GetMethod("MergeCategoryScore", flags)!;
var ranked = new List<KeyValuePair<string,int>> {new("FOOD",600),new("third-party",550),new("HOUSEHOLD_GOOD",490)};
void Score(int price) => ranked = (List<KeyValuePair<string,int>>)merge.Invoke(null, new object[]{ranked,"BD",price})!;
var sharedRows = ranked;
Score(550);
Check(!ReferenceEquals(sharedRows,ranked) && sharedRows.Count==3 && !sharedRows.Any(x=>x.Key=="BD"),
    "another provider's cached score list stays intact");
Check(ranked.Select(x=>x.Key).SequenceEqual(new[]{"FOOD","third-party","BD","HOUSEHOLD_GOOD"}),
    "550 Braindance ranks with native and third-party categories, after a tie");
Score(610);
Check(ranked.Select(x=>x.Key).SequenceEqual(new[]{"BD","FOOD","third-party","HOUSEHOLD_GOOD"}),
    "updated score changes rank without adding duplicate rows");
ranked.Add(new("BD",100));
Score(0);
Check(ranked.Select(x=>x.Key).SequenceEqual(new[]{"FOOD","third-party","HOUSEHOLD_GOOD"}),
    "empty or ineligible stock does not advertise a Braindance customer");
var unchanged = ranked;
Score(0);
Check(ReferenceEquals(unchanged,ranked), "no copy for an unrelated display");
ranked.Clear();
Score(550);
Check(ranked.Count == 1 && ranked[0].Key == "BD" && ranked[0].Value == 550,
    "Braindance-only showcase yields a non-empty native forecast");

var pick = Get("ShowcaseRanking").GetMethod("PickOrdinaryBuyer", flags)!;
string? Buyer(int value, int day) => (string?)pick.Invoke(null, new object[]{value,day});
Check(Buyer(0, 14) == null && Buyer(1500,13) == "braindance_expansion.ordinary_buyer" &&
      Buyer(399,14) == "braindance_expansion.ordinary_buyer" && Buyer(400,14) == "braindance_expansion.showcase_hobbyist" &&
      Buyer(999,14) == "braindance_expansion.showcase_hobbyist" &&
      Buyer(1000,14) == "braindance_expansion.showcase_upper", "native day 14 gate and inclusive 400–999 middle tier");
var budget = Get("ShowcaseRanking").GetMethod("NewBuyerBudget", flags)!;
int Budget(bool upper, int day, Func<int,int> roll) => (int)budget.Invoke(null,new object[]{upper,day,roll})!;
Check(Budget(false,0,_=>0)==600 && Budget(false,0,n=>n-1)==750 &&
      Budget(true,0,_=>0)==1200 && Budget(true,0,n=>n-1)==1500 &&
      Budget(false,16,_=>0)==604 && Budget(true,16,_=>0)==1216, "approved tier budget endpoints and native-style date growth");
var getter = native.GetType("GameGridInventory", true)!.GetProperty("childItems", flags)!.GetMethod!;
var gridType = getter.DeclaringType!;
var grid = RuntimeHelpers.GetUninitializedObject(gridType);
var backingItems = gridType.GetField("items", flags)!;
backingItems.SetValue(grid, Activator.CreateInstance(backingItems.FieldType));
Check(!ReferenceEquals(getter.Invoke(grid, null), getter.Invoke(grid, null)),
    "actual game getter returns fresh item snapshots, not a shared list");

var t = Get("RentalSettlement");
var batch = Activator.CreateInstance(t, nonPublic:true)!;
t.GetProperty("Before")!.SetValue(batch,2000);
t.GetProperty("After")!.SetValue(batch,2000);
var move = t.GetMethod("TryMoveCash",flags)!;
Check((bool)move.Invoke(batch,new object[]{200})! && (bool)move.Invoke(batch,new object[]{-25})!, "rental credit and confiscation fine net together");
var recover = t.GetMethod("Recover",flags)!;
string State(int cash) => recover.Invoke(batch,new object[]{cash})!.ToString()!;
Check(State(2000)=="Retry" && State(2175)=="Delivered" && State(2180)=="NeedsReview",
    "checkpoint can distinguish pre-cash/post-cash saves and refuses an ambiguous balance");
Check(!(bool)move.Invoke(batch,new object[]{int.MaxValue})! && State(2175)=="Delivered","overflow does not modify pending cash");

var featureType = native.GetType("ItemFeature",true)!;
var holder = native.GetType("GameItem",true)!;
var disc = RuntimeHelpers.GetUninitializedObject(native.GetType("GameItemElement",true)!);
var field = holder.GetField("itemFeatures",flags)!;
var list = (System.Collections.IList)Activator.CreateInstance(field.FieldType)!;
field.SetValue(disc,list);
object Add(string id,string kind)
{
    var feature = Activator.CreateInstance(featureType)!;
    featureType.GetProperty("identifier")!.SetValue(feature,id);
    featureType.GetProperty("category")!.SetValue(feature,"qa.third-party.price");
    featureType.GetField("parentItemUniqueId")!.SetValue(feature,123);
    var kindField = featureType.GetField("featureType")!;
    kindField.SetValue(feature,Enum.Parse(kindField.FieldType,kind));
    list.Add(feature);
    return feature;
}
var stable = Add("test-persisted","Normale");
featureType.GetField("publicDisplay",flags)!.SetValue(stable,"Custom test text");
featureType.GetField("valueModifier",flags)!.SetValue(stable,23);
Add("exclude-temporary","TemporarySelling");
Add("exclude-event","Event");
var features = Get("RentalItemFeatures");
var capture = features.GetMethod("Capture",flags)!;
var restore = features.GetMethod("Restore",flags)!;
try
{
    var serialized = (string)capture.Invoke(null,new[]{disc})!;
    Check(serialized.Length > 0,"snapshots a vanilla ItemFeature separately from the item");
    list.Clear();
    restore.Invoke(null,new object[]{disc,serialized,123});
    Check(list.Count==1 && (string)featureType.GetProperty("identifier")!.GetValue(list[0])! == "test-persisted" &&
        (string)featureType.GetField("publicDisplay",flags)!.GetValue(list[0])! == "Custom test text" &&
        (int)featureType.GetField("valueModifier",flags)!.GetValue(list[0])! == 23,
        "round trip preserves the vanilla persistent feature's private value/display fields only");
}
catch (TargetInvocationException e)
{
    throw new InvalidOperationException("Feature snapshot test could not complete outside the Unity game.",e.InnerException);
}
var supply = Get("BetterFeelSupply");
var createDiscount = supply.GetMethod("CreateDeliveryDiscount",flags)!;
var accumulate = holder.GetMethod("AccumulateFeatureStages", flags)!;
var compose = holder.GetMethod("ComposeStagedValue", flags)!;
list.Clear();
var deliveryDiscount = Get("BetterFeelCheckout").GetMethod("DeliveryDiscount",flags)!;
long Quote(long price)
{
    var parts = new object[]{0L,0L,1d,false};
    accumulate.Invoke(disc, parts);
    return (long)compose.Invoke(null,new object[]{price,parts[0],parts[1],parts[2],0,0})!;
}
var playerStore = native.GetType("PlayerStore",true)!;
var inventoryType = native.GetType("GameInventory",true)!;
var placed = holder.GetMethods(flags).Single(m => m.Name.StartsWith("<.ctor>",StringComparison.Ordinal) &&
    m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[]{holder,inventoryType,native.GetType("SlotMarker",true)!}));
void MoveToCounter(string id)
{
    var window = RuntimeHelpers.GetUninitializedObject(native.GetType("PixelWindow",true)!);
    var parents = window.GetType().GetField("<parentItems>k__BackingField",flags)!;
    parents.SetValue(window,Activator.CreateInstance(parents.FieldType));
    var grid = RuntimeHelpers.GetUninitializedObject(native.GetType("GameGridInventory",true)!);
    inventoryType.GetField("identifier",flags)!.SetValue(grid,id);
    inventoryType.GetField("<parent>k__BackingField",flags)!.SetValue(grid,window);
    var parent = holder.GetProperty("parentInventory",flags)!;
    var instance = playerStore.GetField("instance",flags)!;
    var saved = instance.GetValue(null);
    try
    {
        instance.SetValue(null,RuntimeHelpers.GetUninitializedObject(playerStore));
        parent.SetValue(disc,grid);
        placed.Invoke(disc,new object?[]{disc,grid,null});
    }
    finally { parent.SetValue(disc,null); instance.SetValue(null,saved); }
}
foreach (bool finishedTape in new[]{false,true})
{
    var percent = deliveryDiscount.Invoke(null,new object[]{finishedTape})!;
    var delivery = createDiscount.Invoke(null, new object[]{percent,"Supplier discount"})!;
    list.Add(delivery);
    Check((string)featureType.GetField("publicDisplay",flags)!.GetValue(delivery)! == "Supplier discount",
        "native negotiation can show the supplier discount reason");
    if (finishedTape)
        Check(Quote(100)==90 && Quote(250)==225 && Quote(1200)==1080 && Quote(550)==495,
            "finished BetterFeel discs use only the 0.90 factor");
    else
        Check(Quote(100)==95 && Quote(250)==238 && Quote(1200)==1140 && Quote(550)==522,
            "BetterFeel players retain the 0.95 factor with native rounding");
    var surcharge = Add("scalperMarkup","ClientTemporary");
    featureType.GetMethod("SetValueStage")!.Invoke(surcharge,new[]{Enum.Parse(featureType.GetNestedType("ValueStage")!,"Market")});
    featureType.GetMethod("SetPreExposedValueMod")!.Invoke(surcharge,new object[]{25,true});
    Check(Quote(25)==(finishedTape?28:30) && Quote(400)==(finishedTape?450:475),
        "native market markup and supplier discount apply at separate stages");
    MoveToCounter("frontInv");
    Check(list.Count==1 && list[0]==delivery && Quote(400)==(finishedTape?360:380),
        "front counter strips client markup but preserves BetterFeel delivery discount");
    MoveToCounter("backInv");
    Check(list.Count==1 && list[0]==delivery && Quote(400)==(finishedTape?360:380),
        "back counter keeps the same BetterFeel discount for negotiation");
    holder.GetMethod("RemoveFeatureTemporaryBuying",flags)!.Invoke(disc,null);
    Check(list.Count==0 && Quote(400)==400,"native purchase cleanup restores ordinary base price");
}

var machineView = Get("BraindanceMachineView");
var slotType = native.GetType("GameSlotInventory",true)!;
var openType = native.GetType("PixelWindow",true)!;
var fixtureWindow = RuntimeHelpers.GetUninitializedObject(openType);
var fixtureSlot = RuntimeHelpers.GetUninitializedObject(slotType);
var bindings = Array.CreateInstance(slotType,1);
bindings.SetValue(fixtureSlot,0);
int refreshed = 0;
machineView.GetMethod("BindInputs",flags)!.Invoke(null,new object[]{fixtureWindow,(Action)(()=>refreshed++),bindings});
var addHook = (Delegate)slotType.GetProperty("onSlotAddItemEndFunc",flags)!.GetValue(fixtureSlot)!;
var removeHook = (Delegate)slotType.GetProperty("onSlotRemoveItemEndFunc",flags)!.GetValue(fixtureSlot)!;
object?[] SlotArgs(Delegate d) => d.Method.GetParameters().Select(x=>x.ParameterType.IsValueType?Activator.CreateInstance(x.ParameterType):null).ToArray();
addHook.DynamicInvoke(SlotArgs(addHook));
removeHook.DynamicInvoke(SlotArgs(removeHook));
var openHook=(Delegate?)openType.GetProperty("openCallback",flags)?.GetValue(fixtureWindow) ??
    (Delegate?)openType.GetField("openCallback",flags)?.GetValue(fixtureWindow);
openHook!.DynamicInvoke();
Check(refreshed==3,"machine input insertion, removal and reopening each refresh the workload row through native delegates");


var crime = Get("BlackBraindanceCrime");
string CrimeConstant(string key) => (string)crime.GetField(key,flags)!.GetRawConstantValue()!;
string blackCrime = CrimeConstant("CrimeId"), genericCrime = CrimeConstant("GeneralCrimeId");
var tapeType = Get("Tape");
var contentType = Get("RecordingContent");
var editType = Get("EditKind");
var roleType = Get("TapeRole");
var rentalType = Get("RentalMode");
object FixtureTape(bool black, bool mosaic, string role, int level)
{
    var content = contentType.GetMethod("Read", flags)!.Invoke(null, new object[] {"theft", "", "",
        Enum.Parse(editType,mosaic ? "Mosaic":"None"), black, false, 600, level, Enum.Parse(rentalType,"None"), false})!;
    return tapeType.GetConstructors(flags).Single().Invoke(new object[] {Guid.NewGuid(),Enum.Parse(roleType,role),
        3,Guid.NewGuid(),Guid.NewGuid(),Guid.Empty,Guid.Empty,content});
}
var hint = Get("BlackLampTip");
bool Qualifies(int sales,double rep,bool told=false,bool sawSupplier=false) =>
    (bool)hint.GetMethod("Qualified",flags)!.Invoke(null,new object[]{sales,rep,told,sawSupplier})!;
bool CountsForHint(object tape,int price) =>
    (bool)hint.GetMethod("Counts",flags)!.Invoke(null,new object[]{tape,price})!;
Check(!Qualifies(2,10) && !Qualifies(3,9.99) && Qualifies(3,10) &&
      !Qualifies(4,20,told:true) && !Qualifies(4,20,sawSupplier:true),
    "Black Market tip requires three paid discs and ten reputation, and skips informed players");
var rentalHintContent = contentType.GetMethod("Read", flags)!.Invoke(null, new object[] {"food", "", "",
    Enum.Parse(editType,"None"), false, false, 250, 0, Enum.Parse(rentalType,"Standard"), false})!;
var rentalHintTape = tapeType.GetConstructors(flags).Single().Invoke(new object[] {Guid.NewGuid(),Enum.Parse(roleType,"Finished"),
    3,Guid.NewGuid(),Guid.NewGuid(),Guid.Empty,Guid.Empty,rentalHintContent});
Check(CountsForHint(FixtureTape(false,false,"Finished",0),150) &&
      !CountsForHint(FixtureTape(false,false,"Finished",0),0) &&
      !CountsForHint(FixtureTape(false,false,"Raw",0),150) &&
      !CountsForHint(FixtureTape(true,true,"Finished",1),150) &&
      !CountsForHint(rentalHintTape,150),
    "tip progress counts paid ordinary finished discs, not rentals, masters, freebies or masked black discs");
string Classify(string code, object? tape) => (string)crime.GetMethod("ClassifyTape",flags)!.Invoke(null,new[]{code,tape})!;
Check(Enumerable.Range(1,3).All(level => Classify(genericCrime,FixtureTape(true,false,"Finished",level)) == blackCrime),
    "finished contraband Braindance at each native severity uses its own crime ID");
Check(Classify(genericCrime,FixtureTape(true,true,"Finished",1)) == genericCrime &&
      Classify(genericCrime,FixtureTape(false,false,"Finished",0)) == genericCrime &&
      Classify(genericCrime,FixtureTape(true,false,"Raw",1)) == genericCrime &&
      Classify(genericCrime,null) == genericCrime &&
      Classify("FENCING",FixtureTape(true,false,"Finished",1)) == "FENCING",
    "ordinary tapes, masked tapes, raw media, other goods and fencing do not get redirected");
var sec = native.GetType("SecData",true)!;
var harmonyAssembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir,"0Harmony.dll"));
var processor = harmonyAssembly.GetType("HarmonyLib.PatchProcessor",true)!;
var getIL = processor.GetMethods(flags).Single(m=>m.Name=="GetOriginalInstructions" && m.GetParameters().Length==2 && m.GetParameters()[1].ParameterType==typeof(System.Reflection.Emit.ILGenerator));
var original = sec.GetMethod("CheckSoldContraband",flags)!;
var ins = getIL.Invoke(null,new object?[]{original,null})!;
var patch = crime.GetNestedType("SaleCrimePatch",BindingFlags.NonPublic)!;
var rewritten = ((System.Collections.IEnumerable)patch.GetMethod("Transpiler",flags)!.Invoke(null,new[]{ins})!).Cast<object>().ToList();
var originalList = ((System.Collections.IEnumerable)ins).Cast<object>().ToList();
var ci = harmonyAssembly.GetType("HarmonyLib.CodeInstruction",true)!;
object? Operand(object node) => ci.GetField("operand")!.GetValue(node);
var queueMethod = native.GetType("StoreClientManager",true)!.GetMethod("HandleNormalClient",flags)!;
var nativeQueue = ((System.Collections.IEnumerable)getIL.Invoke(null,new object?[]{queueMethod,null})!).Cast<object>().ToList();
var signQueueType = Get("BuybackSign");
var queuePatch = signQueueType.GetNestedType("NormalInvitations",BindingFlags.NonPublic)!.GetMethod("Transpiler",flags)!;
object QueueInstructions(IEnumerable<object> ops)
{
    var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(ci))!;
    foreach (var op in ops) list.Add(op);
    return list;
}
int QueueCall(List<object> ops, string method) => ops.FindIndex(op => Operand(op) is MethodInfo m && m.Name==method);
// The original price call must remain recognizable to other transpilers, in either order.
var forecastMethod = native.GetType("ShowcaseHelper",true)!.GetMethod("GetDisplayCaseType",flags)!;
var forecastCode = getIL.Invoke(null,new object?[]{forecastMethod,null})!;
var beforeForecast = ((System.Collections.IEnumerable)forecastCode).Cast<object>().ToList();
var forecastOperands = beforeForecast.Select(Operand).ToArray();
var forecastPatch = Get("BraindanceBuyers+AddBraindanceToNativeRanking").GetMethod("Transpiler",flags)!;
var forecastGenerator = new System.Reflection.Emit.DynamicMethod("ForecastCheck",typeof(void),Type.EmptyTypes).GetILGenerator();
var afterForecast = ((System.Collections.IEnumerable)forecastPatch.Invoke(null,
    new object[]{forecastCode,forecastGenerator})!).Cast<object>().ToList();
int CallsInForecast(string name) => afterForecast.Count(op => Operand(op) is MethodInfo m && m.Name==name);
Check(beforeForecast.SequenceEqual(afterForecast.Where(beforeForecast.Contains)) &&
    forecastOperands.SequenceEqual(beforeForecast.Select(Operand)), "native forecast instructions and operands preserved");
Check(CallsInForecast("StartAdapter")==1 && CallsInForecast("GetTypesByValue")==1 &&
    CallsInForecast("FinishAdapter")==1 &&
    QueueCall(afterForecast,"StartAdapter") < QueueCall(afterForecast,"GetTypesByValue") &&
    QueueCall(afterForecast,"GetTypesByValue") < QueueCall(afterForecast,"FinishAdapter") &&
    QueueCall(afterForecast,"FinishAdapter") < QueueCall(afterForecast,"GetShowcaseTypeVisitorCount"),
    "one original ranking call with stock captured before it and media scored before the native slot limit");
Check(CallsInForecast("get_childItems")==2 && CallsInForecast("Observe")==2 &&
    forecastPatch.DeclaringType!.GetFields(flags).All(f => !f.IsDefined(typeof(ThreadStaticAttribute),false)),
    "both native snapshots reviewed without thread-static state");

List<object> PatchQueue(IEnumerable<object> ops) => ((System.Collections.IEnumerable)queuePatch.Invoke(null,
    new[]{QueueInstructions(ops)})!).Cast<object>().ToList();
bool HasBoundary() => (bool)signQueueType.GetProperty("HasNormalQueueBoundary",flags)!.GetValue(null)!;
var withoutAnchor = nativeQueue.Where(op=>Operand(op) is not MethodInfo m || m.Name!="OnRuinedMachineSignRolled").ToList();
Check(PatchQueue(withoutAnchor).SequenceEqual(withoutAnchor) && !HasBoundary(),
    "unknown native generation layout retains end-of-day fallback");
var patchedQueue = PatchQueue(nativeQueue);
int lane = QueueCall(patchedQueue,"QueueAfterNativeSignGuests");
Check(HasBoundary() && patchedQueue.Count == nativeQueue.Count+2 &&
      lane == QueueCall(patchedQueue,"OnRuinedMachineSignRolled")+2 && lane < QueueCall(patchedQueue,"PickClient") &&
      patchedQueue.Where((_,idx)=>idx!=lane && idx!=lane-1).SequenceEqual(nativeQueue),
    "sign guests enqueue exactly once after native rolls, before generic guests, with native quotas and queue calls intact");
var iCrime = rewritten.FindIndex(node => Equals(Operand(node),genericCrime));
Check(rewritten.Count == originalList.Count + 5 && iCrime >= 0 &&
      Operand(rewritten[iCrime+2]) is MethodInfo classifier && classifier.Name=="ClassifySale" &&
      Operand(rewritten[iCrime+6]) is MethodInfo adjuster && adjuster.Name=="AdjustSaleEvidence" &&
      Operand(rewritten[iCrime+7]) is MethodInfo commitCrime && commitCrime.Name=="CommitCrime",
    "transpiler resolves crime type and adjusts only the native generic contraband record");
int Evidence(string category,string faction,int amount) => (int)crime.GetMethod("AdjustEvidence",flags)!.Invoke(null,new object[]{category,faction,amount})!;
var crimeMultiplier = sec.GetMethod("ApplyCrimeModifier",flags,null,new[]{typeof(string),typeof(int)},null)!;
int VanillaEvidence(string faction,int value) => (int)crimeMultiplier.Invoke(Activator.CreateInstance(sec),new object[]{faction,value})!;
const string marketFaction = "FACTION_BLACK_MARKET";
Check(new[]{0,1,2,3,4,1001,2999,int.MaxValue}.All(v =>
      Evidence(blackCrime,marketFaction,VanillaEvidence(marketFaction,v)) == v/4 &&
      Evidence(genericCrime,marketFaction,VanillaEvidence(marketFaction,v)) == v/2),
    "only black Braindance records one quarter through native Black Market scaling, with integer rounding");
Check(new[]{"FACTION_TOURIST","FACTION_UPPER_LEVEL","FACTION_CARTEL","FACTION_REVOLUTION"}.All(f =>
      Evidence(blackCrime,f,VanillaEvidence(f,1001)) == VanillaEvidence(f,1001)) &&
      Evidence("FENCING",marketFaction,500)==500,
    "tourists, hedonists, other faction rules, and fencing keep native evidence");
var filter = crime.GetNestedType("ContrabandTotalPatch",BindingFlags.NonPublic)!.GetMethod("Prefix",flags)!;
object[] isNew = {blackCrime,false}, isOriginal = {genericCrime,false};
Check(!(bool)filter.Invoke(null,isNew)! && (bool)isNew[1] && (bool)filter.Invoke(null,isOriginal)!,
    "new ID counts as contraband for native penalties, original categories are untouched");
var data = Activator.CreateInstance(sec)!;
var names = (List<string>)sec.GetField("crimeTypes",flags)!.GetValue(data)!;
var amounts = (List<int>)sec.GetField("crimeAmount",flags)!.GetValue(data)!;
var lifetime = (List<int>)sec.GetField("crimeAmountTotal",flags)!.GetValue(data)!;
names.AddRange(new[]{genericCrime,blackCrime}); amounts.AddRange(new[]{125,350}); lifetime.AddRange(new[]{125,550});
Check((int)sec.GetMethod("GetTotalTraffickingCrimes",flags)!.Invoke(data,null)! == 475 &&
      (int)sec.GetMethod("GetTotalCrimeValue",flags)!.Invoke(data,null)! == 475 &&
      (int)sec.GetMethod("GetCrimeIndex",flags)!.Invoke(data,new object[]{blackCrime})! == names.IndexOf(blackCrime) &&
      (int)sec.GetMethod("GetCrimeCount",flags)!.Invoke(data,null)! == 2,
    "native case data keeps separate categories and sums trafficking evidence correctly");
sec.GetMethod("ResetCrime",flags)!.Invoke(data,null);
Check(amounts.All(x=>x==0) && lifetime.TakeLast(2).SequenceEqual(new[]{125,550}),
    "vanilla case reset clears active black braindance evidence but keeps lifetime totals");
var label = CrimeConstant("LabelKey");
var modOut = Path.GetDirectoryName(Path.GetFullPath(args[1]))!;
Check(File.ReadLines(Path.Combine(modOut,"Localization","zh.csv")).Contains(label+",非法走私（黑超梦）") &&
      File.ReadLines(Path.Combine(modOut,"Localization","en.csv")).Contains(label+",Illegal Trafficking (Black Braindance)"),
    "new case name is present in both editable localization files");

var noteVersion = System.Xml.Linq.XDocument.Load(Path.Combine(modOut, "manifest.xml")).Root!.Element("ModVersion")!.Value;
Check(new[] { "zh", "en", "ja", "ru", "es", "pl" }.All(locale =>
    File.ReadLines(Path.Combine(modOut, "Localization", locale + ".csv")).Any(line =>
        line.StartsWith("update_note_body_" + noteVersion + ",", StringComparison.Ordinal))),
    "the installed version has a matching update slip in all six languages");

var retiredFeature="premiumBuy15";
var retiredFactory=Get("EditorCommerce").GetMethod("MakeRetired",flags)!;
var nativeRetired=native.GetType("StoreClientListSpec",true)!.GetMethod("CreateRetiredGunsmith",flags)!;
var nativeChemist=native.GetType("StoreClientListSpec",true)!.GetMethod("CreateRetiredChemist",flags)!;
bool RegistersRetiredFeature(MethodInfo method)
{
    var code=((System.Collections.IEnumerable)getIL.Invoke(null,new object?[]{method,null})!).Cast<object>().ToList();
    for(int i=1;i+1<code.Count;i++)
        if(Equals(Operand(code[i]),retiredFeature) &&
           Operand(code[i-1]) is FieldInfo field && field.Name=="clientItemFeatureBuying" &&
           Operand(code[i+1]) is MethodInfo add && add.Name=="Add") return true;
    return false;
}
Check(RegistersRetiredFeature(retiredFactory) && RegistersRetiredFeature(nativeRetired) && RegistersRetiredFeature(nativeChemist),
    "retired editor uses exactly the same native buyer-feature registration as retired gunsmith and chemist");
var featureFactory=native.GetType("ItemFeatureList",true)!.GetMethod("PremiumBuy15",flags)!;
var featureIL=((System.Collections.IEnumerable)getIL.Invoke(null,new object?[]{featureFactory,null})!).Cast<object>();
Check(featureIL.Any(node=>Operand(node) is FieldInfo field && field.Name=="retiredSupplierMarkup"),
    "native retired supplier feature uses current difficulty setting, not a hardcoded 15 percent");
Check(mod.GetType("BraindanceExpansion.BlackBuyerWholesale")==null,
    "no player-sell wholesale patches remain");
var nego = native.GetType("NegociationUIManager",true)!;

var labelPrefix = Get("NativeCategory+DisplayName").GetMethod("Prefix",flags)!;
foreach (string foreign in new[] {"FOOD","pcc_organ","pcc_kidney_stone","BRAINDANCE_OTHER",""})
{
    object[] unrelated = {foreign,"untouched"};
    Check((bool)labelPrefix.Invoke(null,unrelated)! && (string)unrelated[1]=="untouched",
        "category lookup delegates unrelated keys to their original owner: " + foreign);
}
Check(File.ReadLines(Path.Combine(modOut,"Localization","zh.csv")).Contains("buyback_sign_forecast_type,超梦") &&
      File.ReadLines(Path.Combine(modOut,"Localization","en.csv")).Contains("buyback_sign_forecast_type,Braindance"),
    "both game languages have a seller forecast label");

var smuggler = Get("BlackBraindanceSupplier").GetMethod("StockCount",flags)!;
int StockCount(Func<int,int,int> rng) => (int)smuggler.Invoke(null,new object[]{rng})!;
Check(StockCount((min,max)=>min)==2 && StockCount((min,max)=>max)==3,
    "neon-smuggler delivery draws from 2 to 3 inclusive by default");
var visitorType = native.GetType("StoreClient",true)!;
var visitorId = visitorType.GetField("identifier",flags)!;
var queue = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(visitorType))!;
foreach(string id in new[]{"priority","braindance_expansion_black_supplier","pettyThief","citizen","thief"}) {
    var guest = RuntimeHelpers.GetUninitializedObject(visitorType);
    visitorId.SetValue(guest,id);
    queue.Add(guest);
}
var moved = queue[1];
var reorder = Get("BlackBraindanceSupplier").GetMethod("MoveToEndOfNormalQueue",flags)!;
string[] ExpectedQueue() => queue.Cast<object>().Select(x=>(string)visitorId.GetValue(x)!).ToArray();
var expected = new[]{"priority","pettyThief","citizen","thief","braindance_expansion_black_supplier"};
reorder.Invoke(null,new object[]{queue});
Check(ExpectedQueue().SequenceEqual(expected) && ReferenceEquals(queue[4],moved),
    "same rolled smuggler moves behind normal customers while all other positions stay relative");
reorder.Invoke(null,new object[]{queue});
Check(ExpectedQueue().SequenceEqual(expected),"queue adjustment is idempotent");
queue.RemoveAt(4);
reorder.Invoke(null,new object[]{queue});
Check(ExpectedQueue().SequenceEqual(expected.Take(4)),"no smuggler is added on days the native roll does not queue one");
var dark = Get("DarkLampVisitCooldown");
int Gap(string id) => (int)dark.GetMethod("MinimumGap",flags)!.Invoke(null,new object[]{id})!;
bool Cooling(int last,int day,int gap) => (bool)dark.GetMethod("IsCoolingDown",flags)!.Invoke(null,new object[]{last,day,gap})!;
Check(Gap("braindance_expansion_black_supplier")==4 && Cooling(10,13,4) && !Cooling(10,14,4),
    "black-smuggler can return on day 14, not days 11–13 after visiting on day 10");
var balanceType = Get("Balance");
void Config(string? cfg) => balanceType.GetMethod("Load",flags)!.Invoke(null,new object?[]{cfg,null});
Check(new[]{"foodThief","pettyThief","thief"}.All(id=>Gap(id)==0),
    "vanilla dark lamp odds are unchanged without opt-in");
Config("supply.dark_lamp_native_skip_days=1");
Check(new[]{"foodThief","pettyThief","thief"}.All(id=>Gap(id)==2 && Cooling(10,11,Gap(id)) && !Cooling(10,12,Gap(id))),
    "opted-in legacy dark-lamp visitors skip one whole day");
Config(null);
Check(Gap("braindance_expansion.black_buyer")==0 && Gap("ordinary")==0 &&
      !Cooling(0,10,4) && !Cooling(12,10,4),
    "unrelated visitors and old run data do not cause a cooldown");
var report = Get("ReaderReport");
string RentalKey(string mode) => (string)report.GetMethod("RentalKey",flags)!.Invoke(null,new[]{Enum.Parse(rentalType,mode)})!;
Check(RentalKey("None")=="reader_rental_none" && RentalKey("Standard")=="reader_rental_standard" &&
      RentalKey("Tracked")=="reader_rental_tracked", "reader uses actual rental metadata and distinguishes all three states");
var observed = contentType.GetMethod("Read",flags)!.Invoke(null, new object[] {"food","known,high-fidelity","noise",
    Enum.Parse(editType,"Dolby, PremiumEdit"),false,false,250,0,Enum.Parse(rentalType,"Tracked"),false})!;
Func<string,string> identity = key => key;
var observedTape=tapeType.GetConstructors(flags).Single().Invoke(new object[] {Guid.NewGuid(),Enum.Parse(roleType,"Finished"),
    3,Guid.NewGuid(),Guid.NewGuid(),Guid.Empty,Guid.Empty,observed});
Func<string,int,string> creditFormat = (_,delta) => delta.ToString("+0;-0;0")+" credits";
var rows = (string[])report.GetMethod("DetailLines",flags)!.Invoke(null,new[]{observedTape,(object)identity,(object)creditFormat})!;
Check(rows.Length==8 && rows[0]=="<b>reader_group_extra</b>" &&
      rows[3]=="<b>reader_group_faults</b>" && rows[4].Contains("#E7A087") &&
      rows[5]=="<b>reader_group_edits</b>" && rows[6].Contains("[edit_effect_Dolby]") &&
      rows[7].Contains("[edit_effect_PremiumEdit]") && rows[7].Contains("(+200 credits)"),
    "reader lists priced extras, faults and edits in separate ordered groups");
var emptyRows = (string[])report.GetMethod("DetailLines",flags)!.Invoke(null,
    new[]{FixtureTape(false,false,"Finished",0),(object)identity,(object)creditFormat})!;
Check(emptyRows.Where((_,i)=>i%2==1).SequenceEqual(new[]{"reader_no_extra","reader_no_faults","reader_no_edits"}),
    "all empty groups show dedicated user-facing text");
Check(new[]{"zh.csv","en.csv"}.All(locale => new[]{"reader_no_extra","reader_no_faults","reader_no_edits","reader_no_details"}
      .All(key=>File.ReadLines(Path.Combine(modOut,"Localization",locale)).Any(line=>line.StartsWith(key+"," ,StringComparison.Ordinal)))),
    "both shipped languages contain every empty-reader key");
var themeCatalog = Get("ConfirmedThemeCatalog");
themeCatalog.GetMethod("ReadCatalog", flags)!.Invoke(null,
    new object?[] {File.ReadAllText(Path.Combine(modOut,"Data","confirmed-primary-themes.json")),null});
var classifiedRows = (string[])report.GetMethod("DetailLines",flags)!.Invoke(null,
    new[]{observedTape,(object)identity,(object)creditFormat})!;
Check(classifiedRows.Take(4).SequenceEqual(new[]{"<b>reader_group_classification</b>",
      "<color=#BD9AF2>[tape_classification_life]</color>","<b>reader_group_primary</b>",classifiedRows[3]}) &&
      classifiedRows[3].Contains("[primary_theme_food]"),
    "reader classifies archived discs before showing the original theme");
var readerPanel = Get("ReaderPanel");
var appraiser = Get("RentalAppraiser");
var scanMethod = appraiser.GetMethod("ShowScan",flags)!;
bool NativeCalls(MethodInfo method, string name)
{
    var seq = ((System.Collections.IEnumerable)getIL.Invoke(null,new object?[]{method,null})!).Cast<object>();
    return seq.Any(instruction=>Operand(instruction) is MethodInfo called && called.Name == name);
}
Check(NativeCalls(playerStore.GetMethod("OnItemBought",flags,null,new[]{holder,typeof(int)},null)!,"RemoveFeatureTemporaryBuying"),
    "native purchase clears the delivery discount before resale");
Check(!NativeCalls(scanMethod,"get_IsOpen") && NativeCalls(scanMethod,"Show") &&
      NativeCalls(readerPanel.GetMethod("Show",flags)!,"SetDispute"),
    "scan entry accepts rescans and refreshes current dispute target");
var canMatch = appraiser.GetMethod("CanMatch", flags)!;
var matchLabel = appraiser.GetMethod("MatchLabel", flags)!;
var showReader = readerPanel.GetMethod("Show", flags)!;
Check(NativeCalls(canMatch, "CanTarget") && NativeCalls(canMatch, "IsItemOwned") &&
      NativeCalls(canMatch, "SellerMismatch") && NativeCalls(matchLabel, "CanMatch"),
    "match shows only for a mismatched owned finished disc and revalidates at click time");
Check(NativeCalls(matchLabel, "ApplySellerClaim") && !NativeCalls(matchLabel, "WriteTape") &&
      !NativeCalls(matchLabel, "OnConfrontSuccess") && NativeCalls(matchLabel, "ShowScan") &&
      NativeCalls(showReader, "SetMatch") && NativeCalls(showReader, "SetResult"),
    "match changes only the sticker, refreshes the panel, and rescans replace the action and status");
Check(new[]{"zh.csv","en.csv"}.All(locale => File.ReadLines(Path.Combine(modOut,"Localization",locale))
      .Count(line=>line.StartsWith("reader_match_label,",StringComparison.Ordinal))==1),
    "match button text exists once in each shipped language");
var formatTrait = report.GetMethod("FormatTrait",flags)!;
string Styled(string label, int delta) => (string)formatTrait.Invoke(null,new object[]{label,delta})!;
Check(Styled("A",100)=="<color=#8FCC9A>[A]</color>" &&
      Styled("B",-5)=="<color=#E7A087>[B]</color>" &&
      Styled("<x>",0)=="<color=#9BAFC1>[‹x›]</color>",
    "reader brackets and colors match positive, negative and neutral hover values, with safe labels");
var readerAsset=File.ReadAllBytes(Path.Combine(modOut,"Textures","Paper","bd-content-reader-gui.png"));
Check(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(readerAsset))==
      "2863ABDFA10C3DF15DFFB4E8D304EB5B98D9031944DA263186DE25B9FC83C960", "exact latest user-supplied reader PNG");
var signRules=Get("BuybackRules");
Check((string)signRules.GetField("SpriteKey",flags)!.GetRawConstantValue()! == "braindance_sign_b_on" &&
      (int)signRules.GetProperty("TrialSignBaseValue",flags)!.GetValue(null)! == 300 &&
      Get("BuybackSign").GetNestedType("RefreshOnInventoryChange",BindingFlags.NonPublic) == null,
    "ordinary sign uses only the static B lit sprite and has base value 300");
Check(new[]{"a","b","c"}.All(variant=>new[]{"","_on"}.All(state=>
  File.Exists(Path.Combine(modOut,"Textures","Items","braindance_sign_"+variant+state+".png")))),
  "all six exact sign art slots are reserved in the package");
var turbo = Get("EditorTurboCycle");
var editorInstance = RuntimeHelpers.GetUninitializedObject(disc.GetType());
holder.GetProperty("identifier",flags)!.SetValue(editorInstance,"braindance_editor");
var otherMachine = RuntimeHelpers.GetUninitializedObject(disc.GetType());
holder.GetProperty("identifier",flags)!.SetValue(otherMachine,"braindance_duplicator");
var turboPrefix = turbo.GetMethod("Prefix",flags)!;
var turboFinalize = turbo.GetMethod("Finalizer",flags)!;
bool IsBoosting(object machine) => (bool)turbo.GetMethod("IsBoosting",flags)!.Invoke(null,new[]{machine})!;
object?[] turboArgs = {editorInstance,null};
turboPrefix.Invoke(null,turboArgs);
Check(IsBoosting(editorInstance) && !IsBoosting(otherMachine),"native boost scope applies only to the targeted editor");
object?[] nestedArgs = {otherMachine,null};
turboPrefix.Invoke(null,nestedArgs);
Check(!IsBoosting(editorInstance),"unrelated nested machine does not inherit editor boost");
turboFinalize.Invoke(null,new[]{nestedArgs[1]});
Check(IsBoosting(editorInstance),"nested call restores editor scope");
turboFinalize.Invoke(null,new[]{turboArgs[1]});
Check(!IsBoosting(editorInstance),"boost scope clears before overnight callback and future calls");
var editorCycle = Get("OvernightEditor").GetMethod("Cycle",flags)!;
Check(NativeCalls(editorCycle,"IsBoosting") && NativeCalls(editorCycle,"TryDrawCyclePower") &&
      NativeCalls(editorCycle,"ContinueProgressTypeMachine"),"editor boost removes the daily gate but retains native target energy and progress path");
var bodyDrop = Get("EditorBodyDrop");
var slotMarker = native.GetType("SlotMarker",true)!;
object MakeDropSlot(int count)
{
    var mark=Activator.CreateInstance(slotMarker)!;
    slotMarker.GetField("numTransfer",flags)!.SetValue(mark,count);
    return mark;
}
var firstDrop=MakeDropSlot(1);
var fallbackDrop=MakeDropSlot(1);
var refuseDrop=MakeDropSlot(0);
Type makeDropDelegate=typeof(Func<>).MakeGenericType(slotMarker);
Delegate Drop(Func<object?> f) {
    var expr=System.Linq.Expressions.Expression.Convert(
        System.Linq.Expressions.Expression.Invoke(System.Linq.Expressions.Expression.Constant(f)),slotMarker);
    return System.Linq.Expressions.Expression.Lambda(makeDropDelegate,expr).Compile();
}
var choose=bodyDrop.GetMethod("Choose",flags)!;
Check(ReferenceEquals(firstDrop, choose.Invoke(null,new object[]{Drop(()=>firstDrop),Drop(()=>throw new Exception("unneeded output probe"))})),
    "body drop uses valid input first and does not inspect output");
Check(ReferenceEquals(fallbackDrop,choose.Invoke(null,new object[]{Drop(()=>refuseDrop),Drop(()=>fallbackDrop)})) &&
      choose.Invoke(null,new object[]{Drop(()=>null),Drop(()=>null)})==null,
    "body drop uses output only after input refusal and returns null if both refuse");
Check(NativeCalls(nego.Assembly.GetType("ItemMouseDragHandler",true)!.GetMethod("EndDrag",flags)!,"TryFindOneValidInventorySlot"),
    "original drag release uses the exact body-slot resolver patched by the editor");
ReviewChecks.Run(native,mod,dir,modOut,Check,args.Length==4 && args[2]=="--chips"?args[3]:null);
var shellType=Get("ShellAppearance");
var shellCtor=shellType.GetConstructor(flags,null,new[]{typeof(string),typeof(string),typeof(string)},null)!;
var shellEncode=shellType.GetMethod("Encode",flags)!;
var shellRead=shellType.GetMethod("TryRead",flags)!;
var shellAxis=shellType.GetMethod("WithAxis",flags)!;
var shellCatalog=Get("ShellCatalog");
shellCatalog.GetMethod("Parse",flags)!.Invoke(null,new object[]{File.ReadAllText(Path.Combine(modOut,"Data","shell-printer.json"))});
var shellKnown=shellCatalog.GetMethod("Known",flags)!;
var shellCanPrint=shellCatalog.GetMethod("CanPrint",flags)!;
string EncodeShell(object a)=>(string)shellEncode.Invoke(a,null)!;
var chosenShell=shellCtor.Invoke(new object[]{"classic","slate","wave"});
for(int axis=0;axis<3;axis++)
{
    var partial=shellAxis.Invoke(chosenShell,new object[]{axis,""})!;
    var expectedShell=new[]{"classic","slate","wave"};expectedShell[axis]="";
    var encoded=EncodeShell(partial);
    Check(encoded==string.Join("/",expectedShell),"restoring shell axis "+axis+" preserves other two selectors");
    object?[] readArgs={encoded,null};
    Check((bool)shellRead.Invoke(null,readArgs)! && EncodeShell(readArgs[1]!)==encoded &&
          (bool)shellKnown.Invoke(null,new[]{readArgs[1]})! && (bool)shellCanPrint.Invoke(null,new[]{readArgs[1]})!,
          "partial shell axis "+axis+" survives save and accepts unlocked options");
}
var resetShell=shellCtor.Invoke(new object[]{"","",""});
Check(EncodeShell(resetShell)=="" && (bool)shellCanPrint.Invoke(null,new[]{resetShell})!,"reset all uses native appearance");
var optionCatalog=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(modOut,"Data","shell-printer.json")));
var optionItems=optionCatalog.RootElement.EnumerateArray().ToArray();
var legacyColors=optionItems.Where(x=>x.GetProperty("kind").GetString()=="palettes" &&
    (x.GetProperty("id").GetString()!.StartsWith("native-")||x.GetProperty("id").GetString()!.StartsWith("cinema-"))).ToArray();
Check(legacyColors.Length==26 && legacyColors.All(x=>x.GetProperty("route").GetString()=="starter" && x.GetProperty("colors").GetArrayLength()==4),
    "all 26 legacy palettes are free starter options");
var legacyAllowed=legacyColors.Select(x=>shellCtor.Invoke(new object[]{"",x.GetProperty("id").GetString()!,""})).All(x=>(bool)shellCanPrint.Invoke(null,new[]{x})!);
Check(legacyAllowed,"every native and cinema palette can print without any unlock");
var caseColors=optionItems.Where(x=>x.GetProperty("kind").GetString()=="palettes" && x.GetProperty("id").GetString()!.StartsWith("case-")).ToArray();
var expectedCaseColors=new Dictionary<string,int[]> {
    ["case-luna"]=new[]{0x354F69,0x3C647B,0x5594A5,0x8AD5C8},
    ["case-air"]=new[]{0x8A3B47,0xA24746,0xD66B53,0xF2A56E},
    ["case-sprout"]=new[]{0x2F4C48,0x386357,0x5B9369,0xABD489},
    ["case-chord"]=new[]{0x552C4E,0x793D6C,0xA35B92,0xEC99C6},
    ["case-tide"]=new[]{0x2A3959,0x3C4E83,0x5776A5,0x98C9E2},
    ["case-purr"]=new[]{0x81483F,0xA86744,0xDC9951,0xF8CE82}
};
Check(caseColors.Length==6 && caseColors.All(x=>expectedCaseColors.TryGetValue(x.GetProperty("id").GetString()!,out var colors)
    && x.GetProperty("colors").EnumerateArray().Select(c=>c.GetInt32()).SequenceEqual(colors)
    && x.GetProperty("route").GetString()=="starter" && x.GetProperty("amount").GetInt32()==0),
    "all six authored case palettes retain exact four mask colors and require no unlock");
Check(caseColors.All(x=>(bool)shellCanPrint.Invoke(null,new[]{shellCtor.Invoke(new object[]{"",x.GetProperty("id").GetString()!,""})})!),
    "every authored case palette can print independently of shape unlock");
Check(optionItems.Where(x=>x.GetProperty("kind").GetString()=="palettes").All(x=>File.Exists(Path.Combine(modOut,"Textures","Items","bd-shell-swatch-"+x.GetProperty("id").GetString()+".png"))),
    "each available palette has a dedicated selection swatch");
Check(optionItems.Where(x=>x.GetProperty("kind").GetString()=="screens").All(x=>File.Exists(Path.Combine(modOut,"Textures","Items","bd-shell-option-screen-"+x.GetProperty("id").GetString()+".png"))),
    "all screen selectors use dedicated cropped screen sprites");
var blackEntries=optionItems.Where(x=>x.TryGetProperty("blackOnly",out var b)&&b.GetBoolean()).ToArray();
Check(blackEntries.Count(x=>x.GetProperty("kind").GetString()=="shapes")==4 &&
    blackEntries.Count(x=>x.GetProperty("kind").GetString()=="palettes")==10 &&
    blackEntries.Count(x=>x.GetProperty("kind").GetString()=="screens")==6 &&
    !blackEntries.Any(x=>x.GetProperty("id").GetString() is "xbd-fault" or "xbd-trauma"),
    "approved black case kit contains four shells, ten dual palettes and six permitted glyphs");
Check(new[]{"xbd-caution","xbd-cipher","xbd-spike","xbd-sever"}.All(id=>File.Exists(Path.Combine(modOut,"Textures","Items","bd-shell-compact-"+id+".png"))),
    "narrow aperture variants packaged without clipping original glyphs");
var marketSelection=Get("BraindanceMarketSelection");
Check(NativeCalls(marketSelection.GetMethod("Draw",flags)!,"FitLabel")&&
    NativeCalls(marketSelection.GetMethod("FitLabel",flags)!,"set_overflowMode")&&
    NativeCalls(marketSelection.GetMethod("FitLabel",flags)!,"SetPreferredSize"),
    "market delivery reserves title and label heights and bounds text overflow");
var secondWave=new[]{"prompt","rocket","headset","gem","mask","hourglass","cherry","ghost","flame","saucer","key","loop"};
Check(secondWave.All(id=>optionItems.Any(x=>x.GetProperty("kind").GetString()=="screens"&&x.GetProperty("id").GetString()==id&&
    x.GetProperty("route").GetString()=="starter"&&(!x.TryGetProperty("blackOnly",out var b)||!b.GetBoolean()))&&
    File.Exists(Path.Combine(modOut,"Textures","Items","bd-shell-screen-"+id+".png"))),
    "twelve second-wave ordinary motifs installed as starter options");
var printerPanel=Get("ShellPrinterPanel");
var refreshPrinterRow=printerPanel.GetMethod("RefreshRow",flags)!;
var rowOperands=((System.Collections.IEnumerable)getIL.Invoke(null,new object?[]{refreshPrinterRow,null})!).Cast<object>().Select(Operand).ToArray();
Check(NativeCalls(refreshPrinterRow,"CanClaim")&&!NativeCalls(refreshPrinterRow,"TryClaim")&&
    rowOperands.Contains("shell_unlock_ready")&&rowOperands.Contains("shell_locked")&&
    rowOperands.OfType<FieldInfo>().Any(field=>field.Name=="Good"),
    "printer row shows ready or locked status using manual claim eligibility without claiming");
var fitOffset=printerPanel.GetMethod("FitOffset",flags)!;
(float,float) FitOffset(float w,float h,float bw,float bh,float dx,float dy)=>
    ((float,float))fitOffset.Invoke(null,new object[]{w,h,bw,bh,dx,dy})!;
Check(FitOffset(32,16,80,48,0,0)==(0f,0f)&&FitOffset(12,9,80,48,0,0)==(0f,0f)&&
    FitOffset(32,16,80,48,2,-1)==(5f,-2.5f)&&FitOffset(8,16,52,42,-2,2)==(-5.25f,5.25f),
    "printer optical offsets scale with actual fitted bounds for wide, narrow and header artwork");
Check(NativeCalls(printerPanel.GetMethod("CenterArt",flags)!,"set_pivot")&&
    NativeCalls(printerPanel.GetMethod("Build",flags)!,"CenterArt")&&
    NativeCalls(printerPanel.GetMethod("RefreshRow",flags)!,"CenterArt"),
    "printer header and all three option rows use a center pivot before applying optical offset");
int PageCount(int count)=>(int)printerPanel.GetMethod("PageCount",flags)!.Invoke(null,new object[]{count})!;
int PageFor(int index)=>(int)printerPanel.GetMethod("PageFor",flags)!.Invoke(null,new object[]{index})!;
int Step(int index,int direction,int count)=>(int)printerPanel.GetMethod("StepIndex",flags)!.Invoke(null,new object[]{index,direction,count})!;
Check(Step(3,1,14)==4&&PageFor(Step(3,1,14))==0&&PageFor(Step(4,1,14))==1&&
    Step(5,-1,14)==4&&Step(13,1,14)==0&&Step(0,-1,14)==13&&Step(0,1,0)==-1,
    "printer arrows move one selection and page only when crossing the boundary");
int PageIndex(int page,int slot,int count)=>(int)printerPanel.GetMethod("PageIndex",flags)!.Invoke(null,new object[]{page,slot,count})!;
Check(new[]{1,5,6,14,47,31,18,11,7}.All(count=>Enumerable.Range(0,count).All(i=>PageIndex(PageFor(i),i%5,count)==i) &&
    Enumerable.Range(0,PageCount(count)*5).Count(i=>PageIndex(i/5,i%5,count)>=0)==count),
    "shell printer visible five-item pages cover all catalog options without phantom buttons");
Check(PageIndex(-1,1,14)==-1 && PageIndex(0,5,14)==-1 && PageIndex(2,4,14)==-1,
    "shell printer rejects invalid and trailing empty slots");
Check(File.Exists(Path.Combine(modOut,"Textures","Items","bd-shell-ui-face.png")),
    "shell printer packages dedicated point-filtered housing art");
Check(new[]{"selected","locked","tile","key-start","key-reset","key-close"}.All(key=>File.Exists(Path.Combine(modOut,"Textures","Items","bd-shell-ui-"+key+".png"))),
    "shell printer packages full selection frame, high-contrast lock badge and beveled control skins");
var shellResolve=Get("ShellArt").GetMethod("CreateSprite",flags)!;
Check(NativeCalls(shellResolve,"get_pixelsPerUnit")&&NativeCalls(shellResolve,"get_pivot")&&NativeCalls(shellResolve,"get_rect")&&NativeCalls(shellResolve,"Create"),
    "generated shell sprite inherits native item pixels-per-unit and normalized pivot instead of grid cell size");
Check(NativeCalls(printerPanel.GetMethod("Refresh",flags)!,"Preview")&&
    NativeCalls(printerPanel.GetMethod("DisposePanel",flags)!,"ReleasePreview")&&
    !NativeCalls(Get("ShellArt").GetMethod("Preview",flags)!,"Resolve"),
    "browsing appearance options uses a single disposable preview instead of retaining every generated texture");
var pickFavorite=printerPanel.GetMethod("ApplyFavorite",flags)!;
var renderFavorite=Get("ShellArt").GetMethod("CreateThumbnail",flags)!;
Check(NativeCalls(pickFavorite,"CanPrintFor") && NativeCalls(pickFavorite,"Refresh") &&
    !NativeCalls(pickFavorite,"Submit") && !NativeCalls(pickFavorite,"Invoke") &&
    !NativeCalls(printerPanel.GetMethod("ToggleFavorite",flags)!,"Submit") &&
    NativeCalls(printerPanel.GetMethod("Submit",flags)!,"Invoke"),
    "applying and saving a favorite preview do not start a job; the regular confirmation still submits it");
Check(NativeCalls(renderFavorite,"CreateSprite") && !NativeCalls(renderFavorite,"Resolve") &&
    NativeCalls(printerPanel.GetMethod("ShowFavorites",flags)!,"ReleaseThumbnails") &&
    NativeCalls(printerPanel.GetMethod("DisposePanel",flags)!,"ReleaseThumbnails") &&
    NativeCalls(Get("ShellPrinterPanel+Thumbnail").GetMethod("Release",flags)!,"ReleaseTemporary"),
    "thumbnail textures are temporary, isolated from inventory art, and released on tab exit and close");
Check((bool)Get("BraindanceRetiredSprites").GetMethod("IsRetired",flags)!.Invoke(null,new object[]{"braindance_master_tape","bd-shell-gen-example"})!,
    "save decoder skips unavailable generated asset keys before reconstructing cosmetics from tags");
var printerType=Get("ShellPrinter");
var printerFactory=printerType.GetConstructor(flags,null,Type.EmptyTypes,null)!;
var printerFactoryIL=((System.Collections.IEnumerable)getIL.Invoke(null,new object?[]{printerFactory,null})!).Cast<object>();
Check(printerFactoryIL.Any(i=>Operand(i) is MethodInfo call&&call.Name=="SetupModuleBay")&&
    NativeCalls(printerType.GetMethod("Cycle",flags)!,"OnMachineActioned")&&
    NativeCalls(printerType.GetMethod("Loaded",flags)!,"Restore")&&
    NativeCalls(printerType.GetMethod("Refresh",flags)!,"SyncEffectiveSpeed"),
    "printer uses native module admission, durability, load recalculation and effective speed");
var printerJob=printerType.GetNestedType("Job",BindingFlags.NonPublic)!;
var printerCtor=printerJob.GetConstructor(flags,null,new[]{typeof(Guid),typeof(Guid),shellType,typeof(int)},null)!;
var printerEncode=printerJob.GetMethod("Encode",flags)!;
var printerRead=printerJob.GetMethod("Read",flags)!;
var plannedLook=shellCtor.Invoke(new object[]{"overdrive","native-tech",""});
var queued=printerCtor.Invoke(new object[]{Guid.NewGuid(),Guid.NewGuid(),plannedLook,12});
var plan=(string)printerEncode.Invoke(queued,null)!;
var restoredJob=printerRead.Invoke(null,new object[]{plan});
Check(restoredJob!=null && (string)printerEncode.Invoke(restoredJob,null)! ==plan &&
    EncodeShell(printerJob.GetField("Look",flags)!.GetValue(restoredJob)!)==EncodeShell(plannedLook),
    "queued print job retains the selected appearance through serialization");
Check(NativeCalls(printerType.GetMethod("Refresh",flags)!,"RefreshJobPreview") &&
    NativeCalls(printerType.GetMethod("RefreshJobPreview",flags)!,"Resolve"),
    "native machine refresh renders preview from the queued job");
var previewPosition=printerType.GetMethod("PreviewPosition",flags)!;
var centered=(ValueTuple<int,int>)previewPosition.Invoke(null,new object[]{84,20})!;
Check(centered.Item1==22 && centered.Item2==0 && centered.Item1+40<=84,
    "fixed preview is entirely centered inside the widened native control column");
Check(NativeCalls(printerType.GetMethod("RefreshJobPreview",flags)!,"Validate") &&
      NativeCalls(printerType.GetMethod("RefreshJobPreview",flags)!,"PreviewPosition"),
    "preview refresh validates native layout before placing the image");
var revise=printerType.GetMethod("CanRevise",flags)!;
bool CanRevisePrint(bool handling,bool pending,int progress)=>(bool)revise.Invoke(null,new object[]{handling,pending,progress})!;
Check(CanRevisePrint(false,false,0)&&CanRevisePrint(false,true,0),"unstarted and queued print plans remain editable");
Check(!CanRevisePrint(true,true,0)&&!CanRevisePrint(false,true,1)&&!CanRevisePrint(false,true,12),"printing and completed-but-blocked plans cannot be changed");
Check(NativeCalls(printerType.GetMethod("Refresh",flags)!,"SetHidden"),"active printing hides the appearance selection button");
var irregularShapes=optionItems.Where(x=>x.GetProperty("kind").GetString()=="shapes"&&
    x.TryGetProperty("irregularScreen",out var flag)&&flag.GetBoolean()).ToArray();
Check(irregularShapes.Length==10 && optionItems.Count(x=>x.GetProperty("kind").GetString()=="shapes")==17,
    "all ten irregular shells included without dropping previous seven");
Check(irregularShapes.All(x=>new[]{"aperture","shape","mask","option-shape"}.All(part=>
    File.Exists(Path.Combine(modOut,"Textures","Items","bd-shell-"+part+"-"+x.GetProperty("id").GetString()+".png")))),
    "each irregular shell has its exact aperture, mask, base and authored thumbnail");
Console.WriteLine($"PASS {count} release audit assertions");
