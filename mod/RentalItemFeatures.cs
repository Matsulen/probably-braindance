using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace BraindanceExpansion
{
    internal static class RentalItemFeatures
    {
        private const int MaxFeatures = 512;
        internal const int MaxSnapshotLength = 512 * 1024;

        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            ContractResolver = new NativeFeatureContract(),
            TypeNameHandling = TypeNameHandling.None,
            MaxDepth = 12
        };

        private sealed class NativeFeatureContract : DefaultContractResolver
        {
            protected override IList<JsonProperty> CreateProperties(Type type, MemberSerialization serialization)
            {
                if (type != typeof(ItemFeature) && type != typeof(ItemCondition))
                    return base.CreateProperties(type, serialization);
                // Exactly the vanilla persisted data, without Unity object references, methods, or
                // delegate reactivation. The resolver caches these members after the first disc.
                const BindingFlags fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                return (type == typeof(ItemFeature) ? typeof(ItemFeature).GetMembers(fields) : typeof(ItemCondition).GetMembers(fields))
                    .Where(m => (m is FieldInfo || m is PropertyInfo) &&
                        m.CustomAttributes.Any(a => a.AttributeType.Name == "ES3Serializable"))
                    .Select(m =>
                    {
                        var property = base.CreateProperty(m, MemberSerialization.OptIn);
                        property.Readable = property.Writable = true;
                        property.Ignored = false;
                        return property;
                    }).ToList();
            }
        }

        private static bool Persistent(ItemFeature feature) =>
            (feature.featureType == ItemFeature.FeatureType.Normale || feature.featureType == ItemFeature.FeatureType.Special) &&
            feature.category != RentalNativeLabel.Category && feature.category != "restritedMarkUp";

        internal static string Capture(GameItem disc)
        {
            var features = disc.itemFeatures.Where(f => f != null && Persistent(f)).ToList();
            if (features.Count == 0) return "";
            if (features.Count > MaxFeatures) throw new InvalidOperationException("Too many persistent disc features.");
            var snapshot = JsonConvert.SerializeObject(features, Settings);
            if (snapshot.Length > MaxSnapshotLength) throw new InvalidOperationException("Disc feature state exceeds the snapshot bound.");
            return snapshot;
        }

        internal static void Restore(GameItem disc, string snapshot, int originalItemId)
        {
            if (snapshot.Length == 0) return; // Pre-change lease or a disc without native features.
            if (snapshot.Length > MaxSnapshotLength) throw new FormatException("Disc feature state exceeds the snapshot bound.");
            var features = JsonConvert.DeserializeObject<List<ItemFeature>>(snapshot, Settings);
            if (features == null || features.Count > MaxFeatures || features.Any(f => f == null || !Persistent(f) ||
                f.parentItemUniqueId != originalItemId))
                throw new FormatException("Invalid disc feature state.");

            // Native LoadGame binds its separately saved ItemFeatures by item ID and inserts them
            // without AddItemFeature: loading must not replay a scanner or condition's action.
            foreach (var f in features)
            {
                var existing = disc.itemFeatures.FindIndex(x => x != null && x.category == f.category && x.identifier == f.identifier);
                if (existing >= 0) disc.itemFeatures[existing] = f;
                else disc.itemFeatures.Add(f);
            }
        }

        internal static string CaptureNativeItem(PlayerStore store, GameItem disc)
        {
            // EncodeItem appends features to the game's global save buffer. Isolate that side
            // effect: this one-item snapshot is not the native player/inventory save.
            var scratch = store.savedItemFeatureList;
            int originalCount = scratch?.Count ?? 0;
            try
            {
                if (scratch == null) store.savedItemFeatureList = new List<ItemFeature>();
                return store.EncodeItem(disc) ?? "";
            }
            finally
            {
                if (scratch == null) store.savedItemFeatureList = null!;
                else if (ReferenceEquals(scratch, store.savedItemFeatureList) && scratch.Count > originalCount)
                    scratch.RemoveRange(originalCount, scratch.Count - originalCount);
            }
        }
    }
}
