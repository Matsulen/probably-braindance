using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class NativeCategory
    {
        internal const string Type = "BRAINDANCE_EXPANSION_MEDIA";
        internal const string UnfinishedType = "BRAINDANCE_EXPANSION_UNFINISHED";
        internal const string RentalType = "BRAINDANCE_EXPANSION_RENTAL";
        internal const string CopyType = "BRAINDANCE_EXPANSION_COPY";

        internal static void Set(GameItem item, string type, bool present)
        {
            if (item.IsGameItemType(type) == present) return;
            if (present) item.SetGameItemType(type);
            else item.RemoveGameItemType(type);
        }

        internal static void SyncCopy(GameItem item, Tape? tape) =>
            Set(item, CopyType, tape != null && TapeMarketRules.IsCopy(tape));

        // Vanilla uses this same lookup for clientele, inventory tooltips and trade.
        // Resolve only our own IDs in the active locale. Leave the shared table alone.
        [HarmonyPatch(typeof(TypeHelper), nameof(TypeHelper.GetTypeDisplayName))]
        private static class DisplayName
        {
            private static bool Prefix(string __0, ref string __result)
            {
                string key;
                switch (__0)
                {
                    case Type: key = "native_bd_type"; break;
                    case UnfinishedType: key = "native_bd_unfinished"; break;
                    case RentalType: key = "rental_label_rental"; break;
                    case CopyType: key = "native_bd_copy"; break;
                    case BuybackSign.ShowcaseType: key = "buyback_sign_forecast_type"; break;
                    default: return true;
                }
                __result = ExpansionMod.L(key);
                return false;
            }
        }
    }
}
