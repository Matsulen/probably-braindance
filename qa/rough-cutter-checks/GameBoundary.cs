// Test-only substitutes for Unity and the game's inventory, charging and item presentation APIs.
// Tape, RecordingContent, balance, chip catalog and the cutter transaction are the linked mod sources.
namespace BraindanceExpansion;

sealed class GameItem(string identifier)
{
    public readonly string identifier=identifier;
    public string name="", shortDescription="", TapeData="";
    public object modifiedShape=new();
    public int unitCount=1, Energy, Cost, DrawAttempts, Draws;
    public bool Owned=true, RefuseDraw, Locked;
    public GameInventory? parentInventory;
    public PixelWindow contentWindow=null!;
    public Action<GameItem>? onLoaded;
    public Action<GameItem,GameInventory,SlotMarker>? onSlotRemoveItemFunc;
    public Action? BeforeDraw;
    public bool MayRemove()=>!Locked;
    public void SetContentWindow(PixelWindow window)=>contentWindow=window;
    public void SetSpriteAndShapeFromMod(string modId,string key) {}
}

static class ItemDirectory
{
    public static GameItem CreateEmptyItem(string id)=>new(id);
}
static class GeneralHelper
{
    public static bool IsItemOwned(GameItem item)=>item.Owned;
    public static bool IsItemLocked(GameItem item)=>item.Locked;
}

class GameInventory(int capacity)
{
    public readonly List<GameItem> childItems=new();
    public Func<GameItem,GameInventory,bool>? mayInventoryAddItemFunc;
    public Action<GameItem,GameInventory,SlotMarker>? onSlotAddItemEndFunc,onSlotRemoveItemFunc,onSlotRemoveItemEndFunc;
    public bool FailNextAccept;
    public bool MayHaveValidInventorySlot(GameItem item)=>mayInventoryAddItemFunc?.Invoke(item,this) ?? true;
    public SlotMarker? TryFindOneValidInventorySlot(GameItem item)=>
        childItems.Count<capacity && MayHaveValidInventorySlot(item) ? new SlotMarker(this,item) : null;
    public bool UncheckedAccept(GameItem item)
    {
        if(FailNextAccept){FailNextAccept=false; return false;}
        if(item.parentInventory!=null || childItems.Count>=capacity)return false;
        item.parentInventory=this;
        childItems.Add(item);
        onSlotAddItemEndFunc?.Invoke(item,this,new SlotMarker(this,item));
        return true;
    }
    public bool Expel(GameItem item)
    {
        if(item.parentInventory!=this || !childItems.Contains(item))return false;
        var marker=new SlotMarker(this,item);
        item.onSlotRemoveItemFunc?.Invoke(item,this,marker);
        onSlotRemoveItemFunc?.Invoke(item,this,marker);
        item.parentInventory=null;
        childItems.Remove(item);
        onSlotRemoveItemEndFunc?.Invoke(item,this,marker);
        return true;
    }
}
sealed class GameSlotInventory:GameInventory
{
    public GameSlotInventory(int width=1,int height=1):base(1) {}
    public GameItem? childItem=>childItems.FirstOrDefault();
}
static class HopperHelper { public const string NO_HOPPER_INVENTORY_TAG="no_hopper"; }
sealed class GameGridInventory(int width,int height):GameInventory(width*height/2)
{
    public readonly HashSet<string> Tags=new();
    public void EnableTag(string tag)=>Tags.Add(tag);
}
sealed class SlotMarker(GameInventory inventory,GameItem item)
{
    public readonly GameInventory inventory=inventory;
    public GameItem? targetItem=>null;
    public int numTransfer=>1;
    public int TryAcceptOnce(int amount)
    {
        if(amount!=1)return 0;
        // Match SlotMarker.TryAcceptOnce: the old parent is detached before destination admission.
        item.parentInventory?.Expel(item);
        if(inventory is GameGridInventory)item.modifiedShape=new object(); // Simulated rotation to fit.
        return inventory.UncheckedAccept(item) ? 1 : 0;
    }
}

static class PowerHelper
{
    public static bool CanDrawPowerSource(GameItem cell,int amount)
    {
        if(CurrentConverterHelper.IsCurrentConverter(cell) && PlayerStore.Instance==null)
            throw new InvalidOperationException("Converter checked before player loaded");
        return (cell.identifier=="cell" || CurrentConverterHelper.IsCurrentConverter(cell)) &&
            amount>0 && cell.Energy>=amount;
    }
    public static bool DrawPowerSource(GameItem cell,int amount)
    {
        cell.DrawAttempts++;
        cell.BeforeDraw?.Invoke();
        if(cell.RefuseDraw || !CanDrawPowerSource(cell,amount))return false;
        cell.Draws++;
        cell.Energy-=amount;
        return true;
    }
}
static class CurrentConverterHelper
{
    public static bool isNightCycle;
    public static bool IsCurrentConverter(GameItem item)=>item.identifier=="converter";
}
static class MachineryHelper
{
    public static void InitMachinery(GameItem item,int drawnPower,bool isTogglable)=>item.Cost=drawnPower;
}

static class ExpansionMod
{
    public const string Id="braindance_expansion", MasterId="braindance_master_tape", CarrierId="braindance_carrier";
    public static string L(string key,params object[] args)=>key=="rough_cutter_consumption" ? $"耗电量 {args[0]} kJ" : key;
    public static GameItem? Single(GameSlotInventory slot)=>slot.childItem?.unitCount==1?slot.childItem:null;
    public static Tape? ReadTape(GameItem? item)
    {
        if(item==null || item.unitCount!=1)return null;
        var tape=Tape.Read(item.TapeData);
        if(tape==null)return null;
        return (item.identifier==MasterId && tape.Role!=TapeRole.Blank && tape.Source==Guid.Empty) ||
            (item.identifier==CarrierId && (tape.Role==TapeRole.Blank ||
                (tape.Role==TapeRole.Finished && tape.Source!=Guid.Empty))) ? tape : null;
    }
    public static void WriteTape(GameItem item,Tape state)=>item.TapeData=state.Encode();
}
