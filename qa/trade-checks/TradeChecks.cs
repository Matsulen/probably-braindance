using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Collections;
using System.Reflection.Emit;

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
var harmonyAssembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir,"0Harmony.dll"));
var processor = harmonyAssembly.GetType("HarmonyLib.PatchProcessor",true)!;
var getIL = processor.GetMethods(flags).Single(m=>m.Name=="GetOriginalInstructions" && m.GetParameters().Length==2 && m.GetParameters()[1].ParameterType==typeof(System.Reflection.Emit.ILGenerator));
var ci = harmonyAssembly.GetType("HarmonyLib.CodeInstruction",true)!;
object? Operand(object node) => ci.GetField("operand")!.GetValue(node);
Check(mod.GetType("BraindanceExpansion.BlackBuyerWholesale")==null,
    "player-selling batch price override removed");
var nativePercent = native.GetType("RNG",true)!.GetMethod("CalculatePercentageOff",flags)!;
var nego = native.GetType("NegociationUIManager",true)!;
IList Source(string target) => (IList)getIL.Invoke(null,new object?[]{nego.GetMethod(target,flags),null})!;
bool Calls(object node,string name) => Operand(node) is MethodInfo method && method.Name==name;
bool CallsName(List<object> instructions,string name,Type owner) =>
    instructions.Any(node=>Operand(node) is MethodInfo method && method.Name==name && method.DeclaringType==owner);
var shown=Source("BuildBuying").Cast<object>().ToList();
Check(CallsName(shown,"SumNegociatedValue",nego) &&
      CallsName(Source("GetMultiSellValue").Cast<object>().ToList(),"SumNegociatedValue",nego) &&
      Source("SellMultiple").Cast<object>().Any(node=>Calls(node,"SellItem")),
      "native single and batch sale calculations remain intact");

