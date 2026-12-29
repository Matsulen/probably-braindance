// Offline-only game boundary. No file I/O, real stores, or game startup.
namespace HarmonyLib
{
    static class AccessTools { public static Type? TypeByName(string name) => Type.GetType(name); }
    sealed class HarmonyPatch(Type owner, string name, params Type[] args) : Attribute
    {
        public bool Targets(Type type, string method) =>
            owner == type && name == method && args.SequenceEqual(new[]{typeof(bool)});
    }
}
namespace UnityEngine
{
    static class Random
    {
        public static List<int> Calls = new();
        public static int First, Later;
        public static int Range(int min, int max)
        {
            Calls.Add(max);
            return Calls.Count == 1 ? First : Later % max;
        }
    }
}

namespace BraindanceExpansion
{
    static class ExpansionMod
    {
        public const string Id = "braindance_expansion", OvernightEditorId = "braindance_editor";
        public const string CarrierId="braindance_carrier", MasterId="braindance_master_tape",MachineId="braindance_duplicator";
        public static string L(string key) => key;
        public static string L(string key, int count) => key + count;
        public static Tape? ReadTape(GameItem item)=>item.Tape;
        public static void WriteTape(GameItem item,Tape tape)=>item.Tape=tape;
    }
    static class Balance {
        public static object Revision { get; } = new object();
        public static int Int(string key, int d, int min, int max, string desc) => d;
        public static long SpeedScale(int performance,int quality)=>10000;
    }
    static class BraindanceStorage
    {
        public const string Id="braindance_storage_case";
        public static EditorStockProduct Listing = new(Id,"storage",()=>42);
    }
    static class RentalAppraiser
    {
        public const string Id="braindance_rental_appraiser";
        public static EditorStockProduct Listing = new(Id,"rental_scanner_name",()=>500);
    }
    static class ConfirmedThemeCatalog
    {
        public static bool Load(ModLog? log)=>true;
        public static PrimaryDefinition[] Ordinary()=>[new PrimaryDefinition("racing","飙车",false,0,250,0,0,0)];
    }
    static class PlayerCatalog
    {
        public const string BasicId="braindance_player_bdd_100",CarbonId="braindance_player_bdd_3007x",LimitedId="braindance_player_bdd_lx";
    }
    static class StoreClientList
    {
        public static void PlaceInventorInventory(bool inShop) {}
        public static void AddScavGeneralStock() {}
        public static void CreateThief() {}
    }
    class NegociationUIManager
    {
        public static NegociationUIManager? Instance=>null;
        public void RefreshUI() {}
    }
    class StartingScenario
    {
        public string id="";
        public bool IsMod=>true;
        public static List<StartingScenario> GetVisible()=>new();
    }
    static class ItemFeatureHelper
    {
        public static GameItem SetShabby(GameItem item){ item.Shabby=true; return item; }
    }
    static class PowerHelper { public static void SetPowerSourceAt(GameItem cell,int charge)=>cell.Charge=charge; }
    static class DirectoryMaster { public static GameItem Item(string id,bool native)=>new(id); }
    enum ActorTier { Upper, Dark }
    static class ActorAppointments
    {
        public const string UpperId="upper", DarkId="dark";
        public static void ScheduleFirst(ActorTier tier) { }
    }
    static class ActorPortraitPools { public static string ForRetiredEditor()=>"editor"; }
    class ModLog
    {
        public readonly List<string> Messages = new();
        public void Log(string text)=>Messages.Add(text);
        public void Warning(string text)=>Messages.Add(text);
    }

