using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class RentalCategory
    {
        internal static UnityEngine.Color32 LabelColor => new UnityEngine.Color32(201,139,230,255);

        internal static void OnChanged(GameItem item)
        {
            var tape = ExpansionMod.ReadTape(item);
            if (tape != null) Sync(item, tape);
        }

        internal static void Sync(GameItem item, Tape tape)
        {
            NativeCategory.Set(item, NativeCategory.RentalType, RentalNativeLabel.ClaimedRental(item, tape));
        }

        [HarmonyPatch(typeof(TypeHelper), nameof(TypeHelper.GetTypeColor))]
        private static class PurpleType
        {
            private static void Postfix(string __0, ref UnityEngine.Color __result)
            {
                if (__0 == NativeCategory.RentalType) __result = LabelColor;
            }
        }
    }
}