var clientType=native.GetType("StoreClient")!;
object Client(string id) {
    object c=RuntimeHelpers.GetUninitializedObject(clientType);
    clientType.GetField("identifier",flags)!.SetValue(c,id);
    return c;
}
var household = Client("citizenHousehold");
var basic=Client(Buyer(250,14)!);
// Exercise the same StoreClient identities, TagSpec and buying predicate as the tablet.
// With no Unity localization scene, ModHelper returns the requested key verbatim.
void CheckBuyerThemes()
{
    var buyers=Get("BraindanceBuyers");
    var row=buyers.GetNestedType("BuyerThemeRow",flags)!;
    var enabled=buyers.GetField("enabled",flags)!;
    var before=enabled.GetValue(null);
    var requests=buyers.GetField("Requests",flags)!.GetValue(null)!;
    var requestType=buyers.GetNestedType("TabletRequest",flags)!;
    var configure=Get("Balance").GetMethod("Load",flags)!;
    var styles=native.GetType("TabletStyle",true)!;
    var warned=(HashSet<string>)native.GetType("ModHelper",true)!.GetField("warnedLocalizationKeys",flags)!.GetValue(null)!;
    string[] topics={"romance","luxury-life","star-date"};
    foreach(var id in topics) warned.Add("braindance_expansion:primary_theme_"+id);
    foreach(var extra in new[]{"clear-audio","heavy-gore"}) warned.Add("braindance_expansion:content_"+extra);
    object Guest(string id)
    {
        var visitor=Client(id);
        var intent=clientType.GetField("clientIntent",flags)!;
        intent.SetValue(visitor,Enum.Parse(intent.FieldType,"BUY"));
        clientType.GetField("attractedType",flags)!.SetValue(visitor,"BRAINDANCE_EXPANSION_MEDIA");
        return visitor;
    }
    void Remember(object visitor,string theme,string extra,bool black=false,string classification="")
    {
        var req=Activator.CreateInstance(requestType,flags,null,new object[]{classification,theme,extra,black},null)!;
        requests.GetType().GetMethod("Add",flags)!.Invoke(requests,new[]{visitor,req});
    }
    (Array? Classification,Array? Themes,Array? Bonus) Tags(object? visitor)
    {
        var tags=(ITuple)row.GetMethod("Tags",flags)!.Invoke(null,new[]{visitor})!;
        return ((Array?)tags[0],(Array?)tags[1],(Array?)tags[2]);
    }
    object Field(object tag,string name)=>tag.GetType().GetField(name,flags)!.GetValue(tag)!;
    try
    {
        enabled.SetValue(null,true);
        Check(CallsName(shown,"BuildInfoBlock",nego) && Source("Rebuild").Cast<object>().Any(node=>Calls(node,"LayoutSection")),
            "native buyer layout still consumes the info block");
        Check(Tags(null)==default && Tags(household)==default && Tags(Guest("braindance_expansion.black_buyer"))==default,
            "a generic attraction, unrelated customer or absent buyer cannot invent a requested theme");
        warned.Add("braindance_expansion:tape_classification_life");
        foreach(var value in new[]{100,500,1100})
        {
            var visitor=Guest(Buyer(value,14)!);
            var id=topics[value==100?0:value==500?1:2];
            var expected=new[]{"primary_theme_"+id};
            Remember(visitor,id,"clear-audio",classification:"life");
            bool Matches()=>Tags(visitor).Themes!.Cast<object>().Select(t=>(string)Field(t,"text")).SequenceEqual(expected);
            Check(Matches() && Matches() && Tags(Guest(Buyer(value,14)!))==default,
                 $"one theme label survives a redraw and stay local to one visit at display value {value}");
            Check(Tags(visitor).Themes!.Cast<object>().All(t=>
                Field(t,"background").Equals(styles.GetField("TAG_INTEREST_BG",flags)!.GetValue(null)) &&
                Field(t,"textColor").Equals(styles.GetField("TAG_INTEREST_TEXT",flags)!.GetValue(null))),
                "theme chips use both native interest colors");
            var category=Tags(visitor).Classification!.Cast<object>().Single();
            Check((string)Field(category,"text")=="tape_classification_life" &&
                !Field(category,"textColor").Equals(styles.GetField("TAG_INTEREST_TEXT",flags)!.GetValue(null)) &&
                !Field(category,"textColor").Equals(styles.GetField("TAG_VARIETY_TEXT",flags)!.GetValue(null)),
                "classification has an independent display color");
            var bonus=Tags(visitor).Bonus!.Cast<object>().Single();
            Check((string)Field(bonus,"text")=="content_clear-audio" &&
                Field(bonus,"background").Equals(styles.GetField("TAG_VARIETY_BG",flags)!.GetValue(null)) &&
                Field(bonus,"textColor").Equals(styles.GetField("TAG_VARIETY_TEXT",flags)!.GetValue(null)),
                "one requested bonus has its own localized label and native purple colors");
            clientType.GetField("isBusinessComplete",flags)!.SetValue(visitor,true);
            Check(Tags(visitor)==default,"a completed transaction cannot retain either request row");
            clientType.GetField("isBusinessComplete",flags)!.SetValue(visitor,false);
            enabled.SetValue(null,false);
            Check(Tags(visitor)==default,"disabling buyer support leaves the native panel alone");
            enabled.SetValue(null,true);
            requests.GetType().GetMethod("Remove",new[]{clientType})!.Invoke(requests,new[]{visitor});
            Check(Tags(visitor)==default,"withdrawing the visit's preferences removes all tags");
        }
        var blackRequest=Guest("braindance_expansion.black_buyer");
        Remember(blackRequest,"","heavy-gore",true);
        var onlyBonus=Tags(blackRequest);
        Check(onlyBonus.Themes==null && (string)Field(onlyBonus.Bonus!.Cast<object>().Single(),"text")=="content_heavy-gore",
            "a black buyer can request a bonus alone without inventing a primary theme");
        var unnamed=Guest(Buyer(100,14)!);
        Remember(unnamed,"","clear-audio");
        Check(Tags(unnamed)==default,"an ordinary request without a primary cannot earn a bonus");
        var plain=Guest(Buyer(100,14)!);
        Remember(plain,topics[0],"");
        Check(Tags(plain).Themes?.Length==1 && Tags(plain).Bonus==null,"an empty extra never creates an empty label");
        configure.Invoke(null,new object?[]{"buyers.match.finalPricePercent=100\nbuyers.ordinary.themeExtraPricePercent=100",null});
        var noTip=Guest("braindance_expansion.black_buyer");
        Remember(noTip,"","heavy-gore",true);
        Check(Tags(noTip)==default,"a disabled black premium has no row");
        var noExtra=Guest(Buyer(1100,14)!);
        Remember(noExtra,topics[0],"clear-audio");
        Check(Tags(noExtra).Themes?.Length==1 && Tags(noExtra).Bonus==null,
            "equal theme-only and combined prices retain the themes without claiming an extra premium");
    }
    finally { configure.Invoke(null,new object?[]{null,null}); enabled.SetValue(null,before); }
}
CheckBuyerThemes();