    class GameItem(string id)
    {
        public string identifier = id;
        public string name="", shortDescription="", Sprite="", GameType="";
        public Action<GameItem>? onLoaded;
        public HashSet<string> Tags=new();
        public void SetSpriteAndShape(string path,string sprite) => Sprite=path+":"+sprite;
        public void SetGameItemType(string type) => GameType=type;
        public bool EnableTag(string tag){Tags.Add(tag);return true;}
        public Tape? Tape;
        public bool Shabby;
        public int Charge;
        public int ReadTagInt(string key)=>key=="power_source_item_max_energy"?100:0;
        public void ModifyTag(string key,Action<TagState> set,bool skipValidate){}
        public int unitCount=1, unitBaseValue;
        public GameInventory? parentInventory;
        public object? contentWindow;
        public bool Guide, Owned, Destroyed, Receipt, UnpaidParent;
        public string[] Programs=[];
        public Action? onActivateSlotItemFunc;
        public bool IsTag(string name) => name=="GUIDE_PAPER_TAG" && Guide || name=="BOUGHT_PRICE_TAG" && Receipt || Tags.Contains(name);
        public void Destroy() { if (parentInventory != null || Destroyed) throw new InvalidOperationException("Bad cleanup"); Destroyed=true; }
        public void SetValue(int value) {}
    }
    class TagState
    {
        public void SetInt(int value){}
        public void SetEnabled(bool on){}
    }
    class GameInventory
    {
        public int Capacity=20;
        public List<GameItem> Items = new();
        public GameItem? GetParentItem()=>null;
        public bool MayHaveValidInventorySlot(GameItem item)=>Items.Count<Capacity;
        public Slot TryFindOneValidInventorySlot(GameItem item)=>new(this,item);
    }
    class Slot(GameInventory grid, GameItem item)
    {
        public GameInventory inventory=>grid;
        public int numTransfer=>1;
        public GameItem? targetItem=>null;
        public int TryAcceptOnce(int amount)
        {
            if (!grid.MayHaveValidInventorySlot(item) || amount!=1 || item.Destroyed) return 0;
            grid.Items.Add(item);
            item.parentInventory=grid;
            return 1;
        }
    }
    class EmporiumEntry
    {
        public static EmporiumEntry Instance = new();
        public GameInventory invElement=new(), backInvinvElement=new(), frontInvinvElement=new();
        public List<GameItem> GetAllOwnedItems(bool includeFront,bool includeChildren)=>
            !includeFront && includeChildren ? [..invElement.Items, ..backInvinvElement.Items] :
            throw new InvalidOperationException("Wrong inventory query");
        public GameInventory? showcaseElement=>null;
        public GameInventory? hiddenElement=>null;
        public GameInventory? vendingMachineElement=>null;
        public GameInventory? vendingFountainElement=>null;
        public GameInventory? docInvElement=>null;
        public GameInventory? hirelingInv=>null;
        public GameInventory? cassettePlayerElement=>null;
        public GameInventory? stashHolderElement=>null;
    }
    static class GraphUtils
    {
        public static GameInventory? LastCenteredGrid;
        public static int TryAcceptAllMid(GameInventory grid,GameItem item,int count)
        {
            LastCenteredGrid=grid;
            return count-grid.TryFindOneValidInventorySlot(item).TryAcceptOnce(count);
        }
    }
    static class TypeHelper { public const string DOCUMENT="DOCUMENT"; }
    static class ItemDirectory { public static GameItem CreateEmptyItem(string id)=>new(id); }
    static class BookHelper { public static void InitPaperGuide(GameItem item){} }
    static class ProgrammableEditChip
    {
        public static bool Usable(GameItem chip)=>GeneralHelper.IsItemEffectivelyOwned(chip);
        public static EditorStockProduct? Recipe(string id)=>EditorCommerceRules.TryGetChip(id,out var chip) &&
            chip.Edit!=EditKind.RoughCut ? chip : null;
        public static List<string> Memory(GameItem chip)=>[..chip.Programs];
    }
    static class GeneralHelper
    {
        public const string IMPORTANT_TAG="IMPORTANT_TAG";
        public static bool IsItemOwned(GameItem item)=>item.Owned;
        public static bool IsItemEffectivelyOwned(GameItem item)=>item.Owned && !item.UnpaidParent;
        public static bool MayPlayerInsertInto(GameInventory grid)=>true;
    }
    static class HiddenStashHelper
    {
        public static List<GameItem> Parked = new();
        public static List<GameItem> GetParkedItems()=>Parked;
    }

