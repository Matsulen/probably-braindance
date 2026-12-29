using BraindanceExpansion;
using System.Reflection;
using HarmonyLib;
using Rng=UnityEngine.Random;

const string Book=EditorServiceRules.HandbookId, Service=CashOnlyEditorService.EditorId;
const string Apprentice=CashOnlyEditorService.ApprenticeId, Denoise="braindance_edit_chip_test";
const string Delivered="editor_service_starter_delivered", Last="editor_vendor_last_offer_day";
const string Cutter=EditorServiceRules.RoughCutterId, CutterDelivered="editor_service_starter_cutter_v1";
int count=0;
void Check(bool ok,string title)
{
    if(!ok) throw new Exception("FAIL "+title);
    ++count; Console.WriteLine("PASS "+title);
}
int Bits()=>ModHelper.Data.GetValueOrDefault(Delivered);
bool HasReceivedCutter()=>ModHelper.Data.GetValueOrDefault(CutterDelivered)==1;
GameInventory Counter()=>EmporiumEntry.Instance.backInvinvElement;
GameInventory Bag()=>EmporiumEntry.Instance.invElement;
void Reload(){ ModHook.OnGameLoadedInit!(); ModHook.OnGameLoadedLate!(); }
void Reset(bool unlocked=true,int bits=7,bool special=false)
{
    BraindanceSpecialization.Disable();
    EditorCommerce.Disable();
    NativeSupplyStock.Disable();
    CashOnlyEditorService.Disable();
    PlayerStore.Instance=new(); EmporiumEntry.Instance=new();
    StoreStation.Day=2;
    ModHelper.Shop=special;
    ModHelper.Data=new(){{Delivered,bits}};
    ModHelper.Factory=ModHelper.Valid; ModHelper.PaperCalls=0;
    ModHelper.CopyDocumentRegistered=false;
    ModHelper.CutterFactory=ModHelper.ValidCutter; ModHelper.CutterCalls=0;
    RNG.Chances.Clear(); RNG.Result=99; NetworkUpgrade.JacksonLevel=0;
    Rng.Calls.Clear(); Rng.First=Rng.Later=0;
    HiddenStashHelper.Parked.Clear();
    PlayerStore.Instance.networkUpgrade[Service]=new(){purchased=unlocked};
    BraindanceSpecialization.Enable(new ModLog());
    CashOnlyEditorService.Enable(new ModLog()); EditorCommerce.Enable(new ModLog());
    NativeSupplyStock.Enable(new ModLog());
}

// Count physical owned chips, not merchant stock or a programmable chip memory entry.
{
    Reset(); Reload();
    var own = new GameItem(Denoise){Owned=true,unitCount=2};
    var parked = new GameItem(Denoise){Owned=true};
    var unpaid = new GameItem(Denoise){Owned=false};
    var inUnpaidParent = new GameItem(Denoise){Owned=true,UnpaidParent=true};
    Bag().Items.AddRange([own,unpaid,inUnpaidParent,new GameItem(EditorCommerceRules.ProgramId){Owned=true}]);
    Counter().Items.Add(own); // Simulates overlapping inventory snapshots.
    HiddenStashHelper.Parked.AddRange([own,parked]);
    Check(OwnedEditChipCount.Current(Denoise)==3 && OwnedEditChipCount.Current(EditorCommerceRules.ProgramId)==1 && OwnedEditChipCount.Current(EditorCommerceRules.BiancaChipId)==0, "owned count covers stacks, parked copies, excludes unpaid and deduplicates");
    Check(EditorCommerceRules.RegisteredChips.All(chip=>OwnedEditChipCount.IsEditChip(chip.Id)) && OwnedEditChipCount.IsEditChip(EditorCommerceRules.ProgramId) && !OwnedEditChipCount.IsEditChip(Book), "all edit chip IDs use ownership tooltip, no unrelated objects");
    Bag().Items.Remove(own); Counter().Items.Remove(own); HiddenStashHelper.Parked.Remove(own);
    Check(OwnedEditChipCount.Current(Denoise)==1,"owned count updates after moving or selling chips");
}

// BetterFeel card uses the native centered search on the outer counter, never a fallback elsewhere.
{
    Reset(false); Reload();
    var shop=EmporiumEntry.Instance;
    var card=new GameItem("braindance_expansion_betterfeel_card");
    Check(SafeOwnedPlacement.TryPlaceOutside(shop,card) && ReferenceEquals(GraphUtils.LastCenteredGrid,shop.frontInvinvElement) && card.Owned && ReferenceEquals(card.parentInventory,shop.frontInvinvElement),"card uses native centered outer-counter placement");
    shop.frontInvinvElement.Capacity=1;
    var pending=new GameItem("braindance_expansion_betterfeel_card");
    Check(!SafeOwnedPlacement.TryPlaceOutside(shop,pending) && pending.parentInventory==null && !pending.Destroyed,"full outer counter preserves retry and does not put card into private stock");
}

