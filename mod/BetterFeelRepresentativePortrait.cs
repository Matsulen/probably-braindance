using System;
using System.Collections.Generic;
using UnityEngine;

namespace BraindanceExpansion
{
    // Register at most one uniquely named portrait in the same public dictionary vanilla uses.
    // Do not replace maleScav3: the ad representative and other clients keep that original key.
    internal static class BetterFeelRepresentativePortrait
    {
        internal const string AssetKey = "bd-betterfeel-representative-e";
        internal const string SpriteAlias = "braindance_expansion.betterfeel.rep.portrait";
        internal const string NativeFallback = "maleScav3";
        private const int Width = 288;
        private const int Height = 211;
        private static bool enabled;
        private static bool warned;
        private static ModLog? log;
        private static Texture2D? texture;
        private static Sprite? created;
        private static Dictionary<string, Sprite>? owner;

        internal static void Enable(ModLog? modLog)
        {
            enabled = true;
            warned = false;
            log = modLog;
        }

        internal static void ReadAssets(LoadedMod mod)
        {
            if (!enabled || mod.Manifest.ID != ExpansionMod.Id) return;
            if (mod.Textures.TryGetValue(AssetKey, out var found) && found != null &&
                found.width == Width && found.height == Height)
            {
                if (!ReferenceEquals(texture, found))
                {
                    RemoveFromRegistry();
                    if (created != null) UnityEngine.Object.Destroy(created);
                    created = null;
                    texture = found;
                }
            }
            else Warn("the approved 288x211 RGBA texture is missing");
        }

        internal static string KeyForIntro()
        {
            if (!enabled || texture == null) return NativeFallback;
            try
            {
                var registry = SpriteDict.Instance?.spriteDictionary;
                if (registry == null || !registry.TryGetValue(NativeFallback, out var vanilla) || vanilla == null)
                    return NativeFallback; // Scene not initialized; retry on the next invocation.
                if (!ReferenceEquals(owner, registry)) RemoveFromRegistry();
                if (registry.TryGetValue(SpriteAlias, out var existing))
                {
                    if (created != null && ReferenceEquals(existing, created))
                    { owner = registry; return SpriteAlias; }
                    Warn("the portrait key is already occupied; it was not replaced");
                    return NativeFallback;
                }

                if (created == null)
                {
                    var bounds = vanilla.rect;
                    if (bounds.width <= 0 || bounds.height <= 0 || vanilla.pixelsPerUnit <= 0f) return NativeFallback;
                    var pivot = new Vector2(vanilla.pivot.x / bounds.width, vanilla.pivot.y / bounds.height);
                    texture.filterMode = FilterMode.Point;
                    texture.wrapMode = TextureWrapMode.Clamp;
                    created = Sprite.Create(texture, new Rect(0, 0, Width, Height), pivot, vanilla.pixelsPerUnit,
                        0, SpriteMeshType.FullRect);
                    if (created == null) return NativeFallback;
                    created.name = SpriteAlias;
                }
                registry.Add(SpriteAlias, created);
                owner = registry;
                return SpriteAlias;
            }
            catch (Exception error)
            {
                Warn(error.GetType().Name);
                return NativeFallback;
            }
        }

        private static void Warn(string reason)
        {
            if (warned) return;
            warned = true;
            log?.Warning("BetterFeel intro portrait fallback: " + reason + ".");
        }

        private static void RemoveFromRegistry()
        {
            if (owner != null && owner.TryGetValue(SpriteAlias, out var existing) && ReferenceEquals(existing, created))
                owner.Remove(SpriteAlias);
            owner = null;
        }

        internal static void Disable()
        {
            enabled = false;
            RemoveFromRegistry();
            if (created != null) UnityEngine.Object.Destroy(created);
            created = null;
            texture = null;
            log = null;
        }
    }
}
