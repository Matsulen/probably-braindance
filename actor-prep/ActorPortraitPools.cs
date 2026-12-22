using System;
using System.Collections.Generic;
using UnityEngine;

namespace BraindanceExpansion
{
    internal static class ActorPortraitPools
    {
        private static readonly Pool Upper = new Pool(ActorTier.Upper);
        private static readonly Pool Dark = new Pool(ActorTier.Dark);
        private static readonly Pool Retired = new Pool(ActorTier.Dark, isRetired: true);
        private static bool enabled;
        private static ModLog? log;

        internal static void Enable(ModLog? modLog)
        {
            enabled = true;
            log = modLog;
            ModHook.OnModAssetsLoaded += ReadAssets;
        }

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnModAssetsLoaded -= ReadAssets;
            Upper.Clear();
            Dark.Clear();
            Upper.LastConfirmed = Dark.LastConfirmed = ActorPortrait.LegacyVariant;
            Retired.Clear();
            log = null;
        }

        private static Pool ForTier(ActorTier tier) => tier == ActorTier.Dark ? Dark : Upper;

        private static void ReadAssets(LoadedMod mod)
        {
            if (!enabled || mod.Manifest.ID != ExpansionMod.Id) return;
            Upper.ReadAssets(mod);
            Dark.ReadAssets(mod);
            Retired.ReadAssets(mod);
        }

        private static int Variant(ActorContract? contract)
        {
            if (contract == null) return ActorPortrait.LegacyVariant;
            if (contract.Tier == ActorTier.Dark && contract.PortraitVariant == ActorPortrait.LegacyVariant)
                return (int)((uint)contract.Id.GetHashCode() % 5);
            return ActorPortrait.ForDisplay(contract.Tier, contract.PortraitVariant, contract.Id);
        }

        internal static int RollForBooking(ActorTier tier, Guid orderId, ActorContract? previous)
        {
            if (!enabled) return ActorPortrait.LegacyVariant;
            var pool = ForTier(tier);
            // A fresh order, even after loading the same morning, has its own random stream.
            return ActorPortrait.PickForBooking(tier, pool.Available, new System.Random(orderId.GetHashCode()).Next,
                Variant(previous), pool.LastConfirmed);
        }

        internal static void Remember(ActorContract order) => ForTier(order.Tier).LastConfirmed = Variant(order);

        internal static string ForContract(ActorContract? contract, ActorTier tier)
        {
            if (enabled && contract != null && contract.Tier == tier)
            {
                int variant = Variant(contract);
                if (ForTier(tier).TryRegister(variant)) return ActorPortrait.ForTier(tier, variant);
            }
            return ActorPortrait.ForTier(tier);
        }

        internal static string ForGuest(ActorTier tier, Func<int, int> roll)
        {
            if (!enabled) return ActorPortrait.ForTier(tier);
            var pool = ForTier(tier);
            var ready = new List<int>();
            for (int i = 0; i < ActorPortrait.VariantCount(tier); i++)
                if (ActorPortrait.IsBookable(tier, i) && pool.TryRegister(i)) ready.Add(i);
            return ready.Count > 0 ? ActorPortrait.ForTier(tier, ready[roll(ready.Count)]) : ActorPortrait.ForTier(tier);
        }

        internal static string ForRetiredEditor() =>
            enabled && Retired.TryRegister(ActorPortrait.RetiredEditorVariant) ? Pool.RetiredAlias
                : "maleScav3";

        private sealed class Pool
        {
            private const int Width = 288;
            private const int Height = 211;
            private readonly ActorTier tier;
            private readonly Texture2D?[] textures;
            private readonly Sprite?[] sprites;
            private Dictionary<string, Sprite>? owner;
            private bool warned;