// Native business-permit artwork and centered delivery only once, including retry after a full counter.
{
    Reset(false); Reload(); ModHelper.CopyDocumentRegistered=true;
    ModHelper.Purchase(Service); Counter().Capacity=Counter().Items.Count;
    ModHelper.Purchase(CashOnlyEditorService.CopyLicenseId);
    Check(!Counter().Items.Any(i=>i.identifier==CopyLicenseDocument.Id) && !Bag().Items.Any(i=>i.identifier==CopyLicenseDocument.Id), "full inner counter keeps copy license paper pending");
    Counter().Capacity+=1; Reload(); Reload();
    var doc=Counter().Items.Single(i=>i.identifier==CopyLicenseDocument.Id);
    Check(doc.Owned && doc.GameType=="DOCUMENT" && doc.IsTag("DOCUMENT") && doc.IsTag("IMPORTANT_TAG") && doc.Sprite=="Items/items_misc:deed" && doc.unitBaseValue==0,"copy license document uses native permit art and tags");
    Counter().Items.Remove(doc); Reload();
    Check(!Counter().Items.Any(i=>i.identifier==CopyLicenseDocument.Id),"removing issued paper does not create another");
    Reset(); ModHelper.CopyDocumentRegistered=true; Reload(); Reload();
    Check(CashOnlyEditorService.CopyLicenseUnlocked && Counter().Items.Count(i=>i.identifier==CopyLicenseDocument.Id)==1,"legacy inherited license receives one physical document");
}

// Old shop kits and the editor service share one handbook entitlement.
{
    const string ShopKit="braindance_shop_kit_v1";
    void LegacyShop(int flags=0)
    {
        Reset(false,flags,true);
        ModHelper.Data[ShopKit]=255;
        StoreStation.Day=1;
        PlayerStore.Instance.Cash=100;
    }
    LegacyShop();
    ModHelper.Data.Remove(Delivered);
    Reload(); ModHook.OnShutterOpenedLate!(); Reload();
    Check(Bits()==4 && Counter().Items.Single().identifier==Book && Counter().Items.Single().Owned &&
        Bag().Items.Count==0 && ModHelper.PaperCalls==1 && ModHelper.Data[ShopKit]==255 &&
        PlayerStore.Instance.GetCash()==100 && !HasReceivedCutter() && !CashOnlyEditorService.EditorUnlocked,
        "day-one legacy shop: one book only, no equipment, service unlock or cash changes");
    Counter().Items.Clear(); Reload(); ModHook.OnShutterOpenedLate!(); ModHelper.Purchase(Service);
    Check(ModHelper.PaperCalls==1 && Counter().Items.All(i=>i.identifier!=Book) && Bits()==6,
        "selling the book and then buying the service cannot renew its entitlement");
    LegacyShop(21);
    Reload(); ModHook.OnShutterOpenedLate!();
    Check(Bits()==21 && ModHelper.PaperCalls==0 && !Counter().Items.Any(),"prior gift bit blocks replacement even if the book is gone");
    foreach (bool parked in new[]{false,true})
    {
        LegacyShop(17);
        var items=parked?HiddenStashHelper.Parked:Bag().Items;
        var purchased=ModHelper.Valid();
        purchased.Owned=true;
        items.Add(purchased);
        Reload();
        Check(Bits()==21 && ModHelper.PaperCalls==0 && !Counter().Items.Any() && items.Single()==purchased,
            "keep the owned copy and preserve unrelated bits, parked="+parked);
        items.Clear(); Reload(); ModHook.OnShutterOpenedLate!();
        Check(ModHelper.PaperCalls==0,"no repeat after the owned copy leaves, parked="+parked);
    }
    LegacyShop(2); Counter().Capacity=0; Bag().Capacity=0;
    Reload();
    Check(Bits()==2 && !Counter().Items.Any() && !Bag().Items.Any(),"full legacy shop keeps handbook pending");
    Bag().Capacity=1; ModHook.OnShutterOpenedLate!(); ModHook.OnShutterOpenedLate!(); Reload();
    Check(Bits()==6 && Bag().Items.Single().identifier==Book && Bag().Items.Single().Owned &&
        !Counter().Items.Any() && ModHelper.PaperCalls==2,"retry places one readable handbook in backpack");
    LegacyShop(); ModHelper.Factory=()=>null; Reload();
    Check(Bits()==0 && !Counter().Items.Any(),"missing paper registry does not consume shop grant");
    ModHelper.Factory=ModHelper.Valid; Reload(); Reload();
    Check(Bits()==4 && Counter().Items.Single().onActivateSlotItemFunc!=null,"registration recovery grants a working manual exactly once");
    Reset(false,0,true); Reload();
    Check(Bits()==4 && Counter().Items.Single().identifier==Book && !ModHelper.Data.ContainsKey(ShopKit) &&
        PlayerStore.Instance.GetCash()==999,"scenario without a kit record receives only the book");
    Reset(false,0,false); ModHelper.Data[ShopKit]=255; Reload(); ModHook.OnShutterOpenedLate!();
    Check(Bits()==0 && ModHelper.PaperCalls==0 && !Counter().Items.Any(),"foreign start cannot use the old shop grant");
}

Reset(false,0);
ModHook.OnNewGameStarted!("default");
Check(Bits()==0 && ModHelper.PaperCalls==0 && ModHelper.CutterCalls==0 && !HasReceivedCutter(),"locked start has no gift");
Check(EditorServiceRules.RoughCutterPrice==500,"rough cutter has a separate base price");
foreach(var id in new[]{"braindance_duplicator",ExpansionMod.OvernightEditorId})
    Check(EditorCommerceRules.RetiredStock(n=>n-1).Count(p=>p.Id==id)==1 &&
          EditorCommerceRules.Machines.Any(p=>p.Id==id),id+" remains for sale through both merchants");