var checkGen=native.GetType("StoreClientManager")!.GetNestedTypes(flags).Select(t=>t.GetMethod("<ClientGenCheck>b__0",flags)).Single(m=>m!=null)!;
foreach(var queue in new[]{new[]{household,basic},new[]{basic,household}}) {
    var ctx=RuntimeHelpers.GetUninitializedObject(checkGen.DeclaringType!);
    var ids=new HashSet<string>();
    checkGen.DeclaringType!.GetField("seenIdentifiers",flags)!.SetValue(ctx,ids);
    Check(queue.All(client=>!(bool)checkGen.Invoke(ctx,new[]{client})!) && ids.Count==2,
        "native dedup predicate keeps both showcase categories in this ordering");
}
var smuggler=Get("BlackBraindanceSupplier").GetMethod("ConfigureWholesale",flags)!;
var intent=clientType.GetField("clientIntent",flags)!;
object Guest(string kind)
{
    var c=Client("fixture");
    intent.SetValue(c,Enum.Parse(intent.FieldType,kind));
    return c;
}
bool Offered(object c)=>(bool)clientType.GetField("isOfferWholesale",flags)!.GetValue(c)!;
int Rate(object c)=>(int)clientType.GetField("wholesaleDiscount",flags)!.GetValue(c)!;
foreach(var kind in new[]{"BUY","SELL"})
foreach(int listed in new[]{0,1,2,3})
foreach(bool max in new[]{false,true})
{
    var c=Guest(kind);
    int calls=0;
    smuggler.Invoke(null,new object[]{c,listed,(Func<int,int,int>)((lo,hi)=>{calls++;return max?hi:lo;})});
    bool expected=kind=="SELL" && listed>=2;
    Check(Offered(c)==expected && calls==(expected?1:0) &&
        (!expected || Rate(c)==(max?-20:-10)),
        $"native wholesale only for player purchasing actual listed stock: {kind}/{listed}/{max}");
}
Check(Enumerable.Range(10,11).All(rate=>(int)nativePercent.Invoke(null,new object[]{5000,-rate})! ==5000-50*rate),
    "native incoming basket discount 5000 => 4000–4500; outgoing quote is unchanged");

var checkout=Get("BetterFeelCheckout");
var chipType=Get("BetterFeelChips");
var line=checkout.GetMethod("NativeLinePrice",flags)!;
var config=Get("Balance").GetMethod("Load",flags)!;
var totalPrice=checkout.GetProperty("IntroPairPrice",flags)!;
bool parity=true;
int tested=0;
foreach(int explicitPrice in new[]{1,2,9,10,11,100,101,102,109,110,999999,1000000})
foreach(int hiddenPrice in new[]{1,3,200,300,301,309,999997,1000000})
foreach(int discount in Enumerable.Range(0,96)){
    config.Invoke(null,new object?[]{$"items.chip_explicit_ad_price={explicitPrice}\nitems.chip_hidden_ad_price={hiddenPrice}\nbetterfeel.first_pair_discount={discount}",null});
    int Quote(int value)=>(int)nativePercent.Invoke(null,new object[]{value,-discount})!;
    int Line(string chip)=>(int)line.Invoke(null,new[]{Enum.Parse(chipType,chip),true})!;
    parity &= (int)totalPrice.GetValue(null)! == Quote(explicitPrice+hiddenPrice) &&
        Line("Explicit")==Quote(explicitPrice) && Line("Hidden")==Quote(hiddenPrice);
    tested++;
}
Check(parity,$"{tested} chip price and discount combinations match native basket and per-item rounding");
Console.WriteLine($"Passed {count} checks.");
