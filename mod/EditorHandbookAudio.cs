using HarmonyLib;

namespace BraindanceExpansion
{
    // Both new and restored guides receive their sprite before the paper sound defaults.
    [HarmonyPatch(typeof(BookHelper), nameof(BookHelper.InitPaperGuide), new[] { typeof(GameItem) })]
    internal static class EditorHandbookAudio
    {
        private static void Postfix(GameItem __0)
        {
            if (__0?.identifier == EditorServiceRules.HandbookId && __0.spriteAtlasPath == ExpansionMod.Id)
                BookHelper.InitGuide(__0);
        }
    }
}