var network=PlayerStore.Instance.networkUpgrade;
Check(network.Count==5 && network[Service].cost==650 && network[Service].prerequisite.Count==0 &&
    network[Apprentice].cost==400 && network[Apprentice].prerequisite.Count==0 &&
    network[ActorAppointments.UpperId].cost==500 && network[ActorAppointments.UpperId].prerequisite.SequenceEqual([Apprentice]) &&
    network[ActorAppointments.DarkId].cost==800 && network[ActorAppointments.DarkId].prerequisite.SequenceEqual([ActorAppointments.UpperId]),
    "independent editor and apprentice to upper to dark progression");
Check(network[CashOnlyEditorService.CopyLicenseId].cost==800 && network[CashOnlyEditorService.CopyLicenseId].prerequisite.SequenceEqual([Service]) && network[CashOnlyEditorService.CopyLicenseId].iconKey==CashOnlyEditorService.CopyLicenseIcon, "copy license price, prerequisite and artwork");
Check(network[Apprentice].iconKey==ExpansionMod.Id+":bd-apprentice" &&
    network[Apprentice].descriptionProvider!()=="apprentice_service_cash_desc2","apprentice art and description bound");
ModHelper.Purchase(Service);
Check(Bits()==2 && !HasReceivedCutter() && ModHelper.PaperCalls==0 &&
    Counter().Items.Select(g=>g.identifier).SequenceEqual(new[]{ExpansionMod.OvernightEditorId,Denoise}) &&
    Counter().Items.All(g=>g.Owned) && Bag().Items.Count==0,
    "editor service gives the editor and denoise chip only");
Reload(); ModHook.OnShutterOpenedLate!();
Check(ModHelper.PaperCalls==0 && ModHelper.CutterCalls==0 && Counter().Items.Count==2 && Bits()==2 &&
    !CashOnlyEditorService.CopyLicenseUnlocked && !CashOnlyEditorService.ApprenticeUnlocked, "editor purchase and reload grant neither a handbook nor an apprentice kit");
ModHelper.Purchase(Apprentice); Reload();
Check(Counter().Items.Count==9 && ModHelper.PaperCalls==1 && Bits()==6 &&
    Counter().Items.Count(i=>i.identifier==Book)==1,"a later apprenticeship grants its one handbook");
Reset(false,0); Reload(); Counter().Capacity=0; Bag().Capacity=0;
ModHelper.Purchase(Service);
Check(Bits()==0 && !HasReceivedCutter(),"a full store leaves the entire new kit pending");
Counter().Capacity=3; Reload(); ModHook.OnShutterOpenedLate!();
Check(Bits()==2 && !HasReceivedCutter() && ModHelper.PaperCalls==0 &&
    Counter().Items.Select(i=>i.identifier).SequenceEqual(new[]{ExpansionMod.OvernightEditorId,Denoise}),
    "deferred editor purchase delivers the same pair without a book after loading");
foreach (int oldPlan in new[]{1,2})
{
    Reset(true,2);
    ModHelper.Data["editor_service_equipment_v2"]=oldPlan;
    Reload(); ModHook.OnShutterOpenedLate!(); Reload();
    Check(Bits()==6 && !CashOnlyEditorService.ApprenticeUnlocked && !HasReceivedCutter() &&
        ModHelper.PaperCalls==1 && Counter().Items.Select(i=>i.identifier).SequenceEqual(
            oldPlan==1 ? new[]{ExpansionMod.OvernightEditorId, Book} : new[]{Book}),
        "0.10.114 pending book is delivered once without replacing previous equipment, plan="+oldPlan);
}
foreach (bool startShop in new[]{true,false})
{
    Reset(false,0,startShop);
    Counter().Capacity=1; Bag().Capacity=0;
    if(startShop) ModHelper.OnStart!();
    ModHook.OnNewGameStarted!(startShop?BraindanceSpecialization.Id:"default");
    if(!startShop) ModHelper.Purchase(Apprentice);
    Check(CashOnlyEditorService.ApprenticeUnlocked && !CashOnlyEditorService.EditorUnlocked &&
        Counter().Items.Single().identifier==Cutter && Counter().Items.Single().Shabby &&
        PlayerStore.Instance.GetCash()==(startShop?100:999),"only the new shop resets cash; starter machine granted once, shop="+startShop);
    PlayerStore.Instance.Cash=440;
    Counter().Capacity=3; Bag().Capacity=4;
    Reload(); ModHook.OnShutterOpenedLate!(); Reload();
    var kit=EmporiumEntry.Instance.GetAllOwnedItems(false,true);
    Check(kit.Select(i=>i.identifier).SequenceEqual(new[]{BuybackRules.SignId,ExpansionMod.MasterId,
        ExpansionMod.MasterId,Book,Cutter,EditorCommerceRules.RoughCutChipId,"energy_credit"}) &&
        kit.All(i=>i.Owned) && kit.Single(i=>i.identifier=="energy_credit").Charge==60 &&
        kit.Where(i=>i.identifier==ExpansionMod.MasterId).All(i=>i.Tape?.Role==TapeRole.Raw && TapeComplexity.Score(i.Tape)<6) &&
        PlayerStore.Instance.GetCash()==440,"apprentice and specialty store grant identical kits after retry, shop="+startShop);
    Counter().Items.Clear(); Bag().Items.Clear(); Reload();
    Check(Counter().Items.Count==0 && Bag().Items.Count==0,"loss or sale does not renew an apprentice kit, shop="+startShop);
    ModHelper.Purchase(Service); Reload();
    Check(Counter().Items.Select(i=>i.identifier).SequenceEqual(new[]{ExpansionMod.OvernightEditorId,Denoise}),
        "editor purchased second only adds missing equipment, shop="+startShop);
}
Reset(false,0,true);
ModHelper.Data["braindance_shop_kit_v1"]=255;
Reload();
Check(!CashOnlyEditorService.ApprenticeUnlocked && Counter().Items.Single().identifier==Book &&
    Bits()==4 && ModHelper.Data["braindance_shop_kit_v1"]==255 && PlayerStore.Instance.GetCash()==999,
    "legacy specialty receives only the missing handbook, preserving cash and equipment");
