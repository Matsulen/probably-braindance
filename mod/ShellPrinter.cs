using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BraindanceExpansion
{
    internal sealed class ShellPrinter
    {
        internal const string Id=EditorCommerceRules.ShellPrinterId;
        private const string Off=Id+"_off", On=Id+"_on", PlanTag="braindance_expansion.shell_printer_plan_v1";
        private static int Price => EditorCommerceRules.ShellPrinterPrice;
        private static int Power => Balance.Int("machines.shell_printer.energy",8,1,1000,"Power per printing cycle.");
        private static int BaseSpeed => Balance.Int("machines.shell_printer.speed",8,1,1000,"Workload per overnight cycle.");
        private static int Work => Balance.Int("machines.shell_printer.work",12,1,1000,"Total print workload.");
        private readonly GameItem machine;
        private readonly GameSlotInventory battery=new GameSlotInventory();
        private readonly GameGridInventory modules=new GameGridInventory(MachineHelper.DEFAULT_MODULE_BAY_CONFIG,MachineHelper.DEFAULT_MODULE_BAY_WIDTH);
        private readonly GameGridInventory input=new GameGridInventory(SpriteKeys.TapeWidth,SpriteKeys.TapeHeight);
        internal const int OutputRows=BraindanceMachineOutput.AutomationRows;
        private readonly BraindanceMachineOutput output=new BraindanceMachineOutput();
        private readonly MachineryProgressBar bar=new MachineryProgressBar(0f);
        private readonly MachineryText readout=BraindanceMachineView.CreateWorkloadLabel();
        private readonly MachineryStack progress;
        private const int PreviewWidth=40, PreviewHeight=20;
        private readonly MachineryText previewSpace=new MachineryText("").SetMinHeight(PreviewHeight);
        private readonly TreeNodeRender jobPreview;
        private string? previewKey;
        private readonly MachineryButton choose;
        private readonly MachineryText workingLabel=new MachineryText(ExpansionMod.L("shell_printing")).SetMinHeight(16);
        private readonly PixelWindow window;
        private string? displayed;
        private bool busy;
        private string? error;
        private static object? openChoice;
        private static ShellPrinter? choiceOwner;

        private readonly struct Job
        {
            internal readonly Guid Item, Revision;
            internal readonly ShellAppearance Look;
            internal readonly int Target;
            internal Job(Guid item,Guid revision,ShellAppearance look,int target)
            { Item=item;Revision=revision;Look=look;Target=target; }
            internal string Encode()=>Item.ToString("N")+":"+Revision.ToString("N")+":"+Target.ToString(CultureInfo.InvariantCulture)+":"+Look.Encode();
            internal bool Matches(Tape? tape)=>ShellArt.Supports(tape)&&tape!.Instance==Item&&tape.Revision==Revision;
            internal static Job? Read(string text)
            {
                if(string.IsNullOrEmpty(text)||text.Length>150) return null;
                var f=text.Split(':');
                return f.Length==4 && Guid.TryParseExact(f[0],"N",out var item) && item!=Guid.Empty &&
                    Guid.TryParseExact(f[1],"N",out var revision) && revision!=Guid.Empty &&
                    int.TryParse(f[2],NumberStyles.None,CultureInfo.InvariantCulture,out var target) && target>0 && target<=1000 &&
                    ShellAppearance.TryRead(f[3],out var look) ? new Job(item,revision,look,target) : (Job?)null;
            }
        }

        internal static GameItem Create()=>new ShellPrinter().machine;
        private ShellPrinter()
        {
            machine=ItemDirectory.CreateEmptyItem(Id);
            machine.SetSpriteAndShapeFromMod(ExpansionMod.Id,Off);
            InventoryArt.SetNewFootprint(machine,3,3);
            Describe();
            choose=new MachineryButton(ExpansionMod.L("shell_choose"),OpenChoice);
            jobPreview=TreeNodeRender.Instantiate().SetParent(previewSpace.handler);
            jobPreview.image.type=Image.Type.Simple;
            jobPreview.image.preserveAspect=true;
            jobPreview.image.raycastTarget=false;
            jobPreview.image.enabled=false;
            jobPreview.rectTransform.anchorMin=jobPreview.rectTransform.anchorMax=new Vector2(0,1);
            jobPreview.rectTransform.pivot=new Vector2(0,1);
            jobPreview.rectTransform.sizeDelta=new Vector2(PreviewWidth,PreviewHeight);
            workingLabel.handler.gameObject.SetActive(false);
            progress=MachineryStack.Vertical(previewSpace,bar,readout,choose,workingLabel);
            var manual=BraindanceMachineManual.CreateSlot(BraindanceMachineManual.PrinterId);
            window=MachineHelper.CreateMachineryWindow(true,MachineHelper.PowerPanel(battery),
                MachineHelper.Panel(ExpansionMod.L("modules"),modules,"modules"),
                MachineHelper.Panel(ExpansionMod.L("shell_input"),input,"work"),
                MachineHelper.Panel(ExpansionMod.L("shell_controls"),progress,"controls").SetMinWidth(92),output.Panel(),MachineHelper.NotePanel(manual));
            machine.SetContentWindow(window);
            BraindanceMachineManual.Bind(machine,window,manual,BraindanceMachineManual.PrinterId);
            EnableModuleBay(machine);
            input.mayInventoryAddItemFunc=(item,_)=>ReferenceEquals(CurrentInput(),item) ||
                (input.childItems.Count==0 && !busy && Active()==null && GeneralHelper.IsItemOwned(item)&&ShellArt.Supports(ExpansionMod.ReadTape(item)));
            EditorBodyDrop.Bind(machine,input,output.Grid);
            MachineHelper.SetupBatterySlot(battery,machine);
            MachineryHelper.InitMachinery(machine,Power,isTogglable:false);
            EnableNativeTurbo(machine);
            MachineProgressHelper.InitProgressTypeMachine(machine,BaseSpeed,useDefaultTooltip:false);
            MachineHelper.SetupModuleBay(modules,machine,Refresh);
            BraindanceMachineView.BindInputs(window,Refresh,battery);
            input.onSlotAddItemEndFunc+=(_,__,___)=>Refresh();
            input.onSlotRemoveItemEndFunc+=(_,__,___)=>Refresh();
            output.BindChanges(Refresh);
            BraindanceMachineView.Bind(machine,Display);
            MachineHelper.SetupCancelAction(machine,_=>!busy && Active()!=null && GeneralHelper.IsItemOwned(machine),
                _=>{ End();Refresh(); },()=>ExpansionMod.L("shell_cancel_job"));
            machine.onLoaded+=_=>Loaded();
            machine.onCycleEndSlotItemFunc+=(_,__,___)=>Cycle();
            window.closeCallback+=()=>{if(ReferenceEquals(choiceOwner,this)) CloseChoice();};
            Refresh();
        }
        private void Describe()
        {
            machine.name=ExpansionMod.L("shell_printer");
            machine.shortDescription=ExpansionMod.L("shell_printer_desc");
            EditorCommerce.ApplyPrice(machine,Price);
        }
        private Job? Active()=>Job.Read(machine.ReadTagString(PlanTag));
        internal static bool CanRevise(bool busy,bool queued,int completed) => !busy && (!queued || completed==0);
        private bool CanRevisePlan()=>CanRevise(busy,Active().HasValue,MachineProgressHelper.GetProgress(machine).Item1);
        private GameItem? CurrentInput()=>input.childItems.Count==1?input.childItems[0]:null;
        private GameItem? OwnedInput()=>CurrentInput() is GameItem item && GeneralHelper.IsItemOwned(machine) &&
            GeneralHelper.IsItemOwned(item)&&ShellArt.Supports(ExpansionMod.ReadTape(item))?item:null;
        // Use the same native module position, tag, and upgrade rules as the editor.
        internal static void EnableModuleBay(GameItem target)=>target.EnableTag(MachineHelper.STANDARD_MACHINE_TAG);
        internal static int PerformanceWeight=>Balance.Int("machines.shell_printer.performance_weight_percent",50,0,1000,"Shell printer performance weight.");
        internal static int QualityWeight=>Balance.Int("machines.shell_printer.quality_weight_percent",100,0,1000,"Shell printer quality weight.");
        internal static int EffectiveSpeed(int basis,int performance,int quality)=>
            (int)Math.Min(10000L,Math.Max(0L,basis*(10000L+(long)PerformanceWeight*performance+(long)QualityWeight*quality)/10000L));
        private int Speed()=>EffectiveSpeed(BaseSpeed,machine.ReadTagInt(ModuleHelper.TOTAL_PERCENTAGE_PERFORMANCE_BONUS_INT),
            machine.ReadTagInt(ModuleHelper.TOTAL_PERCENTAGE_QUALITY_BONUS_INT));
        internal static void EnableNativeTurbo(GameItem target)=>target.EnableTag(MachineTurboBoosterAdv.TURBO_BOOST_ELIGIBLE_TAG);
        private void Loaded()
        {
            Describe(); displayed=null; EnableModuleBay(machine);EnableNativeTurbo(machine);
            BraindanceMachinePower.Restore(machine,modules,Power);
            FitGrid(input,SpriteKeys.TapeHeight);FitGrid(output.Grid,OutputRows);
            if(machine.IsTag(PlanTag))
            {
                var job=Active();
                if(job.HasValue && job.Value.Matches(ExpansionMod.ReadTape(OwnedInput())))
                {
                    BraindanceWorkLocks.Lock(OwnedInput()!);
                    if(MachineProgressHelper.GetProgress(machine).Item2!=job.Value.Target) End();
                }
                else End();
            }
            if(Active().HasValue)MachineHelper.LockModuleInv(machine);
            else if(machine.IsTag(MachineHelper.LOCKED_WORKING_TAG))MachineHelper.UnlockModuleInv(machine);
            Refresh();
        }
        private void Cycle()
        {
            if(busy || !(Active() is Job job)) return;
            busy=true;
            if(ReferenceEquals(choiceOwner,this)) CloseChoice();
            try
            {
                var item=OwnedInput();
                if(item==null || !job.Matches(ExpansionMod.ReadTape(item))) { End();return; }
                var state=MachineProgressHelper.GetProgress(machine);
                if(state.Item2!=job.Target || !ShellCatalog.Known(job.Look)) { End();return; }
                if(state.Item1<job.Target)
                {
                    var speed=Speed();
                    if(speed<=0){error="no_progress";return;}
                    if(!BraindanceMachinePower.CanPower(machine,battery) || !MachineHelper.TryDrawCyclePower(machine,battery))
                    { error="shell_no_power";return; }
                    error=null;
                    BraindanceMachineView.SyncEffectiveSpeed(machine,speed);
                    MachineProgressHelper.ContinueProgressTypeMachine(machine);
                    state=MachineProgressHelper.GetProgress(machine);
                    MachineHelper.OnMachineActioned(machine,modules);
                    if(state.Item1<job.Target) return;
                }
                // Never rewrite the disc payload, price, native tags, features, or physical item.
                // A full output keeps the completed selection attached for a later retry.
                BraindanceWorkLocks.Release(item);
                if(!output.HasSpace(item)) { BraindanceWorkLocks.Lock(item);return; }
                bool done=false;
                try { ShellArt.Apply(item,job.Look);done=output.TryEject(item,input); }
                finally { if(ReferenceEquals(item.parentInventory,input)) BraindanceWorkLocks.Lock(item); }
                if(done) End();
            }
            finally { busy=false;Refresh(); }
        }
        private void End()
        {
            foreach(var item in input.childItems) BraindanceWorkLocks.Release(item);
            machine.ModifyTag(PlanTag,t=>{t.SetString("");t.SetEnabled(false);},skipValidate:false);
            MachineProgressHelper.FinishProgressTypeMachine(machine);
            error=null;
        }
        private MachineReadout Display()
        {
            if(Active() is Job job)
            {
                var s=MachineProgressHelper.GetProgress(machine);
                if(s.Item1>=job.Target)
                    return new MachineReadout(MachineUiPhase.Paused,
                        ExpansionMod.L(output.Blocked?"shell_output_full":"shell_waiting_output"),s.Item1,job.Target);
                return new MachineReadout(error!=null?MachineUiPhase.Paused:s.Item1==0?MachineUiPhase.Ready:MachineUiPhase.Running,
                    ExpansionMod.L(error??(s.Item1==0?"shell_ready":"shell_printing")),s.Item1,job.Target);
            }
            return new MachineReadout(OwnedInput()!=null?MachineUiPhase.Ready:MachineUiPhase.Idle,
                ExpansionMod.L(OwnedInput()!=null?"shell_ready":"shell_empty"),showLabelInPanel:true);
        }
        // Keep the same storage nodes and the saved item's coordinates. An earlier
        // test build used 2x2 inventories; retain occupied legacy rows until emptied.
        internal static int RequiredRows(GameGridInventory grid,int minimumRows)
        {
            int rows=minimumRows;
            foreach(var item in grid.childItems)
                rows=Math.Max(rows,item.modifiedShape.minY+item.modifiedShape.globalHeight);
            return rows;
        }
        private static void FitGrid(GameGridInventory grid,int minimumRows)
        {
            int rows=RequiredRows(grid,minimumRows);
            if(grid.inventoryShape.height!=rows)grid.SetShape(SpriteKeys.TapeWidth,rows);
        }
        private void Refresh()
        {
            if(busy)return;
            var job=Active();
            if(job.HasValue && MachineProgressHelper.GetProgress(machine).Item1>=job.Value.Target)
                output.RefreshSpace(CurrentInput());
            if(!SaveManager.IsDecoding)
            {
                FitGrid(input,SpriteKeys.TapeHeight);FitGrid(output.Grid,OutputRows);
                bool locked=job.HasValue;
                if(locked!=machine.IsTag(MachineHelper.LOCKED_WORKING_TAG))
                {if(locked)MachineHelper.LockModuleInv(machine);else MachineHelper.UnlockModuleInv(machine);}
                BraindanceMachineView.SyncEffectiveSpeed(machine,Speed());
            }
            var d=Display();
            BraindanceMachineView.UpdateWorkload(progress,readout,d);
            bar.SetValue(d.Ratio);
            bool working=d.Current>0;
            choose.SetHidden(working);
            workingLabel.handler.gameObject.SetActive(working);
            if(working) workingLabel.SetText(d.Label);
            BraindanceMachineView.SyncSprite(machine,ref displayed,d.UseWorkingSprite?On:Off);
            RefreshJobPreview();
        }

        internal static (int,int) PreviewPosition(int width,int height) =>
            (Math.Max(0,(width-PreviewWidth)/2),Math.Max(0,(height-PreviewHeight)/2));
        private void RefreshJobPreview()
        {
            string? key=null;
            if(Active() is Job job && CurrentInput() is GameItem item && ExpansionMod.ReadTape(item) is Tape tape && job.Matches(tape))
            {
                var native=ShellArt.NativeKey(item,tape,false,false);
                key=ShellArt.Resolve(job.Look,false,false,native,native);
            }
            if(previewKey!=key)
            {
                var sprite=key==null?null:CustomUIManager.Instance?.GetModSprite(ExpansionMod.Id,key,true);
                if(key==null||sprite!=null)
                {
                    previewKey=key;
                    jobPreview.image.sprite=sprite;
                    jobPreview.image.enabled=sprite!=null;
                }
            }
            // The native row is sized once with a reserved, fixed-height preview line.
            // MachineryText.handler is a zero-sized render node, not a centered layout rect.
            // Position the sprite within the actual native widget dimensions.
            progress.Validate();
            window.Validate();
            var pos=PreviewPosition(previewSpace.widthPixels,previewSpace.heightPixels);
            jobPreview.rectTransform.anchoredPosition=new Vector2(pos.Item1,-pos.Item2);
        }
        internal static void CloseChoice()
        {
            openChoice=null;
            choiceOwner=null;
            ShellPrinterPanel.Close();
        }
        private void OpenChoice()
        {
            if(!CanRevisePlan()||!(OwnedInput() is GameItem item)||!(ExpansionMod.ReadTape(item) is Tape tape)||
                !(CustomUIManager.Instance is CustomUIManager manager)) return;
            CloseChoice();
            var action=new object();
            var look=Active()?.Look??ShellArt.Read(item);
            openChoice=action;
            choiceOwner=this;
            bool Valid()=>ReferenceEquals(openChoice,action)&&CanRevisePlan()&&
                ReferenceEquals(OwnedInput(),item)&&ReferenceEquals(ExpansionMod.ReadTape(item),tape);
            bool Commit(ShellAppearance finish)
            {
                if(!Valid()||!ShellCatalog.CanPrintFor(finish,tape.Content.IsBlack)||finish.Equals(look))return false;
                var existing=Active();
                if(existing.HasValue)
                {
                    if(!existing.Value.Matches(tape))return false;
                    if(finish.Equals(ShellArt.Read(item))) { End();CloseChoice();Refresh();return true; }
                }
                else if(GeneralHelper.IsItemLocked(item)||!item.MayRemove())return false;

                int target=existing?.Target??Work;
                if(!existing.HasValue) MachineProgressHelper.StartProgressTypeMachine(machine,target);
                var job=new Job(tape.Instance,tape.Revision,finish,target);
                machine.ModifyTag(PlanTag,t=>{t.SetEnabled(true);t.SetString(job.Encode());},skipValidate:false);
                if(!(Active() is Job stored)||!stored.Look.Equals(finish)||MachineProgressHelper.GetProgress(machine).Item2!=target)
                { End();Refresh();return false; }
                BraindanceWorkLocks.Lock(item);
                CloseChoice();Refresh();
                return true;
            }
            bool vertical=InventoryArt.HasFullFootprint(item,1,2);
            bool square=InventoryArt.HasFullFootprint(item,1,1);
            string originalKey=ShellArt.NativeKey(item,tape,vertical,square);
            string nativeHorizontal=ShellArt.NativeKey(item,tape,false,false);
            if(!ShellPrinterPanel.Open(manager,look,Active()?.Target??Work,originalKey,nativeHorizontal,vertical,square,tape.Content.IsBlack,
                Valid,Commit,UnlockHint,()=>{if(ReferenceEquals(openChoice,action)){openChoice=null;choiceOwner=null;}}))
                CloseChoice();
        }
        private static string UnlockHint(ShellCatalog.Entry entry)
        {
            switch(entry.Route)
            {
                case "merchant":return ExpansionMod.L("shell_hint_merchant",entry.Amount);
                case "sales":return ExpansionMod.L("shell_hint_sales",entry.Amount);
                case "market":return ExpansionMod.L("shell_hint_market_unique",ExpansionMod.L("market_shell_"+entry.Id+"_title"));
                case "reputation":return ExpansionMod.L(entry.Faction=="FACTION_BLACK_MARKET"?"shell_hint_black":"shell_hint_upper",entry.Amount);
                default:return "";
            }
        }
    }
}
