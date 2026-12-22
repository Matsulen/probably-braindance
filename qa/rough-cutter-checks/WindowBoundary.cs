// The real hit-testing and signal trimming run headless. These stubs only replace the engine's
// window, painting and event loop so tests can also send a delayed or duplicate UI callback.
namespace BraindanceExpansion;

sealed record MachineryPanel(string Role,object Body);
sealed class MachineryText
{
    private string text = "";
    public string GetText()=>text;
    public void SetText(string value)=>text=value;
    public MachineryText SetUppercase(bool value)=>this;
}
sealed record MachineryStack(MachineryText Label,MachineryButton Button)
{
    public static MachineryStack Vertical(MachineryText label,MachineryButton button)=>new(label,button);
    public void Validate(){}
}
sealed class MachineryButton
{
    public readonly Action Click;
    public bool Disabled;
    public void SetDisabled(bool disabled)=>Disabled=disabled;
    public MachineryButton(string text,Action callback,int width=0,int height=0)=>Click=callback;
    public MachineryButton SetDescription(string text)=>this;
}
sealed class PixelWindow(MachineryPanel[] panels)
{
    public readonly MachineryPanel[] Panels=panels;
    public Action? openCallback,closeCallback;
    public bool Visible=true;
    public bool IsVisible()=>Visible;
    public void Close(){Visible=false;closeCallback?.Invoke();}
}
static class MachineHelper
{
    public static MachineryPanel NotePanel(GameSlotInventory slot)=>new("note",slot);
    public static PixelWindow CreateMachineryWindow(bool move,params MachineryPanel[] panels)=>new(panels);
    public static MachineryPanel Panel(string name,object body,string role,bool styleInventories=true)=>new(role,body);
    public static MachineryPanel PowerPanel(GameSlotInventory slot)=>new("power",slot);
    public static void SetupBatterySlot(GameSlotInventory slot,GameItem machine)=>
        slot.mayInventoryAddItemFunc=(item,_)=>item.identifier=="cell" || CurrentConverterHelper.IsCurrentConverter(item);
}
static class LocHelper
{
    public static string GetLocalizedMechanic(string id)=>id;
}
static class EditorCommerce
{
    public static void ApplyPrice(GameItem item,int price) {}
}
static class InventoryArt
{
    public static void SetNewFootprint(GameItem item,int width,int height) {}
}
static class BraindanceMachineOutput
{
    public static void SetPlaceholder(GameSlotInventory slot,string key) {}
}
enum MachineUiPhase { Idle, Ready, Running, Paused, Complete, Blocked }
readonly record struct MachineReadout(MachineUiPhase Phase,string Label);
static class BraindanceMachineView
{
    public static MachineryText CreateWorkloadLabel()=>new();
    public static void Bind(GameItem machine,Func<MachineReadout> read) {}
    public static void SyncSprite(GameItem machine,ref string? current,string sprite)=>current=sprite;
    public static void BindInputs(PixelWindow window,Action refresh,params GameSlotInventory[] slots)
    {
        foreach(var slot in slots)
        {
            slot.onSlotAddItemEndFunc+=(_,_,_)=>refresh();
            slot.onSlotRemoveItemEndFunc+=(_,_,_)=>refresh();
        }
        window.openCallback+=refresh;
    }
}

static class BraindanceMachineManual
{
    public const string CutterId="braindance_expansion_rough_cutter_manual";
    public static GameSlotInventory CreateSlot(string id)=>new();
    public static void Bind(GameItem item,PixelWindow window,GameSlotInventory slot,string id)
    {
        if(window.Panels.Last().Body!=slot || id!=CutterId) throw new Exception("Manual must be appended");
    }
}

sealed record PanelSession(GameItem Owner,Guid Master,int Grade,int Cost,Func<bool> Valid,Func<bool> Commit,Action Closed)
{
    public RoughCutSession Puzzle { get; }=new(Master,Grade);
    public void Solve()
    {
        for(int i=0;i<Puzzle.Tracks.Length;i++)
        {
            int y=RoughCutSession.FirstRow+RoughCutSession.RowStep*i+20;
            if(Puzzle.Selected!=i) Puzzle.Click(30,y);
            for(int gap=0;gap<Puzzle.Current.GapCount;gap++)
            {
                int x=Enumerable.Range(0,RoughCutSession.Samples).First(col=>Puzzle.Current.Amplitude(col)==0);
                if(!Puzzle.Click(RoughCutSession.WaveX+x,y))throw new Exception("Flat segment not selectable");
            }
            int dial=RoughCutSession.MeterX+Puzzle.Current.Target*RoughCutSession.MeterWidth/RoughCutSession.Steps;
            Puzzle.Click(dial,RoughCutSession.DialY);
        }
        if(!Puzzle.Ready || Puzzle.At(360,236)!=RoughCutSession.Hit.Finish)throw new Exception("Finish unavailable");
    }
}
static class RoughCutPanel
{
    public static bool ClosingAll { get; private set; }
    public static void CloseAll()
    {
        if(Current==null)return;
        ClosingAll=true;
        try{Close(Current.Owner);}finally{ClosingAll=false;}
    }
    public static PanelSession? Current;
    public static bool Open(GameItem machine,Guid masterId,int grade,int energy,Func<bool> stillValid,Func<bool> commit,Action closed)
    {
        if(Current!=null)return false;
        Current=new PanelSession(machine,masterId,grade,energy,stillValid,commit,closed);
        return true;
    }
    public static void Close(GameItem machine)
    {
        if(Current?.Owner!=machine)return;
        var old=Current;
        Current=null;
        old.Closed();
    }
}