Reset();
network=PlayerStore.Instance.networkUpgrade;
network[Service].cost=4500;
network[ActorAppointments.UpperId]=new(){cost=3500, prerequisite=[Service]};
network[ActorAppointments.DarkId]=new(){cost=5000, prerequisite=[ActorAppointments.UpperId]};
ModHelper.Data[CutterDelivered]=1;
Reload(); Reload();
Check(network[Service].cost==4500 && network[ActorAppointments.UpperId].cost==500 &&
    network[ActorAppointments.DarkId].cost==800 && network[ActorAppointments.UpperId].prerequisite.SequenceEqual([Apprentice]) &&
    CashOnlyEditorService.CopyLicenseUnlocked && CashOnlyEditorService.ApprenticeUnlocked && !BraindanceSpecialization.KitStarted && Counter().Items.Count==0,
    "legacy editor keeps actor access, only unpurchased upgrades change price");
foreach(var flags in Enumerable.Range(0,8)) foreach(var cutterDone in new[]{false,true})
{
    Reset(bits:flags|16);
    ModHelper.Data["editor_service_starter_rough_cut"]=1;
    if(cutterDone) ModHelper.Data[CutterDelivered]=1;
    var existing=new GameItem(ExpansionMod.OvernightEditorId);
    Bag().Items.Add(existing);
    Reload(); ModHook.OnShutterOpenedLate!(); Reload();
    var expected=new List<string>();
    if((flags&2)==0) expected.Add(EditorCommerceRules.RoughCutChipId);
    if((flags&4)==0) expected.Add(Book);
    if(!cutterDone) expected.Add(Cutter);
    Check(Bits()==(flags|22) && HasReceivedCutter() && Counter().Items.Select(i=>i.identifier).SequenceEqual(expected) &&
        Bag().Items.Single()==existing && !existing.Destroyed,
        $"legacy deliveries keep the owned editor and never issue a new one, flags={flags} cutter={cutterDone}");
}
Reset(); Reload();
Check(Bits()==7 && HasReceivedCutter() && Counter().Items.Single().identifier==Cutter,
    "old complete starter kit receives only the new machine");
Counter().Items.Clear(); Reload(); ModHook.OnShutterOpenedLate!();
Check(Counter().Items.Count==0 && ModHelper.CutterCalls==1,"losing the cutter does not renew the entitlement");
Reset(); ModHelper.Data[CutterDelivered]=1; Reload();
Check(ModHelper.CutterCalls==0 && Bits()==7,"persisted cutter flag prevents a second gift across sessions");
Reset(bits:3); Reload();
Check(Bits()==7 && Counter().Items.Select(i=>i.identifier).SequenceEqual(new[]{Book,Cutter}),
    "legacy two gifts keep their old editor and chip");
Reset(bits:17); Reload();
Check(Bits()==23 && Counter().Items.Select(i=>i.identifier).SequenceEqual(new[]{"braindance_edit_chip_test", Book, Cutter}),
    "legacy chip and unknown flag preserved");
Reset(); Counter().Capacity=0; Bag().Capacity=0;
var blockedCutter=ModHelper.ValidCutter(); ModHelper.CutterFactory=()=>blockedCutter;
Reload();
Check(blockedCutter.Destroyed && !HasReceivedCutter() && Bits()==7,"no space leaves the cutter gift pending");
ModHelper.CutterFactory=ModHelper.ValidCutter; Bag().Capacity=1; ModHook.OnShutterOpenedLate!(); Reload();
Check(HasReceivedCutter() && Bag().Items.Single().identifier==Cutter && ModHelper.CutterCalls==2,
    "opening retries the cutter in the bag once and records only confirmed placement");
Reset();
var missingFactory=new GameItem(Cutter); ModHelper.CutterFactory=()=>missingFactory; Reload();
Check(!HasReceivedCutter() && missingFactory.Destroyed && Counter().Items.Count==0,
    "an empty placeholder cannot consume the cutter entitlement");
ModHelper.CutterFactory=ModHelper.ValidCutter; Reload();
Check(HasReceivedCutter() && Counter().Items.Single().identifier==Cutter,"a recovered cutter factory allows retry");
Reset(bits:3); Counter().Capacity=0; Bag().Capacity=0;
var discarded=ModHelper.Valid(); ModHelper.Factory=()=>discarded; Reload();
Check(Bits()==3 && discarded.Destroyed,"full counter and bag defer without losing entitlement");
ModHelper.Factory=ModHelper.Valid; Bag().Capacity=1; ModHook.OnShutterOpenedLate!(); Reload();
Check(Bits()==7 && ModHelper.PaperCalls==2 && Bag().Items.Single().identifier==Book && !HasReceivedCutter(),
    "one free slot prioritizes the previously promised book");