            internal const string RetiredAlias = "braindance_expansion.actor.retired";
            private readonly bool isRetired;
            internal Pool(ActorTier tier, bool isRetired = false) { this.tier = tier; this.isRetired = isRetired; textures = new Texture2D?[ActorPortrait.VariantCount(tier)]; sprites = new Sprite?[textures.Length]; }
            private string Alias(int i) => isRetired ? RetiredAlias : ActorPortrait.ForTier(tier, i);

            internal void ReadAssets(LoadedMod mod)
            {
                Clear();
                int found = 0, expected = 0;
                for (int i = 0; i < textures.Length; i++)
                {
                    if (isRetired ? i != ActorPortrait.RetiredEditorVariant : !ActorPortrait.IsBookable(tier, i)) continue;
                    expected++;
                    string key = isRetired ? "bd-retired-editor" : ActorPortrait.AssetKey(tier, i);
                    if (mod.Textures.TryGetValue(key, out var candidate) &&
                        candidate != null && candidate.width == Width && candidate.height == Height)
                    {
                        textures[i] = candidate;
                        found++;
                    }
                }
                if (found != expected)
                    Warn($"loaded {found}/{expected} portraits at 288x211; unavailable portraits skipped");
            }

            // Retained across a same-process reload of a pre-booking save, separate for each route.
            internal int LastConfirmed = ActorPortrait.LegacyVariant;
            internal bool Available(int i) => textures[i] != null;

            internal bool TryRegister(int index)
            {
                if (index < 0 || index >= textures.Length || textures[index] == null) return false;
                try
                {
                    var registry = SpriteDict.Instance?.spriteDictionary;
                    string nativeKey = ActorPortrait.ForTier(tier);
                    if (registry == null || !registry.TryGetValue(nativeKey, out var original) || original == null)
                    {
                        Warn("native sprite unavailable: " + nativeKey);
                        return false;
                    }

                    if (!ReferenceEquals(owner, registry)) Detach();
                    string alias = Alias(index);
                    if (registry.TryGetValue(alias, out var other))
                    {
                        if (sprites[index] != null && ReferenceEquals(other, sprites[index]))
                        { owner = registry; return true; }
                        Warn("a namespaced sprite key is occupied; the original entry was not changed");
                        return false;
                    }
                    if (sprites[index] == null)
                    {
                        var texture = textures[index]!;
                        var rect = original.rect;
                        if (rect.width != Width || rect.height != Height || original.pixelsPerUnit <= 0)
                        {
                            Warn($"unexpected native sprite size for {nativeKey}: {rect.width}x{rect.height}");
                            return false;
                        }
                        var pivot = new Vector2(original.pivot.x / rect.width, original.pivot.y / rect.height);
                        texture.filterMode = FilterMode.Point;
                        texture.wrapMode = TextureWrapMode.Clamp;
                        sprites[index] = Sprite.Create(texture, new Rect(0, 0, Width, Height),
                            pivot, original.pixelsPerUnit, 0, SpriteMeshType.FullRect);
                        if (sprites[index] == null) return false;
                        sprites[index]!.name = alias;
                    }
                    registry.Add(alias, sprites[index]!);
                    owner = registry;
                    return true;
                }
                catch (Exception error)
                {
                    Warn(error.GetType().Name);
                    return false;
                }
            }

            private void Warn(string reason)
            {
                if (warned) return;
                warned = true;
                log?.Warning("Actor portrait fallback (" + tier + "): " + reason + ".");
            }

            private void Detach()
            {
                if (owner == null) return;
                for (int i = 0; i < sprites.Length; i++)
                {
                    string alias = Alias(i);
                    if (owner.TryGetValue(alias, out var found) && ReferenceEquals(found, sprites[i]))
                        owner.Remove(alias);
                }
                owner = null;
            }

            internal void Clear()
            {
                Detach();
                for (int i = 0; i < sprites.Length; i++)
                {
                    if (sprites[i] != null) UnityEngine.Object.Destroy(sprites[i]);
                    sprites[i] = null;
                    textures[i] = null;
                }
                warned = false;
            }
        }
    }
}
