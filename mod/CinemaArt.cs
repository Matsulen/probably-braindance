using System;
using System.Collections.Generic;
using UnityEngine;

namespace BraindanceExpansion
{
    internal static class CinemaArt
    {
        private const string Case = "bd-cinema-case", Deluxe = "bd-cinema-case-complete";
        private const string Original = "bd-cinema-pulse";
        // Cartridge shadows, midtone, highlight, two trim pixels, then the three waveform shades.
        // Outlines, screw heads, contacts and alpha are shared with the supplied Pulse cartridge.
        private static readonly int[] Source = { 0x5e2b45,0x743d70,0x986192,0xa44e76,0xd76789,0x45918b,0x67aaa5,0x87d7c5 };
        private static readonly Dictionary<string,int[]> Palettes = new Dictionary<string,int[]>
        {
            ["amber"] = new[] { 0x603925,0x955732,0xc68449,0xbc723e,0xe5ac64,0x407786,0x60a4b8,0x96e1dd },
            ["ice"]   = new[] { 0x2e365b,0x405780,0x648db5,0x5279a8,0x8abbd2,0x8d5476,0xcb7193,0xf5abc0 },
            ["mint"]  = new[] { 0x224447,0x336660,0x559984,0x458477,0x75b998,0xa56f3e,0xdbac5d,0xf5d78a },
            ["ember"] = new[] { 0x582936,0x883945,0xb65a50,0xa84945,0xd67558,0xa88461,0xdeb679,0xffe6ad }
        };
        private static readonly Dictionary<string,Sprite> Created = new Dictionary<string,Sprite>();
        private static LoadedMod? owner;

        internal static void Load(LoadedMod mod, ModLog? log)
        {
            Release();
            owner = mod;
            try
            {
                var pulse = mod.Sprites[Original];
                var source = pulse.texture;
                if (source.width != 32 || source.height != 16 || !source.isReadable)
                    throw new InvalidOperationException("Expected a readable 32x16 Pulse sprite.");
                var pixels = source.GetPixels32();
                AddLegacy(Original, pixels);
                foreach (var variant in Palettes)
                {
                    var key = "bd-cinema-" + variant.Key;
                    var colors = (Color32[])pixels.Clone();
                    for (int i = 0; i < colors.Length; i++)
                    {
                        var c = colors[i];
                        int index = Array.IndexOf(Source, c.r << 16 | c.g << 8 | c.b);
                        if (index < 0 || c.a == 0) continue;
                        int rgb = variant.Value[index];
                        colors[i] = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, c.a);
                    }
                    Add(key, colors, 32, 16);
                    AddLegacy(key, colors);
                }
                // Title-specific assets use stable release IDs. Old 1x2 and 1x1 discs
                // keep their original hit masks and get the matching orientation.
                foreach (var film in CinemaRelease.Catalog)
                {
                    var key = film.Sprite;
                    if (Valid(key, 32, 16) && mod.Sprites[key].texture.isReadable)
                        AddLegacy(key, mod.Sprites[key].texture.GetPixels32());
                }

                log?.Log("Cinema releases ready, legacy sprites: " + Created.Count);

                void AddLegacy(string key, Color32[] colors)
                {
                    Add(key + "-vertical", SpriteKeys.LegacyCinemaPixels(colors, true), 16, 32);
                    Add(key + "-square", SpriteKeys.LegacyCinemaPixels(colors, false), 16, 16);
                }

                void Add(string key, Color32[] colors, int w, int h)
                {
                    var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, !source.isDataSRGB)
                    {
                        name = key, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
                    };
                    try
                    {
                        tex.SetPixels32(colors);
                        tex.Apply(false, false); // Inventory hit testing needs readable alpha.
                        var sprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(.5f, .5f), pulse.pixelsPerUnit);
                        sprite.name = key;
                        Created.Add(key, sprite);
                        mod.Sprites[key] = sprite;
                    }
                    catch { UnityEngine.Object.Destroy(tex); throw; }
                }
            }
            catch (Exception error) { log?.Warning("Cinema palette fallback: " + error.Message); }
        }

        private static bool Valid(string key, int width, int height) =>
            owner != null && owner.Sprites.TryGetValue(key, out var sprite) && sprite != null &&
            sprite.texture.width == width && sprite.texture.height == height;

        internal static string CaseSprite(bool complete) =>
            complete && Valid(Deluxe, 48, 48) ? Deluxe : Valid(Case, 48, 48) ? Case : "bd-storage-case";

        internal static string FilmSprite(CinemaRelease film, bool vertical = false, bool square = false)
        {
            var suffix = vertical ? "-vertical" : square ? "-square" : "";
            var key = film.Sprite + suffix;
            return Valid(key, vertical || square ? 16 : 32, vertical ? 32 : 16)
                ? key : Resolve("bd-cinema-" + film.Palette + suffix);
        }

        internal static string Resolve(string key)
        {
            if (!key.StartsWith("bd-cinema-", StringComparison.Ordinal) || Created.ContainsKey(key)) return key;
            if (key.EndsWith("-vertical", StringComparison.Ordinal))
                return Created.ContainsKey(Original + "-vertical") ? Original + "-vertical" : "chip-b-theme-life";
            if (key.EndsWith("-square", StringComparison.Ordinal))
                return Created.ContainsKey(Original + "-square") ? Original + "-square" : "legacy-finished-placeholder";
            return Original;
        }

        internal static void Release()
        {
            foreach (var pair in Created)
            {
                if (owner != null && owner.Sprites.TryGetValue(pair.Key, out var sprite) && ReferenceEquals(sprite, pair.Value))
                    owner.Sprites.Remove(pair.Key);
                if (pair.Value == null) continue;
                UnityEngine.Object.Destroy(pair.Value.texture);
                UnityEngine.Object.Destroy(pair.Value);
            }
            Created.Clear();
            owner = null;
        }
    }
}