Counter().Capacity=1; Reload();
Check(Counter().Items.Single().identifier==Cutter && HasReceivedCutter() && ModHelper.PaperCalls==2,
    "a later free slot accepts the machine without repeating the book");
Reset(bits:3); ModHelper.Data[CutterDelivered]=1;
ModHelper.Factory=()=>null; Reload();
Check(Bits()==3 && Counter().Items.Count==0,"missing book registry does not consume gift");
foreach(var broken in new[]{ new GameItem(Book){onActivateSlotItemFunc=()=>{}}, new GameItem(Book){Guide=true},
    new GameItem("other"){Guide=true,onActivateSlotItemFunc=()=>{}}})
{
    ModHelper.Factory=()=>broken; ModHook.OnShutterOpenedLate!();
    Check(Bits()==3 && broken.Destroyed && Counter().Items.Count==0,"invalid book rejected: "+broken.identifier+" tagged="+broken.Guide);
}
ModHelper.Factory=ModHelper.Valid; Reload();
Check(Bits()==7 && Counter().Items.Single().identifier==Book,"registry recovery delivers book");

// The late hook runs on both shelves. Only PlaceInventorInventory runs the ordinary postfix.
var ordinary=typeof(NativeSupplyStock).GetNestedTypes(BindingFlags.NonPublic)
    .Single(t=>t.GetCustomAttribute<HarmonyPatch>()?.Targets(typeof(StoreClientList),"PlaceInventorInventory")==true)
    .GetMethod("Postfix",BindingFlags.Static|BindingFlags.NonPublic)!.CreateDelegate<Action<bool>>();
void Doctor(int roll,bool unlocked=true,bool shopStart=false,bool owned=false,bool parked=false,
    bool inStore=true,bool specialStock=false,bool tools=false,bool copierOwned=false,bool copierParked=false,bool newEditor=false,bool printerOwned=false,bool printerParked=false,bool printerUnpaid=false)
{
    Reset(unlocked:unlocked,special:shopStart); Reload();
    var store=PlayerStore.Instance;
    if(inStore) store.currentClientInstance=new(){identifier="inventor"};
    if(newEditor) { Reset(false); Reload(); store=PlayerStore.Instance; if(inStore) store.currentClientInstance=new(){identifier="inventor"}; ModHelper.Purchase(Service); }
    if(copierOwned) Bag().Items.Add(new GameItem(ExpansionMod.MachineId){Owned=true});
    if(copierParked) HiddenStashHelper.Parked.Add(new GameItem(ExpansionMod.MachineId){Owned=true});
    if(printerOwned || printerUnpaid) Bag().Items.Add(new GameItem(EditorCommerceRules.ShellPrinterId){Owned=true,UnpaidParent=printerUnpaid});
    if(printerParked) HiddenStashHelper.Parked.Add(new GameItem(EditorCommerceRules.ShellPrinterId){Owned=true});
    if(tools) Bag().Items.AddRange([new(RentalAppraiser.Id),new(BraindanceStorage.Id)]);
    if(owned) Bag().Items.Add(ModHelper.Valid());
    if(parked) HiddenStashHelper.Parked.Add(ModHelper.Valid());
    Rng.First=roll;
    var inventory=EmporiumEntry.Instance.GetAllOwnedItems(false,true);
    ModHook.OnPlaceInventorInventoryItemLate!(inventory);
    ModHook.OnPlaceInventorInventoryItemLate!(inventory);
    if(!specialStock)
    {
        ordinary(inStore);
        if(inStore) ordinary(true); // Same live customer cannot restock.
    }
    var expected=new List<string>(); var draws=new List<int>();
    if ((unlocked && !newEditor) || shopStart && CashOnlyEditorService.ApprenticeUnlocked) expected.Add(EditorCommerceRules.AutoRoughCutChipId);
    if(unlocked)
    {
        draws.Add(100);
        if(!newEditor && !copierOwned && !copierParked) expected.Add(ExpansionMod.MachineId);
        if(!printerOwned && !printerParked) expected.Add(EditorCommerceRules.ShellPrinterId);
        expected.Add(Denoise);
        expected.AddRange([EditorCommerceRules.RentalId,EditorCommerceRules.RemoveRentalId]);
        expected.AddRange(EditorCommerceRules.JacksonBatch(roll,n=>{draws.Add(n);return 0;},!newEditor).Select(p=>p.Id).Except(expected).ToArray());
        draws.Add(100);
        expected.Add(EditorCommerceRules.ProgramId);
    }
    if(!specialStock)
    {
        if(unlocked)
        {
            draws.AddRange([100,100]);
            expected.AddRange(Enumerable.Repeat(ExpansionMod.CarrierId,3));
            if(!tools) expected.AddRange([RentalAppraiser.Id,BraindanceStorage.Id]);
        }
        draws.Add(100);
        if(unlocked || roll<25) expected.Add(PlayerCatalog.BasicId);
    }
    Check(RNG.Chances.SequenceEqual(unlocked && !specialStock ? new[]{50,25} : Array.Empty<int>()),
          "compute modules require ordinary Jackson stock and editor access");
    bool book=!specialStock && (unlocked || shopStart) && !owned && !parked;
    if(book) expected.Add(Book);
    string shelf=specialStock?"special":inStore?"in-store":"underground";
    Check(store.Stock.SequenceEqual(expected) && Rng.Calls.SequenceEqual(draws) &&
        ModHelper.PaperCalls==(book?1:0),$"Jackson {shelf} roll={roll} unlocked={unlocked} shop={shopStart} owned={owned} parked={parked} tools={tools}");
}
foreach (int level in new[]{0,1,2})
foreach (int trial in new[]{24,25,49,50})
{
    Reset(); Reload();
    NetworkUpgrade.JacksonLevel=level; RNG.Result=trial;
    PlayerStore.Instance.currentClientInstance=new(){identifier="inventor"};
    ordinary(true); ordinary(true);
    int expected=(trial<50 ? level+1 : 0)+(trial<25 ? 1 : 0);
    Check(RNG.Chances.SequenceEqual(Enumerable.Repeat(50,level+1).Append(25)) &&
          PlayerStore.Instance.Stock.Count(id=>id==EditorCommerceRules.ComputeModuleId)==expected,
          $"Jackson level {level} offers compute modules only once at roll {trial}");
}
Doctor(99); Doctor(99,owned:true); Doctor(99,parked:true);
Doctor(9); Doctor(0); Doctor(0,owned:true); Doctor(9,parked:true);
Doctor(0,false); Doctor(0,false,true); Doctor(0,false,true,true); Doctor(0,false,true,false,true); Doctor(0,true,true);
Doctor(99,inStore:false); Doctor(9,inStore:false,parked:true); Doctor(0,inStore:false,tools:true,owned:true);
Doctor(99,false,true,inStore:false); Doctor(99,false,false,inStore:false);
Doctor(0,inStore:false,specialStock:true); Doctor(99,inStore:false,specialStock:true);
Doctor(0,false,true,inStore:false,specialStock:true);
Doctor(99,copierOwned:true); Doctor(99,copierParked:true); Doctor(0,copierOwned:true);
Doctor(99,newEditor:true); Doctor(99,printerOwned:true); Doctor(99,printerParked:true); Doctor(99,printerUnpaid:true); Doctor(0,printerOwned:true); Doctor(99,inStore:false,printerOwned:true);
Reset(); Reload(); ModHelper.Factory=()=>new GameItem(Book);
ModHook.OnPlaceInventorInventoryItemLate!(new());
ordinary(false);
Check(ModHelper.PaperCalls==1 && PlayerStore.Instance.Stock.Count==14 && !PlayerStore.Instance.Stock.Contains(Book),"bad Jackson book leaves normal and random goods intact");
Reset(); Reload();
PlayerStore.Instance.currentClientInstance=new(){identifier="scavGeneral"};
ordinary(true);
Check(Rng.Calls.Count==0 && ModHelper.PaperCalls==0,"wrong live customer cannot stock a handbook");
PlayerStore.Instance.currentClientInstance=new(){identifier="inventor"};
PlayerStore.Instance.AcceptBook=false;
ordinary(true); ordinary(true);
Check(ModHelper.PaperCalls==1 && !PlayerStore.Instance.Stock.Contains(Book),"failed placement is not rolled twice");
PlayerStore.Instance.currentClientInstance=new(){identifier="inventor"};
PlayerStore.Instance.AcceptBook=true;
ordinary(true);
Check(ModHelper.PaperCalls==2 && PlayerStore.Instance.Stock.Last()==Book,"later Jackson visit can stock a fresh handbook");

