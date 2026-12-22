// Test substitutes for the game's dialogue, mod data and inventory callbacks.
// Networking, Unity objects, Steam data and real save slots are never touched.
namespace Newtonsoft.Json
{
    static class JsonConvert
    {
        public static T? DeserializeObject<T>(string json) =>
            System.Text.Json.JsonSerializer.Deserialize<T>(json,new System.Text.Json.JsonSerializerOptions{PropertyNameCaseInsensitive=true});
    }
}

namespace UnityEngine
{
    static class Random
    {
        public static int Next;
        public static int Range(int min,int max) {int value=Next; Next=0;return Math.Clamp(value,min,max-1);}
    }
}

namespace BraindanceExpansion
{
    internal static partial class ActorAppointments
    {
        internal static bool Active=>true;
        internal static bool Unlocked(ActorTier tier)=>true;
        private static bool transacting;
        private static readonly ModLog log=new();
        private static void AddDeliveryDialogue(Dialogue first, StoreClient client, ActorContract contract) { }
    }

    sealed class ModLog {public void Log(string s){} public void Warning(string s){}}
    static class ModHook
    {
        public static Action<string>? OnNewGameStarted;
        public static Action? OnGameLoadedInit;
        public static Action<StoreClientManager>? OnGenerateCustomerVeryLate;
    }
    static class ModHelper
    {
        public static string Data="";
        public static bool Failing;
        public static string ReadModFileText(string id,string name)=>File.ReadAllText(Path.Combine(AppContext.BaseDirectory,Path.GetFileName(name)));
        public static void SetModData(string id,string key,string data){if(!Failing && key!="blocked-day")Data=data;}
        public static string GetModData(string id,string key,string fallback)=>Data;
        public static void RemoveModData(string id,string key)=>Data="";
        public static void SetClientSource(StoreClient client,string id){}
        public static GameItem SpawnItem(string id)=>new(id);
        public static void SetItemOwnerShip(GameItem item,bool owned)=>item.Owned=owned;
    }
    static class ExpansionMod
    {
        public const string Id="bd", MasterId="raw",CarrierId="disc";
        private static readonly Dictionary<string,string> labels=File.ReadAllLines(Path.Combine(AppContext.BaseDirectory,"zh.csv"))
            .Where(x=>!x.StartsWith('#')&&x.Contains(',')).Select(x=>x.Split(',',2)).ToDictionary(p=>p[0],p=>p[1].Replace("\\n","\n"));
        public static string L(string key,params object[] args)=>string.Format(labels[key],args);
        public static void WriteTape(GameItem item,Tape tape)=>item.Data=tape.Encode();
        public static Tape? ReadTape(GameItem item)=>Tape.Read(item.Data);
    }
    static class StoreStation {public static int Day; public static int GetDayCounter()=>Day;}
    static class SpriteDict {public static string GetRandomLowerLevelSpriteName()=>"femaleLower2";}
    static class StoreClientFactionSetup {public static void InitLowerLevelCitizen(StoreClient c)=>c.Faction="Lower";}
    static class StoreClientListDict {public static Dictionary<string,Func<StoreClient>> storeClientDict=new();}
    sealed class StoreClientManager
    {
        private readonly List<StoreClient> clients=new();
        public List<StoreClient> GetClientStack()=>clients;
        public void TryAddClient(StoreClient c,bool noDuplicate)=>clients.Add(c);
    }
    sealed class EmporiumAudioPlayer
    {
        public static EmporiumAudioPlayer? Instance = new();
        public bool Fail { get; set; }
        public void PlayRegister() { if (Fail) throw new InvalidOperationException(); }
    }
    sealed class PlayerStore
    {
        public static bool HasInstance => true;
        public static PlayerStore Instance=new();
        public StoreClient? currentClientInstance;
        public int runID=1,Cash=1000,Charges;
        public bool CanPay(int fee)=>fee<=Cash;
        public int GetCash()=>Cash;
        public int Failure { get; set; }
        public void PayMoney(int n,bool register)
        {
            if (register || Failure == 1) throw new InvalidOperationException();
            Cash-=n;Charges++;
            if (Failure == 2) throw new InvalidOperationException();
        }
        public void DismissCurrentClient(bool callNextWhenPossible)=>currentClientInstance=null;
    }
    sealed class StoreClient
    {
        public enum ClientIntent {SELL,DIALOGUE}
        public ClientIntent clientIntent;
        public string identifier="",displayName="",spriteName="",attractedItemId="",Faction="";
        public bool dismissable;
        public Dialogue mainDialogue=null!;
        public void OnIntroduced(){}
        public void AddBasicDialog(){}
        public void CompleteClientCreation(bool flag){}
        public StoreClient GetClientBlueprint()=>this;
    }
    static class DirectoryMaster { public static string Item(string id,bool active)=>id; }
    sealed class Dialogue
    {
        public Dialogue? Next;
        public string Text="";
        public Action? Start,End;
        public List<(string Label,Dialogue Page,Action Select,Func<bool> Available)> Choices=new();
        public Dialogue SetText(string name,string text){Text=text;return this;}
        public Dialogue NextDialogue()=>Next??=new();
        public Dialogue LastPage=>Next?.LastPage??this;
        public string Speech=>Text+Next?.Speech;
        public Dialogue SetNextDialogue(Dialogue page){Next=page;return this;}
        public void SetStartAction(Action start)=>Start=start;
        public void SetEndAction(Action end)=>End=end;
        public void AddChoice(string icon,string label,string hint,Dialogue next,Action choose,Func<bool> available)=>
            Choices.Add((label,next,choose,available));
    }
    static class SurplusValueText
    {
        public static string L(string key, params object[] args) =>
            string.Format(SurplusValueRecording.Text(key,true)!,args);
    }
    static class SurplusValueStory
    {
        public static List<string> Pickups=new();
        public static void CollectMaster(string order)=>Pickups.Add(order);
    }
    static class SafeOwnedPlacement
    {
        public static bool InSavedCustody(EmporiumEntry shop,GameItem item)=>
            item.Owned && item.parentInventory==shop.Bag;
    }
    static class GraphUtils
    {
        public static int CenterCalls;
        public static int TryAcceptAllMid(GameInventory front,GameItem item,int count)
        {
            CenterCalls++;
            if(front!=EmporiumEntry.Instance.frontInvinvElement || count!=1 || front.Full) return count;
            front.Add(item);
            return 0;
        }
    }
    static class GeneralHelper
    {
        public static bool IsItemOwned(GameItem item)=>item.Owned;
        public static bool MayPlayerInsertInto(GameInventory target)=>!target.Full;
    }
    sealed class GameItem(string id)
    {
        public string identifier=id,Data="";
        public int unitCount=1;
        public bool Owned;
        public GameInventory? parentInventory;
        public Action<GameItem,GameInventory,SlotMarker>? onSlotAddItemFunc;
        public void Destroy()=>parentInventory?.Items.Remove(this);
    }
    sealed class GameInventory
    {
        public bool Full;
        public readonly List<GameItem> Items=new();
        public GameItem? GetParentItem()=>null;
        public bool MayHaveValidInventorySlot(GameItem item)=>!Full;
        public SlotMarker TryFindOneValidInventorySlot(GameItem item)=>new(this,item);
        public void Add(GameItem item)
        {
            item.parentInventory?.Items.Remove(item);
            Items.Add(item);item.parentInventory=this;
            item.onSlotAddItemFunc?.Invoke(item,this,new SlotMarker(this,item));
        }
    }
    sealed class SlotMarker(GameInventory slot,GameItem item)
    {
        public readonly GameInventory inventory=slot;
        public GameItem? targetItem=>null;
        public int numTransfer=>1;
        public int TryAcceptOnce(int n){inventory.Add(item);return 1;}
    }
    sealed class EmporiumEntry
    {
        public static EmporiumEntry Instance=new();
        public readonly GameInventory frontInvinvElement=new(),Bag=new();
        public IEnumerable<GameItem> GetAllOwnedItems(bool a,bool b)=>Bag.Items.Concat(frontInvinvElement.Items).Where(item=>item.Owned);
    }
}
