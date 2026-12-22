using System;
using UnityEngine;

namespace BraindanceExpansion
{
    internal static class NeonLampArt
    {
        private static Sprite? composed;
        private static Texture2D? composedTexture;
        internal static Sprite? Cached => composed;

        internal static bool TryPrepare(Sprite nativeLamp, Texture2D mask)
        {
            if (composed != null) return true;
            if (nativeLamp == null || mask == null || mask.width != BlackLampRules.Width ||
                mask.height != BlackLampRules.Height) return false;
            var rect = nativeLamp.textureRect;
            if (nativeLamp.rect.width != BlackLampRules.Width || nativeLamp.rect.height != BlackLampRules.Height ||
                rect.width != BlackLampRules.Width || rect.height != BlackLampRules.Height ||
                nativeLamp.packed && nativeLamp.packingRotation != SpritePackingRotation.None)
                return false;

            Color32[] light = mask.isReadable ? mask.GetPixels32() :
                ReadAtlasCrop(mask, new Rect(0, 0, mask.width, mask.height));
            var alphas = new byte[light.Length];
            for (int i = 0; i < light.Length; i++) alphas[i] = light[i].a;
            if (!BlackLampRules.IsValidMask(alphas)) return false;

            var atlas = nativeLamp.texture;
            // A native sprite may live in a non-readable atlas. Crop only its 32x48 rectangle once.
            Color32[] pixels = atlas.isReadable ? ReadRect(atlas, rect) : ReadAtlasCrop(atlas, rect);
            if (pixels.Length != light.Length) return false;
            for (int i = 0; i < pixels.Length; i++)
                if (alphas[i] != 0) pixels[i] = light[i]; // Replacement, not alpha-over.

            Texture2D? output = null;
            try
            {
                output = new Texture2D(BlackLampRules.Width, BlackLampRules.Height, TextureFormat.RGBA32, false, !atlas.isDataSRGB)
                {
                    name = "Braindance black lamp neon texture", filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp
                };
                output.SetPixels32(pixels);
                // Native item images perform alpha hit-testing through GetPixelBilinear.
                output.Apply(false, false);
                var pivot = new Vector2(nativeLamp.pivot.x / nativeLamp.rect.width,
                    nativeLamp.pivot.y / nativeLamp.rect.height);
                composed = Sprite.Create(output, new Rect(0, 0, BlackLampRules.Width, BlackLampRules.Height),
                    pivot, nativeLamp.pixelsPerUnit, 0, SpriteMeshType.FullRect, nativeLamp.border);
                if (composed == null) return false;
                composed.name = "Braindance black lamp neon";
                composedTexture = output;
                output = null;
                return true;
            }
            finally
            {
                if (output != null) UnityEngine.Object.Destroy(output);
            }
        }

        private static Color32[] ReadRect(Texture2D atlas, Rect rect)
        {
            Color32[] source = atlas.GetPixels32();
            int width = (int)rect.width, height = (int)rect.height;
            var crop = new Color32[width * height];
            for (int y = 0; y < height; y++)
                Array.Copy(source, ((int)rect.y + y) * atlas.width + (int)rect.x, crop, y * width, width);
            return crop;
        }

        private static Color32[] ReadAtlasCrop(Texture2D atlas, Rect rect)
        {
            var oldTarget = RenderTexture.active;
            bool oldSrgbWrite = GL.sRGBWrite;
            var srgb = atlas.isDataSRGB;
            var cropped = RenderTexture.GetTemporary(BlackLampRules.Width, BlackLampRules.Height, 0,
                RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            Texture2D? readable = null;
            try
            {
                GL.sRGBWrite = srgb && QualitySettings.activeColorSpace == ColorSpace.Linear;
                var scale = new Vector2(rect.width / atlas.width, rect.height / atlas.height);
                var offset = new Vector2(rect.x / atlas.width, rect.y / atlas.height);
                Graphics.Blit(atlas, cropped, scale, offset);
                RenderTexture.active = cropped;
                readable = new Texture2D(BlackLampRules.Width, BlackLampRules.Height, TextureFormat.RGBA32,
                    false, !srgb);
                readable.ReadPixels(new Rect(0, 0, BlackLampRules.Width, BlackLampRules.Height), 0, 0, false);
                return readable.GetPixels32();
            }
            finally
            {
                GL.sRGBWrite = oldSrgbWrite;
                RenderTexture.active = oldTarget;
                RenderTexture.ReleaseTemporary(cropped);
                if (readable != null) UnityEngine.Object.Destroy(readable);
            }
        }

        internal static void Release()
        {
            if (composed != null) UnityEngine.Object.Destroy(composed);
            if (composedTexture != null) UnityEngine.Object.Destroy(composedTexture);
            composed = null;
            composedTexture = null;
        }
    }
}
