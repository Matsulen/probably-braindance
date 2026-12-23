using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace BraindanceExpansion
{
    internal static class ShellCatalog
    {
        internal const string Shape = "shapes", Palette = "palettes", Screen = "screens";
        internal const string BlueprintPrefix = "braindance_shell_blueprint_";
        internal sealed class Entry
        {
            public string Kind { get; set; } = "";
            public string Id { get; set; } = "";
            public string Route { get; set; } = "";
            public int Amount { get; set; }
            public string Faction { get; set; } = "";
            public int Rgb { get; set; }
            public int[] Colors { get; set; } = Array.Empty<int>();
            public int ScreenX { get; set; } = 18;
            public int ScreenY { get; set; } = 4;
            public bool IrregularScreen { get; set; }
            public bool BlackOnly { get; set; }
            internal string Name => ExpansionMod.L("shell_" + Kind + "_" + Id);
            internal string ItemId => BlueprintPrefix + Kind + "_" + Id;
            internal string SaveKey => "shell_blueprint_v1." + Kind + "." + Id;
        }
        private static Entry[] entries = Array.Empty<Entry>();
        private static Dictionary<(string Kind,string Id),Entry> byId=new Dictionary<(string,string),Entry>();
        private static readonly string[] Kinds = { Shape, Palette, Screen };
        private static readonly HashSet<string> Routes = new HashSet<string>(new[] { "starter", "merchant", "sales", "market", "reputation" }, StringComparer.Ordinal);
        // Stable item factories must remain available if a user changes the catalog.
        private static readonly string[] MerchantItems = { "shapes_rounded", "shapes_sprout", "palettes_copper", "palettes_rose", "screens_orbit", "screens_bloom", "screens_signal" };
        internal static void Load(ModLog? log)
        {
            try { Parse(ModHelper.ReadModFileText(ExpansionMod.Id, "Data/shell-printer.json")); }
            catch(Exception error) { log?.Warning("Shell printer catalog unavailable: " + error.GetType().Name); }
        }
        internal static void Parse(string json)
        {
            var loaded = JsonConvert.DeserializeObject<Entry[]>(json) ?? Array.Empty<Entry>();
            if (loaded.Length > 128 || loaded.Any(x => x == null || !Kinds.Contains(x.Kind) ||
                string.IsNullOrEmpty(x.Id) || x.Id.Length > 24 || x.Id.Any(c => !(c == '-' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9')) ||
                (x.Kind == Palette && (x.Colors == null || x.Colors.Length != 4 || x.Colors.Any(c => c < 0 || c > 0xffffff))) ||
                (x.Kind == Shape && (x.ScreenX < 0 || x.ScreenX > 22 || x.ScreenY < 0 || x.ScreenY > 9)) ||
                !Routes.Contains(x.Route) || x.Amount < 0 || x.Amount > 100000000 || x.Rgb < 0 || x.Rgb > 0xffffff ||
                (x.Route == "reputation" && x.Faction != "FACTION_UPPER_LEVEL" && x.Faction != "FACTION_BLACK_MARKET")) ||
                loaded.Select(x => x.SaveKey).Distinct(StringComparer.Ordinal).Count() != loaded.Length ||
                Kinds.Any(k => !loaded.Any(x => x.Kind == k && x.Route == "starter")))
                throw new FormatException("Invalid shell catalog.");
            var index=loaded.ToDictionary(x=>(x.Kind,x.Id));
            entries = loaded;byId=index;
        }
        internal static Entry? Find(string kind, string id) => byId.TryGetValue((kind,id??""),out var entry)?entry:null;
        internal static string[] Options(string kind) => new[]{""}.Concat(entries.Where(x => x.Kind == kind).Select(x => x.Id)).ToArray();
        // Recording identity is independent of its current contraband status, including mosaic.
        private static bool AvailableFor(Entry x,bool black) => x.Kind==Shape ? black || !x.BlackOnly : x.BlackOnly==black;
        internal static string[] OptionsFor(string kind,bool black) => new[]{""}.Concat(
            entries.Where(x=>x.Kind==kind&&AvailableFor(x,black)).OrderBy(x=>Unlocked(x)?0:1).Select(x=>x.Id)).ToArray();
        private static bool EligibleAxis(string kind,string id,bool black) =>
            string.IsNullOrEmpty(id) || (Find(kind,id) is Entry x && AvailableFor(x,black));
        internal static bool Eligible(ShellAppearance value,bool black) =>
            EligibleAxis(Shape,value.Shape,black)&&EligibleAxis(Palette,value.Palette,black)&&EligibleAxis(Screen,value.Screen,black);
        internal static bool CanPrintFor(ShellAppearance value,bool black) => Eligible(value,black)&&CanPrint(value);
        internal static ShellAppearance NormalizeFor(ShellAppearance value,bool black) => new ShellAppearance(
            EligibleAxis(Shape,value.Shape,black)?value.Shape:"",
            EligibleAxis(Palette,value.Palette,black)?value.Palette:"",
            EligibleAxis(Screen,value.Screen,black)?value.Screen:"");
        internal static bool Unlocked(Entry? x) => x!=null && (x.Route=="starter" ||
            PlayerStore.HasInstance && ModHelper.GetModDataInt(ExpansionMod.Id,x.SaveKey,0)!=0);
        internal static double Progress(Entry x)
        {
            if(!PlayerStore.HasInstance)return 0;
            switch(x.Route)
            {
                case "merchant":return Math.Max(0,PlayerStore.Instance.GetCash());
                case "sales":return ShellUnlocks.Sales;
                case "market":return MarketDone(x)?1:0;
                case "reputation":return x.Faction=="FACTION_BLACK_MARKET"?
                    StoreReputation.GetBMReputation():StoreReputation.GetULReputation();
                default:return 0;
            }
        }
        internal static bool Meets(double progress,int target)=>!double.IsNaN(progress)&&progress>=target;
        internal static bool CanClaim(Entry x,bool black)=>PlayerStore.HasInstance &&
            AvailableFor(x,black)&&!Unlocked(x)&&Meets(Progress(x),Target(x));
        internal static bool TryClaim(Entry x,bool black)
        {
            if(!ReferenceEquals(Find(x.Kind,x.Id),x)||!CanClaim(x,black))return false;
            if(x.Route=="merchant")return CashCommit.TryPay(PlayerStore.Instance,x.Amount,(x.SaveKey,"1"));
            ModHelper.SetModDataInt(ExpansionMod.Id,x.SaveKey,1);
            return Unlocked(x);
        }
        // Before the manual claim UI, sales and market milestones unlocked automatically.
        // Migrate already earned milestones once, not future milestones.
        internal static void MigrateAutomatic()
        {
            const string migration="shell_manual_unlock_v1";
            if(!PlayerStore.HasInstance||entries.Length==0||ModHelper.GetModDataInt(ExpansionMod.Id,migration,0)!=0)return;
            bool legacy=ModHelper.GetModData(ExpansionMod.Id,"shell_sales_v1","")!=""||
                ModHelper.GetModData(ExpansionMod.Id,"shell_orders_v1","")!="";
            foreach(var x in entries)
                if(legacy&&(x.Route=="sales"||x.Route=="market"||x.Route=="reputation")&&!Unlocked(x)&&
                    (x.Route=="market"?ShellUnlocks.Market>=x.Amount:Meets(Progress(x),x.Amount)))
                    ModHelper.SetModDataInt(ExpansionMod.Id,x.SaveKey,1);
            ModHelper.SetModDataInt(ExpansionMod.Id,migration,1);
        }
        internal static bool CanPrint(ShellAppearance value) =>
            Allowed(Shape,value.Shape) && Allowed(Palette,value.Palette) && Allowed(Screen,value.Screen);
        private static bool Allowed(string kind,string id) => string.IsNullOrEmpty(id) || Unlocked(Find(kind,id));
        internal static bool Known(ShellAppearance value) =>
            KnownAxis(Shape,value.Shape) && KnownAxis(Palette,value.Palette) && KnownAxis(Screen,value.Screen);
        private static bool KnownAxis(string kind,string id) => string.IsNullOrEmpty(id) || Find(kind,id)!=null;
        internal static string Label(string kind, string id) => Find(kind,id)?.Name ?? ExpansionMod.L("shell_default");
        internal static Entry[] MerchantStock() => entries.Where(x => x.Route == "merchant" && MerchantItems.Contains(x.Kind + "_" + x.Id) && !Unlocked(x)).ToArray();
        internal static void Register(ModItemDirectory dir)
        {
            foreach (var suffix in MerchantItems)
            {
                string id = BlueprintPrefix + suffix;
                dir.Add(id, () => ShellUnlocks.CreateBlueprint(id));
            }
        }
        internal static int MarketChance=>Balance.Int("machines.shell_printer.market_chance",35,0,100,"Share of club requests for shell exhibition.");
        internal static int Target(Entry x)=>x.Route=="market"?1:x.Amount;
        internal static string MarketSubject(Entry x)=>"shell-"+x.Kind+"-"+x.Id;
        internal static Entry? MarketEntry(string subject)=>entries.FirstOrDefault(x=>x.Route=="market"&&MarketSubject(x)==subject);
        internal static bool MarketDone(Entry x)=>PlayerStore.HasInstance&&ModHelper.GetModDataInt(ExpansionMod.Id,x.SaveKey+".fulfilled",0)!=0;
        internal static Entry[] PendingMarket()=>entries.Where(x=>x.Route=="market"&&!Unlocked(x)&&!MarketDone(x)).ToArray();
        internal static void CompleteMarket(Entry x)
        {
            if(PlayerStore.HasInstance&&ReferenceEquals(MarketEntry(MarketSubject(x)),x))
                ModHelper.SetModDataInt(ExpansionMod.Id,x.SaveKey+".fulfilled",1);
        }
        internal static void CompleteLegacyMarket()
        {
            foreach(var x in PendingMarket())
                if(ShellUnlocks.Market>=x.Amount)CompleteMarket(x);
        }
        internal static bool HasMarketRewards=>entries.Any(x=>x.Route=="market"&&!Unlocked(x)&&!Meets(Progress(x),Target(x)));
        internal static Entry? Blueprint(string id) => entries.FirstOrDefault(x => x.ItemId == id);
    }

    internal readonly struct ShellAppearance : IEquatable<ShellAppearance>
    {
        internal readonly string Shape, Palette, Screen;
        internal ShellAppearance(string shape, string palette, string screen)
        { Shape = shape ?? ""; Palette = palette ?? ""; Screen = screen ?? ""; }
        internal bool Empty => string.IsNullOrEmpty(Shape) && string.IsNullOrEmpty(Palette) && string.IsNullOrEmpty(Screen);
        internal string Encode() => Empty ? "" : Shape + "/" + Palette + "/" + Screen;
        internal ShellAppearance WithAxis(int axis,string id) => axis==0 ? new ShellAppearance(id,Palette,Screen) :
            axis==1 ? new ShellAppearance(Shape,id,Screen) : axis==2 ? new ShellAppearance(Shape,Palette,id) : this;
        internal static bool TryRead(string? data, out ShellAppearance value)
        {
            value = default;
            if (string.IsNullOrEmpty(data)) return true;
            if (data!.Length > 75) return false;
            var fields = data.Split('/');
            if (fields.Length != 3 || Array.Exists(fields, field => field.Length > 24 ||
                field.Any(c => !(c == '-' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9')))) return false;
            value = new ShellAppearance(fields[0],fields[1],fields[2]);
            return true;
        }
        public bool Equals(ShellAppearance other) => (Shape??"")==(other.Shape??"")&&(Palette??"")==(other.Palette??"")&&(Screen??"")==(other.Screen??"");
        public override bool Equals(object? other) => other is ShellAppearance value && Equals(value);
        public override int GetHashCode() => unchecked((StringComparer.Ordinal.GetHashCode(Shape??"")*397^StringComparer.Ordinal.GetHashCode(Palette??""))*397^StringComparer.Ordinal.GetHashCode(Screen??""));
    }
}
