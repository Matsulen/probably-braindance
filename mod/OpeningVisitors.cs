using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    // ClientGenCheck runs before the very-late, future and opening visitors are added.
    internal static class OpeningVisitors
    {
        internal static void Check()
        {
            if (!PlayerStore.HasInstance) return;
            var store = PlayerStore.Instance;
            var queue = store.storeClientManager?.GetClientStack();
            if (queue == null || store.storeState != PlayerStore.StoreState.OPEN) return;
            var current = store.isClientArrived ? store.currentClientInstance?.GetClientBlueprint() : null;
            Resolve(queue, current, PickPortrait);
        }

        // Only anonymous, single-invitation roles. Returns and complaints can share an ID
        // across distinct contracts. Booked actors and deliveries keep their saved faces.
        private static bool SingleVisit(StoreClient? client) => client != null &&
            client.sourceModId == ExpansionMod.Id && (client.identifier == BraindanceBuyers.OrdinaryId ||
            client.identifier == ShowcaseRanking.HobbyistId || client.identifier == ShowcaseRanking.UpperId ||
            client.identifier == BraindanceBuyers.BlackId || client.identifier == BraindanceBuyers.DealerId ||
            client.identifier == VisitingBlackBuyers.HedonistId || client.identifier == VisitingBlackBuyers.TouristId ||
            BuybackRules.IsSignGuest(client.identifier) ||
            client.identifier == BlackLampRules.SupplierId);

        private static string Invitation(StoreClient client) => BuybackRules.IsSignGuest(client.identifier)
            ? BuybackRules.SignId : client.identifier;

        internal static void Resolve(List<StoreClient> queue, StoreClient? current, Func<string, string> pick)
        {
            if (queue.Count == 0 || (queue.Count == 1 && current == null)) return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (current != null && SingleVisit(current)) seen.Add(Invitation(current));
            for (int i = 0; i < queue.Count; i++)
            {
                var client = queue[i];
                if (SingleVisit(client) && !seen.Add(Invitation(client))) queue.RemoveAt(i--);
            }

            // Display-case clients can be built together before any is queued. Only re-pick
            // a colliding mod portrait now that native ClientSpriteVariety sees the full queue.
            foreach (var client in queue)
            {
                if (!SingleVisit(client) || string.IsNullOrEmpty(client.spriteName) ||
                    !InUse(queue, current, client, client.spriteName)) continue;
                var face = pick(client.identifier);
                if (!string.IsNullOrEmpty(face) && face != "default" && !InUse(queue, current, client, face))
                    client.spriteName = face;
            }
        }

        private static bool InUse(List<StoreClient> queue, StoreClient? current, StoreClient client, string face)
        {
            if (current?.spriteName == face) return true;
            foreach (var other in queue)
                if (!ReferenceEquals(other, client) && other?.spriteName == face) return true;
            return false;
        }

        private static string PickPortrait(string id) => id switch
        {
            BraindanceBuyers.BlackId => SpriteDict.GetRandomBMMaleSpriteName(),
            BlackLampRules.SupplierId => SpriteDict.GetRandomBMMaleSpriteName(),
            BraindanceBuyers.DealerId => SpriteDict.GetRandomShadySpriteName(),
            VisitingBlackBuyers.HedonistId => SpriteDict.GetRandomUpperSpriteName(),
            ShowcaseRanking.UpperId => SpriteDict.GetRandomUpperSpriteName(),
            _ => SpriteDict.GetRandomLowerLevelSpriteName()
        };
    }
}
