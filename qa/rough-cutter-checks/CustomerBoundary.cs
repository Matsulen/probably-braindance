// Simulate native visit callbacks, dialogue choice progression, and the shop's credit balance.
namespace UnityEngine
{
    static class Random
    {
        public static int Grade, Draws;
        public static int Range(int min,int max)
        {
            if(Grade<min || Grade>=max) throw new ArgumentOutOfRangeException(nameof(Grade));
            Draws++;
            return Grade;
        }
    }
}

namespace BraindanceExpansion
{
    static class StoreStation
    {
        public static int Day = 1;
        public static int GetDayCounter() => Day;
    }
    sealed class PlayerStore
    {
        public static PlayerStore Instance=new();
        public static bool HasInstance=>Instance!=null;
        public StoreClientInstance? currentClientInstance;
        public int Cash;
        public bool ThrowAfterCredit;
        public int GetCash()=>Cash;
        public void ModCash(int amount,bool playSound)
        {
            Cash=checked(Cash+amount);
            if(ThrowAfterCredit)throw new InvalidOperationException("Native credit postfix");
        }
        public void DismissCurrentClient(bool callNextWhenPossible)
        {
            currentClientInstance?.GetClientBlueprint().OnDismiss?.Invoke();
            currentClientInstance=null;
        }
    }
    sealed class StoreClientInstance(StoreClient client)
    {
        public StoreClient GetClientBlueprint()=>client;
    }
    sealed class EmporiumEntry
    {
        public static EmporiumEntry Instance=new();
        public readonly List<GameItem> Items=new();
        public int Scans;
        public List<GameItem> GetAllOwnedItems(bool isBurglary,bool includeAfterhour)
        {
            Scans++;
            return Items.FindAll(i=>i.Owned && i.parentInventory!=null);
        }
    }
    static class StoreClientListDict
    {
        public static readonly Dictionary<string,Func<StoreClient>> storeClientDict=new();
    }
    sealed class StoreClient
    {
        public enum ClientIntent { DIALOGUE }
        public ClientIntent clientIntent;
        public string identifier="", displayName="", spriteName="", clientFaction="";
        public bool dismissable;
        public Dialogue mainDialogue=new();
        public Action? OnArrival,OnDismiss;
        public void OnIntroduced(){}
        public void AddBasicDialog(){}
        public void CompleteClientCreation(bool ignoreExpose){}
    }
    static class StoreClientFactionSetup
    {
        public static void InitLowerLevelCitizen(StoreClient client){}
    }
    static class ModHelper
    {
        public static void SetClientSource(StoreClient client,string source){}
    }
    static class DirectoryMaster
    {
        public static GameItem Item(string id,bool enabled)=>new(id);
    }
    sealed class Dialogue
    {
        public string Text="", Speaker="";
        public Dialogue? Next;
        public Action? OnEnd;
        public Action? OnStart;
        public void SetStartAction(Action action)=>OnStart=action;
        public readonly List<(Dialogue Line,Action Select,Func<bool> Enabled)> Choices=new();
        public Dialogue Menu=>Next?.Menu??this;
        public Dialogue SetText(string speaker,string text){Speaker=speaker;Text=text;return this;}
        public Dialogue SetEndAction(Action end){OnEnd=end;return this;}
        public Dialogue NextDialogue()=>Next=new Dialogue();
        public void AddChoice(GameItem item,string name,string description,Dialogue line,Action select,Func<bool> enabled)
            =>Choices.Add((line,select,enabled));
        public void Select(int index)
        {
            var choice=Menu.Choices[index];
            if(!choice.Enabled())throw new InvalidOperationException("Choice is disabled");
            choice.Select();
            // The engine moves past the selected line and executes its following page.
            choice.Line.Next!.Menu.OnEnd!.Invoke();
        }
    }
    sealed class DialogUIManager
    {
        public static DialogUIManager Instance=new();
        public Dialogue? Current;
        public void StartDialogue(Dialogue line,bool forced)=>Current=line;
    }
    sealed class EmporiumAudioPlayer
    {
        public static EmporiumAudioPlayer Instance=new();
        public void PlayRegister()=>throw new InvalidOperationException("Simulated audio failure");
    }
}
