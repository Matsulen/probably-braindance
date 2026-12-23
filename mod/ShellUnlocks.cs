using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class ShellUnlocks
    {
        private const string SalesKey="shell_sales_v1", MarketKey="shell_orders_v1";
        private static bool enabled;
        internal static int Sales => ModHelper.GetModDataInt(ExpansionMod.Id,SalesKey,0);
        internal static int Market => ModHelper.GetModDataInt(ExpansionMod.Id,MarketKey,0);
        internal static void Enable() { enabled=true; ModHook.OnGameLoadedInit+=Reset; ModHook.OnGameLoadedLate+=Migrate; ModHook.OnNewGameStarted+=NewRun; }
        internal static void Disable() { enabled=false; ModHook.OnGameLoadedInit-=Reset; ModHook.OnGameLoadedLate-=Migrate; ModHook.OnNewGameStarted-=NewRun; Reset(); }
        private sealed class Visit {}
        private static ConditionalWeakTable<StoreClient,Visit> visits=new ConditionalWeakTable<StoreClient,Visit>();
        private static void Reset() => visits=new ConditionalWeakTable<StoreClient,Visit>();
        private static void Add(string key,int previous,int amount)
        {
            if(enabled && amount>0 && PlayerStore.HasInstance)
                ModHelper.SetModDataInt(ExpansionMod.Id,key,(int)Math.Min(int.MaxValue,(long)Math.Max(0,previous)+amount));
        }
        private static void Migrate() { if(enabled) ShellCatalog.MigrateAutomatic(); }
        private static void NewRun(string ignored) { if(enabled && PlayerStore.HasInstance) ModHelper.SetModDataInt(ExpansionMod.Id,"shell_manual_unlock_v1",1); }
        internal static void MarketCompleted() => Add(MarketKey,Market,1);
        internal static void Vended(Tape tape,int value) { if(tape.Role==TapeRole.Finished) Add(SalesKey,Sales,value); }
        internal static GameItem CreateBlueprint(string id)
        {
            var item=ItemDirectory.CreateEmptyItem(id);
            item.SetSpriteAndShapeFromMod(ExpansionMod.Id,SpriteKeys.PremiumChipSprite);
            InventoryArt.SetNewFootprint(item,1,1);
            void Describe() {
                var entry=ShellCatalog.Blueprint(id);
                item.name=ExpansionMod.L("shell_blueprint",entry?.Name??ExpansionMod.L("shell_unknown"));
                item.shortDescription=ExpansionMod.L("shell_blueprint_desc");
                EditorCommerce.ApplyPrice(item,entry?.Amount??150);
            }
            Describe(); item.onLoaded+=_=>Describe();
            return item;
        }
        [HarmonyPatch(typeof(PlayerStore),nameof(PlayerStore.OnItemBought),new[]{typeof(GameItem),typeof(int)})]
        private static class Purchase
        {
            private static void Postfix(GameItem __0,int __1)
            {
                if(!enabled || __1<=0 || __0==null || !GeneralHelper.IsItemOwned(__0)) return;
                var entry=ShellCatalog.Blueprint(__0.identifier);
                if(entry?.Route=="merchant") ModHelper.SetModDataInt(ExpansionMod.Id,entry.SaveKey,1);
            }
        }
        [HarmonyPatch(typeof(SoldItem),nameof(SoldItem.TrackItem),new[]{typeof(GameItem),typeof(StoreClient),typeof(int)})]
        private static class Retail
        {
            private static void Postfix(GameItem __0,int __2)
            {
                if(enabled && __2>0 && ExpansionMod.ReadTape(__0) is Tape tape && !tape.Content.IsRental)
                    Vended(tape,__2);
            }
        }
        [HarmonyPatch(typeof(StoreClientList),nameof(StoreClientList.PlaceInventorInventory),new[]{typeof(bool)})]
        private static class Jackson
        {
            private static void Postfix(bool __0)
            {
                if(!enabled || !__0 || !CashOnlyEditorService.EditorUnlocked || !PlayerStore.HasInstance ||
                    !(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint() is StoreClient visitor) ||
                    visitor.identifier!="inventor" || visits.TryGetValue(visitor,out _)) return;
                visits.Add(visitor,new Visit());
                var store=PlayerStore.Instance;
                var shop=EmporiumEntry.Instance;
                if(shop==null) return;
                if(!shop.GetAllOwnedItems(false,true).Exists(EditorCommerce.IsOwnedPrinter) &&
                    !HiddenStashHelper.GetParkedItems().Exists(EditorCommerce.IsOwnedPrinter))
                    return;
                var stock=ShellCatalog.MerchantStock();
                if(stock.Length>0 && UnityEngine.Random.Range(0,100)<BlueprintChance)
                    Offer(store,stock[UnityEngine.Random.Range(0,stock.Length)].ItemId);
            }
        }
        private static int BlueprintChance => Balance.Int("machines.shell_printer.blueprint_chance",65,0,100,"Chance Jackson adds a cosmetic blueprint.");
        private static void Offer(PlayerStore store,string id)
        {
            var item=ModHelper.SpawnItem(id);
            if(item==null) return;
            if(!store.TryAddDirectSellingItemToTable(item,false,false) && item.parentInventory==null) item.Destroy();
        }
    }
}
