using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BraindanceExpansion
{
    internal static partial class BraindanceBuyers
    {
        // The native mark refresh covers validation, rotation and both drag visibility changes.
        // Keep our own children beside the marks, pins and any other mod's overlays.
        [HarmonyPatch(typeof(GameItemElement), "UpdateMarkOverlay")]
        private static class BuyerHearts
        {
            private static StoreClient? owner;
            private static Sprite? full, partial;
            private static readonly Dictionary<GameItemElement, (TreeNodeRender Real, TreeNodeRender Ghost)> Nodes =
                new Dictionary<GameItemElement, (TreeNodeRender, TreeNodeRender)>();

            private static bool IsCurrent(StoreClient client) => PlayerStore.HasInstance &&
                ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client);

            internal static void Show(StoreClient client)
            {
                if (!enabled || !IsCurrent(client) || ReferenceEquals(owner, client)) return;
                Clear();
                owner = client;
                var ui = CustomUIManager.Instance;
                full = ui?.GetModSprite(ExpansionMod.Id, "bd-buyer-heart-full", true);
                partial = ui?.GetModSprite(ExpansionMod.Id, "bd-buyer-heart-partial", true);
                var shop = EmporiumEntry.Instance;
                if (shop == null) return;
                foreach (var held in shop.GetAllOwnedItems(false, true))
                    if (held is GameItemElement item && IsTape(item) && !item.IsDestroyed())
                        Refresh(item, item.background.image.enabled, item.fakeBackground.image.enabled);
            }

            internal static void Clear(StoreClient? client = null)
            {
                if (client != null && !ReferenceEquals(owner, client)) return;
                owner = null;
                full = partial = null;
                foreach (var pair in Nodes.Values)
                {
                    Remove(pair.Real);
                    Remove(pair.Ghost);
                }
                Nodes.Clear();
            }

            private static void Remove(TreeNodeRender node)
            {
                if (node == null) return;
                node.image.enabled = false;
                Object.Destroy(node.gameObject);
            }

            private static void Postfix(GameItemElement __instance, bool ___markHiddenWithBackground,
                bool ___fakePinOverlayVisible)
            {
                if (owner == null || !IsTape(__instance)) return;
                if (!IsCurrent(owner)) { Clear(); return; }
                Refresh(__instance, !___markHiddenWithBackground, ___fakePinOverlayVisible);
            }

            private static void Refresh(GameItemElement item, bool real, bool ghost)
            {
                var match = !item.isDebugMenu && GeneralHelper.IsItemOwned(item) &&
                    Requests.TryGetValue(owner!, out var request)
                    ? BuyerRequest.Match(ExpansionMod.ReadTape(item), request.Black, request.Classification,
                        request.Theme, request.Extra, ContrabandHelper.IsContraband(item))
                    : BuyerMatch.None;
                var sprite = match == BuyerMatch.Full ? full : match == BuyerMatch.Partial ? partial : null;
                if (!Nodes.TryGetValue(item, out var pair))
                {
                    if (sprite == null) return;
                    pair = (Create(item.middle), Create(item.fakeMiddle));
                    Nodes.Add(item, pair);
                }
                Place(pair.Real, sprite, real, item.modifiedShape);
                Place(pair.Ghost, sprite, ghost, item.modifiedShape);
            }

            private static TreeNodeRender Create(TreeNodeRender parent)
            {
                var node = TreeNodeRender.Instantiate().SetParent(parent);
                node.gameObject.name = "BraindanceExpansion.BuyerHeart";
                node.image.raycastTarget = false;
                var rect = node.rectTransform;
                rect.anchorMin = rect.anchorMax = Vector2.up;
                rect.pivot = Vector2.one;
                return node;
            }

            // The native middle node keeps its unrotated width. Only the occupied grid turns.
            private static Vector2 TopRight(GridShape shape, int gridSize, int px) =>
                new Vector2(shape.globalWidth * gridSize - px, -px);

            private static void Place(TreeNodeRender node, Sprite? sprite, bool visible, GridShape shape)
            {
                node.image.enabled = visible && sprite != null;
                if (!node.image.enabled) return;
                int gridSize = UISettings.current.gridSize;
                int px = Mathf.Max(1, gridSize / 16);
                node.image.sprite = sprite;
                node.rectTransform.sizeDelta = new Vector2(11 * px, 11 * px);
                node.rectTransform.anchoredPosition = TopRight(shape, gridSize, px);
            }

            // Drag rotation updates tempShape and recenters the ghost without refreshing marks.
            [HarmonyPatch(typeof(GameItemElement), nameof(GameItemElement.SetCenteredPosition))]
            private static class DraggedHeart
            {
                private static void Postfix(GameItemElement __instance)
                {
                    if (owner == null || !Nodes.TryGetValue(__instance, out var pair) || !pair.Ghost.image.enabled) return;
                    int gridSize = UISettings.current.gridSize;
                    var corner = TopRight(__instance.tempShape, gridSize, Mathf.Max(1, gridSize / 16));
                    var rect = pair.Ghost.rectTransform;
                    if (rect.anchoredPosition != corner) rect.anchoredPosition = corner;
                }
            }
        }
    }
}