    static class ModHook
    {
        public static Action<List<GameItem>>? OnPlaceInventorInventoryItemLate;
        public static Action? OnGameLoadedInit, OnGameLoadedLate, OnShutterOpenedLate;
        public static Action<string>? OnNewGameStarted, OnNetworkUpgradeUnlocked;
        public static Action<StoreClientManager>? OnGenerateCustomerVeryLate;
    }
    static class NewGameData { public enum StartType { MODDED } }
    static class SpecialistHelper
    {
        public static readonly Dictionary<string,string> UpgradeGroups = new();
        public static readonly Dictionary<string,NewGameData.StartType[]> GroupOwners = new();
    }
    static class RNG
    {
        public static readonly List<int> Chances = new();
        public static int Result = 99;
        public static bool Roll(int chance)
        {
            Chances.Add(chance);
            return Result < chance;
        }
    }
    class NetworkUpgrade
    {
        public static int JacksonLevel;
        public static bool IsJackson1Unlocked()=>JacksonLevel>=1;
        public static bool IsJackson2Unlocked()=>JacksonLevel>=2;
        public static Dictionary<string, NetworkUpgrade> Definitions = new();
        public static NetworkUpgrade? GetDefinition(string id)=>Definitions.GetValueOrDefault(id);
        public string source="", tab="", subtitle="", iconKey="";
        public int cost;
        public bool IsUnlocked()=>purchased;
        public static void MarkUnlockedSilently(string id)=>PlayerStore.Instance.networkUpgrade[id].purchased=true;
        public bool recommended=false, purchased=false;
        public Func<string>? titleProvider,descriptionProvider,subtitleProvider,alreadyBoughtProvider=null;
        public List<string> prerequisite=new();
        public Action? Unlock;
    }
    static class ModHelper
    {
        public static Dictionary<string,int> Data=new();
        public static bool Shop;
        public static Action? OnStart;
        public static void AddStartingScenario(string mod,string id,Func<string> title,Func<string> desc,
            Func<string>[] list,Action start,string iconKey)=>OnStart=start;
        public static void RemoveStartingScenarios(string mod)=>OnStart=null;
        public static bool IsStartingScenario(string scenario)=>Shop && scenario==BraindanceSpecialization.Id;
        public static void SetModDataInt(string mod,string key,int value)=>Data[key]=value;
        public static int GetModDataInt(string mod,string key,int fallback)=>Data.GetValueOrDefault(key,fallback);
        public static void SetItemOwnerShip(GameItem item,bool value)=>item.Owned=value;
        public static void SetClientSource(StoreClient c,string id){}
        public static void RemoveNetworkUpgrades(string mod)=>NetworkUpgrade.Definitions.Clear();
        public static void AddNetworkUpgrade(string mod,string id,int cost,string subtitle,Func<string> title,Func<string> desc,Action unlock,
            string tab,string iconKey,Func<string> subtitleLabel,bool recommended,string[]? prerequisites=null)
        {
            var cfg=new NetworkUpgrade {source=mod, cost=cost, subtitle=subtitle,titleProvider=title,descriptionProvider=desc,
                Unlock=unlock,prerequisite=prerequisites?.ToList() ?? new()};
            NetworkUpgrade.Definitions[id]=cfg;
            PlayerStore.Instance.networkUpgrade.TryAdd(id, new NetworkUpgrade());
        }
        public static bool IsNetworkUpgradeUnlocked(string id)=>PlayerStore.Instance.networkUpgrade[id].purchased;
        public static void Purchase(string id)
        {
            PlayerStore.Instance.networkUpgrade[id].purchased=true;
            NetworkUpgrade.Definitions[id].Unlock!();
            ModHook.OnNetworkUpgradeUnlocked!(id);
        }
        public static GameItem ValidCutter()=>new("braindance_rough_cutter"){contentWindow=new object()};
        public static Func<GameItem> CutterFactory=ValidCutter;
        public static int CutterCalls;
        public static bool CopyDocumentRegistered;
        public static GameItem SpawnItem(string id)
        {
            if(id==CopyLicenseDocument.Id && CopyDocumentRegistered) return CopyLicenseDocument.Create();
            if(id==ExpansionMod.OvernightEditorId) return new(id){contentWindow=new()};
            if(id==ExpansionMod.MasterId) return new(id){Tape=Tape.Raw(Guid.NewGuid(),2)};
            if(id!=EditorServiceRules.RoughCutterId) return new(id);
            CutterCalls++;
            return CutterFactory();
        }
        public static GameItem Valid()=>new("braindance_expansion_editor_handbook"){Guide=true,onActivateSlotItemFunc=()=>{}};
        public static Func<GameItem?> Factory=Valid;
        public static int PaperCalls;
        public static GameItem? SpawnPaperItem(string mod,string book)
        {
            if(mod!="braindance_expansion" || book!="editor_handbook") throw new Exception("Wrong book key");
            PaperCalls++;
            return Factory();
        }
    }
    class PlayerStore
    {
        public static PlayerStore Instance=new();
        public void OnItemBought(GameItem item,int price) { item.Owned=true; item.Receipt=true; }
        public NewGameData.StartType startType = NewGameData.StartType.MODDED;
        public int Cash=999;
        public int GetCash()=>Cash;
        public void ModCash(int delta,bool visible)=>Cash+=delta;
        public static bool HasInstance=>true;
        public StoreClient? currentClientInstance;
        public Dictionary<string, NetworkUpgrade> networkUpgrade=new();
        public List<string> Attempts=new(), Stock=new();
        public bool AcceptProducts=true,AcceptBook=true,AcceptCutter=true;
        public bool TryAddDirectSellingItemToTable(string id)
        {
            if(id==EditorServiceRules.HandbookId) throw new Exception("Unverified paper stock");
            if(id==EditorServiceRules.RoughCutterId) throw new Exception("Unverified cutter stock");
            Attempts.Add(id);
            if(AcceptProducts) Stock.Add(id);
            return AcceptProducts;
        }
        public bool TryAddDirectSellingItemToTable(GameItem g,bool isOwend=false,bool isStolen=false)
        {
            if(isOwend || isStolen || g.Destroyed) throw new Exception("Invalid stock");
            if(g.identifier==EditorServiceRules.RoughCutterId)
            {
                if(g.contentWindow==null || g.unitCount!=1) throw new Exception("Invalid cutter");
                Attempts.Add(g.identifier);
                if(AcceptCutter) Stock.Add(g.identifier); else g.Destroy();
                return AcceptCutter;
            }
            if(g.identifier!=EditorServiceRules.HandbookId) return TryAddDirectSellingItemToTable(g.identifier);
            if(!g.Guide || g.onActivateSlotItemFunc==null) throw new Exception("Invalid paper");
            Attempts.Add(g.identifier);
            if(AcceptBook) Stock.Add(g.identifier); else g.Destroy();
            return AcceptBook;
        }
    }
    class StoreStation
    {
        public static StoreStation Instance=new();
        public static int Day=2;
        public static int GetDayCounter()=>Day;
    }
    class StoreClientManager
    {
        readonly List<StoreClient> stack=new();
        public void TryAddClient(StoreClient client,bool noDuplicate)=>stack.Add(client);
        public List<StoreClient> GetClientStack()=>stack;
    }
    static class StoreClientListDict { public static Dictionary<string,Func<StoreClient>> storeClientDict=new(); }
    static class StoreClientFactionSetup { public static void InitScav(StoreClient client){} }
    class StoreClient
    {
        public enum ClientIntent { SELL }
        public ClientIntent clientIntent;
        public List<string> clientItemFeatureBuying=new();
        public const string FACTION_LOWER="Lower";
        public string identifier="", displayName="", spriteName="", clientFaction="";
        public bool dismissable;
        public Dialogue mainDialogue = null!;
        public int Introduced;
        public void AddBasicDialog(){}
        public void CompleteClientCreation(bool x){}
        public StoreClient GetClientBlueprint()=>this;
        public void OnIntroduced()=>Introduced++;
    }
    class Dialogue
    {
        public Dialogue? nextDialogue=>null;
        public Action? endAction;
        public Action Finish=null!;
        public Action? Start;
        public void SetStartAction(Action callback)=>Start=callback;
        public List<string> Spoken = new();
        public Dialogue SetText(string name,string text){Spoken.Add(text);return this;}
        public Dialogue NextDialogue()=>this;
        public void SetEndAction(Action callback)=>Finish=callback;
    }
}

namespace BraindanceExpansion
{
    internal static class NaturalBraindanceSupply
    {
        internal static void Enable() {}
        internal static void Disable() {}
    }
}

// Original game API shim: actual sign recognition and roster registration are also
// verified against the installed game assembly in review-regression.
static class OutOfStockSignHelper
{
    internal sealed class Merchant
    {
        public string id = "";
        public int weekday;
        public Func<string> name = () => "";
        public Func<bool> isUnlocked = () => false;
    }
    public static readonly List<Merchant> Merchants = new();
    public static bool IsTurnedAway(string id) => false;
}