// Real service unlock transitions: the two rough-cut chip IDs must never enter Jackson's
// stock before the apprentice service, including the underground inventory hook.
{
    Reset(false); Reload();
    var store=PlayerStore.Instance;
    void StockRoughChips()
    {
        store.Stock.Clear(); store.Attempts.Clear();
        var snapshot=EmporiumEntry.Instance.GetAllOwnedItems(false,true);
        ModHook.OnPlaceInventorInventoryItemLate!(snapshot);
        ModHook.OnPlaceInventorInventoryItemLate!(snapshot);
    }
    StockRoughChips();
    Check(!store.Attempts.Any(EditorCommerceRules.IsRoughCutChip),"locked apprentice: neither rough-cut chip offered");
    ModHelper.Purchase(Service);
    StockRoughChips();
    Check(!store.Attempts.Any(EditorCommerceRules.IsRoughCutChip),"advanced editor alone does not bypass apprentice gate");
    ModHelper.Purchase(Apprentice);
    StockRoughChips();
    Check(store.Stock.Count(id=>id==EditorCommerceRules.AutoRoughCutChipId)==1 &&
          !store.Stock.Contains(EditorCommerceRules.RoughCutChipId),"paid apprentice: automatic chip available exactly once; starter remains a gift");
    Reload(); StockRoughChips();
    Check(store.Stock.Count(id=>id==EditorCommerceRules.AutoRoughCutChipId)==1,"paid apprentice entitlement survives reload");
    Reset(false); Reload();
    store=PlayerStore.Instance;
    ModHelper.Purchase(Apprentice);
    StockRoughChips();
    Check(PlayerStore.Instance.Stock.Count(id=>id==EditorCommerceRules.AutoRoughCutChipId)==1,
          "apprentice alone suffices without advanced editor");
}
// First printer guarantee shares the native stock hook; only one entry even when the
// random machine draw also selects it. Rejected placements do not consume ownership.
{
    const string printer=EditorCommerceRules.ShellPrinterId;
    Reset(); Reload();
    var store=PlayerStore.Instance;
    void PrinterStock(int roll,int later,bool owns,bool accepts)
    {
        store.Attempts.Clear(); store.Stock.Clear(); store.AcceptProducts=accepts;
        Rng.Calls.Clear(); Rng.First=roll; Rng.Later=later;
        var snapshot=new List<GameItem>{new(ExpansionMod.MachineId){Owned=true}};
        if(owns) snapshot.Add(new(printer){Owned=true});
        ModHook.OnPlaceInventorInventoryItemLate!(snapshot);
        ModHook.OnPlaceInventorInventoryItemLate!(snapshot);
    }
    PrinterStock(0,2,false,true);
    Check(store.Stock.Count(id=>id==printer)==1 && store.Attempts.Count(id=>id==printer)==1,"first printer skips duplicate lottery win");
    PrinterStock(99,0,true,true);
    Check(!store.Stock.Contains(printer),"owned printer does not bypass normal stock chance");
    PrinterStock(0,2,true,true);
    Check(store.Stock.Count(id=>id==printer)==1,"owned printer can still win the normal lottery");
    PrinterStock(99,0,false,false);
    Check(store.Attempts.Contains(printer) && !store.Stock.Contains(printer),"full merchant table does not falsely record printer ownership");
    PrinterStock(99,0,false,true);
    Check(store.Stock.Count(id=>id==printer)==1,"next visit retries guarantee after failed placement");
}
// Separate the original equipment roll, three independent guarantees and the new 8% roll.
{
    const string rent=EditorCommerceRules.RentalId, remove=EditorCommerceRules.RemoveRentalId, program=EditorCommerceRules.ProgramId;
    List<string> Stock(int roll=99,int later=99, params GameItem[] owned)
    {
        var store=PlayerStore.Instance;
        Rng.First=roll; Rng.Later=later; Rng.Calls.Clear();
        store.Stock.Clear();
        var snapshot=owned.ToList();
        snapshot.Add(new GameItem(ExpansionMod.MachineId){Owned=true});
        snapshot.Add(new GameItem(EditorCommerceRules.ShellPrinterId){Owned=true});
        ModHook.OnPlaceInventorInventoryItemLate!(snapshot);
        ModHook.OnPlaceInventorInventoryItemLate!(snapshot);
        Check(store.Stock.Count(id=>id==EditorCommerceRules.AutoRoughCutChipId)==1,
            "Jackson offers one automatic rough-cut chip per stock generation");
        return store.Stock.Where(id=>id!=EditorCommerceRules.AutoRoughCutChipId).ToList();
    }
    Reset(); Reload();
    string[] essentials=[Denoise,rent,remove];
    Check(Stock().SequenceEqual(essentials),"all three guaranteed when the old batch misses");
    Check(Enumerable.Range(0,100).Count(i=>Stock(99,i).Contains(program))==8 &&
          EditorCommerceRules.Programmable.Price==400,"programmer independent stock, exactly eight of a hundred");
    Check(Stock(0,0).Distinct().Count()==Stock(0,0).Count(),"no repeat when old batch includes a guaranteed chip");
    var gift=new GameItem(Denoise){Owned=true};
    Check(Stock(99,99,gift).SequenceEqual([rent,remove]) && Stock().Contains(Denoise),"owned gift stops guarantee only while held");
    HiddenStashHelper.Parked.Add(new(rent){Owned=true});
    Check(Stock().SequenceEqual([Denoise,remove]),"parked chip counts as held");
    HiddenStashHelper.Parked.Clear();
    Check(Stock(99,99,new GameItem(program){Owned=true,Programs=[remove]}).SequenceEqual([Denoise,rent]),"programmed functions count while held");
    Check(Stock(99,99,new GameItem(remove){Owned=true,UnpaidParent=true}).SequenceEqual(essentials),"unpaid containers excluded");
    var remember=typeof(EditorCommerce).GetNestedType("RememberPurchase",BindingFlags.NonPublic)!
        .GetMethod("Postfix",BindingFlags.Static|BindingFlags.NonPublic)!.CreateDelegate<Action<PlayerStore,GameItem,int>>();
    var seller=PlayerStore.Instance;
    var sale=new GameItem(rent);
    remember(seller,sale,100);
    Check(Stock().Contains(rent),"unpaid table items never set purchase history");
    seller.OnItemBought(sale,100); remember(seller,sale,100); Reload();
    Check(Stock().SequenceEqual([Denoise,remove]),"purchases survive reload and disposal, independently");
    Stock(99,99,new GameItem(Denoise){Owned=true,Receipt=true});
    Check(Stock().SequenceEqual([remove]) && Stock(0,0).Contains(Denoise),"legacy receipt restores old random availability");
    Reset(); Reload();
    Check(Stock().SequenceEqual(essentials),"fresh save has no purchase history");
}
// A successful previous visit or an acknowledged introduction suppresses only the opening greeting.
{
    Reset(); Reload();
    var make=typeof(EditorCommerce).GetMethod("MakeRetired",BindingFlags.Static|BindingFlags.NonPublic)!;
    StoreClient NewRetired()=>(StoreClient)make.Invoke(null,null)!;
    var first=NewRetired();
    Check(first.mainDialogue.Spoken.Contains("retired_editor_greet"),"retired editor first visit includes the introduction");
    PlayerStore.Instance.currentClientInstance=first; first.mainDialogue.Start!();
    Check(!NewRetired().mainDialogue.Spoken.Contains("retired_editor_greet"),"retired editor later visits omit introduction even before stock succeeds");
    Reset(); Reload(); ModHelper.Data[Last]=3;
    Check(!NewRetired().mainDialogue.Spoken.Contains("retired_editor_greet"),"old save with completed visit omits introduction");
}
void Retired(bool products,bool book,bool lost=false,bool parked=false,bool cutter=true, bool licensed=false, bool apprentice=true)
{
    Reset(false,0); Reload();
    var store=PlayerStore.Instance;
    if(apprentice) ModHelper.Purchase(Apprentice);
    ModHelper.Purchase(Service);
    if(licensed) ModHelper.Purchase(CashOnlyEditorService.CopyLicenseId);
    if(lost)
    {
        Counter().Items.RemoveAll(i=>i.identifier==Cutter);
        var chip=Counter().Items.Single(i=>i.identifier==EditorCommerceRules.RoughCutChipId);
        Counter().Items.Remove(chip);
        if(parked) HiddenStashHelper.Parked.Add(chip);
    }
    var manager=new StoreClientManager();
    ModHook.OnGenerateCustomerVeryLate!(manager);
    Check(manager.GetClientStack().Count==0,"retired not due on purchase day");
    ++StoreStation.Day;
    ModHook.OnGenerateCustomerVeryLate!(manager); ModHook.OnGenerateCustomerVeryLate!(manager);
    var client=manager.GetClientStack().Single();
    Check(store.Attempts.Count==0 && client.clientIntent==StoreClient.ClientIntent.SELL,"one queued seller, no premature stock");
    Check(client.clientItemFeatureBuying.SequenceEqual(new[]{"premiumBuy15"}),"retired editor registers the native difficulty markup exactly once before listing every product");
    store.currentClientInstance=client; store.AcceptProducts=products; store.AcceptBook=book; store.AcceptCutter=cutter;
    client.mainDialogue.Finish(); client.mainDialogue.Finish();
    var goods=new[] { RentalAppraiser.Id }.Concat(EditorCommerceRules.RetiredStock(_=>0,licensed,new HashSet<string>{Denoise}).Append(BraindanceStorage.Listing).Select(p=>p.Id)).ToList();
    Check(!store.Attempts.Contains(Denoise) && store.Attempts.Contains(EditorCommerceRules.RemoveRentalId),
          "retired stock swaps the already granted denoise chip for an unavailable recipe");
    if(lost && !parked) goods.Add(EditorCommerceRules.RoughCutChipId);
    var requests=goods.Append(Cutter).Append(EditorCommerceRules.ComputeModuleId).Append(Book);
    Check(RNG.Chances.SequenceEqual(new[]{50,50,25}) && EditorCommerceRules.ComputeModule.Price==250,
        "retired editor offers one compute module plus three independent chances");
    Check(store.Attempts.SequenceEqual(requests) && client.Introduced==1 &&
        store.Stock.SequenceEqual(requests.Where(id=>id==Book?book:id==Cutter?cutter:products)) &&
        ModHelper.Data.GetValueOrDefault(Last,-1)==(products?StoreStation.Day:-1),
        $"retired offers one reader before other stock and one cutter before the book, replaces missing chips and preserves cooldown, lost={lost} parked={parked}");
    if (products)
    {
        // A repeat customer must still carry exactly one reader even when the player already owns it.
        Bag().Items.Add(new GameItem(RentalAppraiser.Id){Owned=true});
        store.currentClientInstance=null; store.Attempts.Clear(); store.Stock.Clear();
        Rng.Calls.Clear(); Rng.First=0; Rng.Later=99;
        StoreStation.Day=4;
        var nextManager=new StoreClientManager();
        ModHook.OnGenerateCustomerVeryLate!(nextManager);
        var next=nextManager.GetClientStack().Single();
        // Snapshot at the actual offer, including changes since queuing.
        var ids=EditorCommerceRules.NormalChips.Select(p=>p.Id).Where(id=>id!=Denoise).ToArray();
        foreach (var id in ids.Skip(4)) Bag().Items.Add(new GameItem(id){Owned=true});
        HiddenStashHelper.Parked.Add(new GameItem(ids[0]){Owned=true});
        Bag().Items.Add(new GameItem(EditorCommerceRules.ProgramId){Owned=true,Programs=[ids[1]]});
        Bag().Items.Add(new GameItem(ids[2]){Owned=true,UnpaidParent=true});
        Bag().Items.Add(new GameItem(ids[3]){Owned=false});
        store.currentClientInstance=next;
        next.mainDialogue.Finish(); next.mainDialogue.Finish();
        Check(store.Attempts.Where(ids.Contains).Take(2).OrderBy(id=>id).SequenceEqual(ids.Skip(2).Take(2).OrderBy(id=>id)),
              "retired checks actual holdings, programmed and parked chips, excluding unpaid items and their contents");
        Check(store.Attempts.First()==RentalAppraiser.Id &&
              store.Attempts.Count(id=>id==RentalAppraiser.Id)==1 &&
              store.Stock.Count(id=>id==RentalAppraiser.Id)==1 &&
              ModHelper.Data.GetValueOrDefault(Last,-1)==StoreStation.Day,
              "retired Thursday always offers one reader even if already owned and random chips differ");
    }
}
Retired(true,true,licensed:true); Retired(true,true,apprentice:false); Retired(true,true); Retired(false,true); Retired(true,false); Retired(false,false);
Retired(true,true,lost:true); Retired(true,true,lost:true,parked:true);
Retired(true,true,cutter:false); Retired(false,false,cutter:false);
Console.WriteLine($"TOTAL {count} PASS");
