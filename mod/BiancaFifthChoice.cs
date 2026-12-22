using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BraindanceExpansion
{
    // Some vanilla layouts ship only four choice bubbles. Extend this conversation only.
    [HarmonyPatch(typeof(DialogUIManager), nameof(DialogUIManager.DisplayChoice))]
    internal static class BiancaFifthChoice
    {
        private static List<DialogChoiceBubble>? owner;
        private static DialogChoiceBubble? added;

        internal static void Release()
        {
            var bubble = added;
            if (bubble is null) return;
            added = null;
            owner?.RemoveAll(item => ReferenceEquals(item, bubble));
            owner = null;
            if (bubble != null)
            {
                bubble.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(bubble.gameObject);
            }
        }

        [HarmonyPatch(typeof(DialogUIManager), "EndConversation")]
        private static class ConversationEnded
        {
            private static void Postfix(List<DialogChoiceBubble> ___dialogChoiceBubbles)
            {
                if (ReferenceEquals(owner, ___dialogChoiceBubbles)) Release();
            }
        }

        private static void Prefix(DialogUIManager __instance, List<DialogChoiceBubble> ___dialogChoiceBubbles)
        {
            bool investment = BiancaStory.IsInvestmentMenu(__instance.GetCurrentDialog());
            if (owner != null && (!investment || !ReferenceEquals(owner, ___dialogChoiceBubbles) ||
                added == null || !owner.Contains(added))) Release();
            if (!investment || ___dialogChoiceBubbles.Count != 4) return;
            var last = ___dialogChoiceBubbles[3];
            if (!(last.transform is RectTransform original)) return;
            var previous = ___dialogChoiceBubbles[2].transform as RectTransform;
            var copy = UnityEngine.Object.Instantiate(last, original.parent, false);
            copy.gameObject.SetActive(false);
            copy.index = 4;
            if (copy.transform is RectTransform extra)
            {
                var step = previous == null ? new Vector2(0, -Mathf.Abs(original.rect.height)) :
                    original.anchoredPosition - previous.anchoredPosition;
                if (step.sqrMagnitude < 1f) step = new Vector2(0, -Mathf.Abs(original.rect.height));
                extra.anchoredPosition = original.anchoredPosition + step;
                extra.SetAsLastSibling();
            }
            ___dialogChoiceBubbles.Add(copy);
            owner = ___dialogChoiceBubbles;
            added = copy;
        }
    }
}
