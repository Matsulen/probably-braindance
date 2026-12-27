using System;
using System.Collections.Generic;
using UnityEngine;

namespace BraindanceExpansion
{
    internal static class ShellArt
    {
        internal const string Tag = "braindance_expansion.shell_appearance_v1";
        private static LoadedMod? loaded;
        private static readonly Dictionary<string,Sprite> generated = new Dictionary<string,Sprite>();
        private static readonly Dictionary<string,Color32[]> sourcePixels = new Dictionary<string,Color32[]>();
        private static Sprite? transientPreview;
        private static string? transientKey;
        internal static void Load(LoadedMod mod) { Release(); loaded = mod; }
        internal static ShellAppearance Read(GameItem? item) =>
            item != null && ShellAppearance.TryRead(item.ReadTagString(Tag),out var a) ? a : default;
        internal static bool Supports(Tape? tape) => tape?.Role == TapeRole.Finished && tape.Content.Release == null;
        internal static void Apply(GameItem item, ShellAppearance value)
        {
            if (!Supports(ExpansionMod.ReadTape(item))) return;
            item.ModifyTag(Tag, t => { t.SetString(value.Encode()); t.SetEnabled(!value.Empty); }, skipValidate: false);
            ExpansionMod.RefreshTapeSprite(item, ExpansionMod.ReadTape(item)!);
        }
        private static string Key(ShellAppearance a,bool vertical,bool square,string fallback,string nativeHorizontal)=>
            "bd-shell-gen-" + a.Encode().Replace('/','_') + "-"+nativeHorizontal+"-"+fallback + (vertical ? "-vertical" : square ? "-square" : "");
        internal static bool IsGenerated(string? sprite)=>sprite?.StartsWith("bd-shell-gen-",StringComparison.Ordinal)==true;
        internal static Sprite? Preview(ShellAppearance a,bool vertical,bool square,string fallback,string nativeHorizontal)
        {
            if(loaded==null)return null;
            if(a.Empty||!ShellCatalog.Known(a)){ReleasePreview();return loaded.Sprites.TryGetValue(fallback,out var original)?original:null;}
            string key=Key(a,vertical,square,fallback,nativeHorizontal);
            if(generated.TryGetValue(key,out var existing)){ReleasePreview();return existing;}
            if(transientKey==key&&transientPreview!=null)return transientPreview;
            ReleasePreview();
            transientPreview=CreateSprite(a,vertical,square,fallback,nativeHorizontal,key);transientKey=key;
            return transientPreview??(loaded.Sprites.TryGetValue(fallback,out var baseSprite)?baseSprite:null);
        }
        // Owned exclusively by the visible grid, never by the inventory sprite cache.
        internal static Sprite? CreateThumbnail(ShellAppearance look, bool vertical, bool square, string fallback, string native)
        {
            if (look.Empty || !ShellCatalog.Known(look)) return null;
            return CreateSprite(look, vertical, square, fallback, native, "bd-shell-favorite-preview");
        }
        internal static void ReleaseTemporary(Sprite? sprite)
        {
            if (sprite == null) return;
            UnityEngine.Object.Destroy(sprite.texture);
            UnityEngine.Object.Destroy(sprite);
        }
        internal static void ReleasePreview()
        {
            ReleaseTemporary(transientPreview);
            transientPreview=null;transientKey=null;
        }
        internal static string Resolve(ShellAppearance a,bool vertical,bool square,string fallback,string nativeHorizontal)
        {
            if (a.Empty || !ShellCatalog.Known(a) || loaded == null) return fallback;
            string key=Key(a,vertical,square,fallback,nativeHorizontal);
            if(generated.ContainsKey(key))return key;
            var sprite=CreateSprite(a,vertical,square,fallback,nativeHorizontal,key);
            if(sprite==null)return fallback;
            generated.Add(key,sprite);loaded.Sprites[key]=sprite;
            return key;
        }
        private static Sprite? CreateSprite(ShellAppearance a,bool vertical,bool square,string fallback,string nativeHorizontal,string key)
        {
            Texture2D? tex = null;
            try
            {
                // Mod loader sprites use the game inventory pixel scale, not one unit per grid cell.
                // Inherit the exact scale and pivot from the corresponding ordinary item sprite.
                if(loaded==null||!loaded.Sprites.TryGetValue(fallback,out var reference)||reference==null||
                    reference.pixelsPerUnit<=0f||reference.rect.width<=0f||reference.rect.height<=0f)return null;
                var pixels = Draw(a,nativeHorizontal);
                if (vertical || square) pixels = SpriteKeys.LegacyCinemaPixels(pixels,vertical);
                int w=vertical || square ? 16 : 32, h=vertical ? 32 : 16;
                tex = new Texture2D(w,h,TextureFormat.RGBA32,false,!reference.texture.isDataSRGB) { name=key, filterMode=FilterMode.Point, wrapMode=TextureWrapMode.Clamp };
                tex.SetPixels32(pixels); tex.Apply(false,false);
                var pivot=new Vector2(reference.pivot.x/reference.rect.width,reference.pivot.y/reference.rect.height);
                var sprite = Sprite.Create(tex,new Rect(0,0,w,h),pivot,reference.pixelsPerUnit * w / reference.rect.width,0,SpriteMeshType.FullRect);
                sprite.name=key;
                return sprite;
            }
            catch { if(tex != null) UnityEngine.Object.Destroy(tex); return null; }
        }
        private static Color32 Rgb(int rgb) => new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
        private static Color32[] ReadPixels(string key,int width,int height)
        {
            if(sourcePixels.TryGetValue(key,out var cached))return cached;
            if (!loaded!.Sprites.TryGetValue(key,out var sprite) || sprite == null ||
                !sprite.texture.isReadable || sprite.texture.width != width || sprite.texture.height != height)
                throw new InvalidOperationException("Missing shell art: "+key);
            var pixels=sprite.texture.GetPixels32();sourcePixels[key]=pixels;return pixels;
        }
        internal static string NativeKey(GameItem item,Tape state,bool vertical,bool square)
        {
            if(state.Content.Release != null) return CinemaArt.FilmSprite(state.Content.Release,vertical,square);
            if(!vertical&&!square)
            {
                if(item.IsTag("braindance_expansion.bianca_original")) return "bd-bianca-tape-01";
                if(state.IsSurplusValueOriginal) return SpriteKeys.SurplusValueDisc;
            }
            return SpriteKeys.TapeForFootprint(state.Role,!vertical&&!square,vertical,state.Content);
        }
        private static int ToRgb(Color32 c) => c.r<<16|c.g<<8|c.b;
        private static int[] NativePalette(string key)
        {
            switch(key)
            {
                case "chip-b-theme-action-horizontal": return new[]{0x37201A,0x724A35,0xB27753,0xCA885E};
                case "chip-b-theme-dream-horizontal": return new[]{0x261E3A,0x584B71,0x8D7CAC,0xA18EC2};
                case "chip-b-theme-life-horizontal": return new[]{0x242C1D,0x586445,0x90A070,0xA5B680};
                case "chip-b-theme-social-horizontal": return new[]{0x311E2A,0x6A4B5C,0xA87B92,0xBE8DA7};
                case "chip-b-theme-tech-horizontal": return new[]{0x1A2834,0x445D6E,0x7196AD,0x82ABC4};
                case "chip-b-black-red-horizontal": return new[]{0x74313B,0x74313B,0x9C3738,0xCC7755};
                case "bd-surplus-value-torture": return new[]{0x742954,0x742954,0xB13772,0xE66C9B};
                case "bd-bianca-tape-01": return new[]{0x273456,0x355271,0x5D7C89,0x67AAA5};
                default:return new[]{0x79746E,0xBB9165,0xCCB987,0xC4C4B0};
            }
        }
        private static bool InNativeScreen(string key,int x,int y)
        {
            if(key=="chip-b-black-red-horizontal"||key=="bd-surplus-value-torture")
                return y>=3&&y<=10&&x>=9&&x<=17 || y>=6&&y<=9&&x>=19&&x<=24;
            if(key=="bd-bianca-tape-01") return x>=10&&x<=22&&y>=3&&y<=10;
            return x>=10&&x<=23&&y>=3&&y<=11;
        }
        private static Color32[] Draw(ShellAppearance a,string nativeKey)
        {
            var original=ReadPixels(nativeKey,32,16);
            var shape=ShellCatalog.Find(ShellCatalog.Shape,a.Shape);
            var palette=ShellCatalog.Find(ShellCatalog.Palette,a.Palette);
            var nativeColors=NativePalette(nativeKey);
            var colors=palette?.Colors??nativeColors;
            var px=(Color32[])(shape==null?original:ReadPixels("bd-shell-shape-"+shape.Id,32,16)).Clone();
            if(shape!=null && (palette!=null || !shape.BlackOnly))
            {
                var mask=ReadPixels("bd-shell-mask-"+shape.Id,32,16);
                for(int i=0;i<px.Length;i++)
                {
                    var c=mask[i];
                    if(c.a==0)continue;
                    int n=c.r==64?0:c.r==128?1:c.r==192?2:c.r==255?3:-1;
                    if(n<0||c.a!=255||c.r!=c.g||c.g!=c.b||px[i].a!=255)
                        throw new InvalidOperationException("Invalid shell mask: "+shape.Id);
                    px[i]=Rgb(colors[n]);
                }
            }
            else if(shape==null && palette!=null)
            {
                for(int y=0;y<16;y++)for(int x=6;x<32;x++)
                {
                    int i=(15-y)*32+x;
                    if(px[i].a!=255||InNativeScreen(nativeKey,x,y))continue;
                    int rgb=ToRgb(px[i]);
                    int n=Array.LastIndexOf(nativeColors,rgb);
                    if(n>=0)px[i]=Rgb(colors[n]);
                }
            }
            if(shape?.IrregularScreen==true)
            {
                var aperture=ReadPixels("bd-shell-aperture-"+shape.Id,32,16);
                // On the originating shell preserve every authored motif pixel.
                if (OriginalMotif(shape.Id) == a.Screen)
                {
                    var originalMotif=ReadPixels("bd-shell-original-"+a.Screen,32,16);
                    for(int i=0;i<px.Length;i++)
                        if(aperture[i].a!=0&&originalMotif[i].a!=0)px[i]=originalMotif[i];
                    return px;
                }
                var glyph=new Color32[70];
                var art=string.IsNullOrEmpty(a.Screen)?null:ReadPixels("bd-shell-screen-"+a.Screen,32,16);
                for(int y=0;y<7;y++)for(int x=0;x<10;x++)
                {
                    int sourceX=9+x*15/10,sourceY=3+y*9/7;
                    var c=art==null?(InNativeScreen(nativeKey,sourceX,sourceY)?original[(15-sourceY)*32+sourceX]:default):art[(11-y)*32+18+x];
                    // In original-display mode, the dark screen background is not a glyph pixel.
                    if(art==null && (ToRgb(c)==0x292234 || ToRgb(c)==0x373541 || ToRgb(c)==0x442C49))continue;
                    glyph[y*10+x]=c;
                }
                bool fits=TryFitGlyph(aperture,glyph,shape.ScreenX,shape.ScreenY,out int gx,out int gy);
                // Narrow asymmetric apertures need an authored compact version of some symbols.
                // Keep the original glyph on every shell where it fits, never crop it.
                if(!fits && art!=null && HasCompactGlyph(a.Screen))
                {
                    var small=ReadPixels("bd-shell-compact-"+a.Screen,10,7);
                    for(int y=0;y<7;y++)for(int x=0;x<10;x++)glyph[y*10+x]=small[(6-y)*10+x];
                    fits=TryFitGlyph(aperture,glyph,shape.ScreenX,shape.ScreenY,out gx,out gy);
                }
                if(fits)
                {
                    for(int y=0;y<7;y++)for(int x=0;x<10;x++)
                    {
                        var c=glyph[y*10+x];
                        if(c.a!=0)px[(15-gy-y)*32+gx+x]=c;
                    }
                }
                else if(art==null)
                {
                    // If an unusual native motif cannot fit, use the authored fallback only
                    // on older shells. Separated motifs must be selected explicitly.
                    if(OriginalMotif(shape.Id)!=null)return px;
                    var authored=ReadPixels("bd-shell-option-shape-"+shape.Id,32,16);
                    for(int i=0;i<px.Length;i++)if(aperture[i].a!=0)px[i]=authored[i];
                }
                else throw new InvalidOperationException("No complete glyph placement: "+shape.Id+"/"+a.Screen);
                return px;
            }
            if(shape==null && !string.IsNullOrEmpty(a.Screen) && ShellCatalog.Find(ShellCatalog.Screen,a.Screen)?.BlackOnly==true)
            {
                // The original black disc has two small display regions, not a single rectangular screen.
                // Restrict every painted pixel to the existing display and keep all body/interface pixels.
                var aperture=new Color32[512];
                var glyph=new Color32[70];
                var facePixels=ReadPixels("bd-shell-screen-"+a.Screen,32,16);
                for(int y=0;y<16;y++)for(int x=0;x<32;x++)
                {
                    int i=(15-y)*32+x;
                    if(InNativeScreen(nativeKey,x,y)&&original[i].a!=0)
                    { aperture[i]=Rgb(0xffffff);px[i]=Rgb(0x292234); }
                }
                for(int y=0;y<7;y++)for(int x=0;x<10;x++)glyph[y*10+x]=facePixels[(11-y)*32+18+x];
                if(!TryFitGlyph(aperture,glyph,9,3,out int gx,out int gy))
                {
                    if(!HasCompactGlyph(a.Screen))throw new InvalidOperationException("Native screen fit failed.");
                    var small=ReadPixels("bd-shell-compact-"+a.Screen,10,7);
                    for(int y=0;y<7;y++)for(int x=0;x<10;x++)glyph[y*10+x]=small[(6-y)*10+x];
                    if(!TryFitGlyph(aperture,glyph,9,3,out gx,out gy))throw new InvalidOperationException("Native screen fit failed.");
                }
                for(int y=0;y<7;y++)for(int x=0;x<10;x++)if(glyph[y*10+x].a!=0)px[(15-gy-y)*32+gx+x]=glyph[y*10+x];
                return px;
            }
            if(shape==null&&string.IsNullOrEmpty(a.Screen))return px;
            int sx=shape?.ScreenX??11,sy=shape?.ScreenY??4;
            if(shape==null)
                for(int y=3;y<=11;y++)for(int x=9;x<=24;x++)
                    if(InNativeScreen(nativeKey,x,y))px[(15-y)*32+x]=Rgb(0x292234);
            var face=string.IsNullOrEmpty(a.Screen)?null:ReadPixels("bd-shell-screen-"+a.Screen,32,16);
            for(int y=0;y<7;y++)for(int x=0;x<10;x++)
            {
                // Preserve the source disc's display motif when only the shell or palette changes.
                int sourceX=9+x*15/10,sourceY=3+y*9/7;
                var c=face==null?(InNativeScreen(nativeKey,sourceX,sourceY)?original[(15-sourceY)*32+sourceX]:Rgb(0x292234)):face[(11-y)*32+18+x];
                if(c.a!=0)px[(15-sy-y)*32+sx+x]=c;
                else if(shape==null)px[(15-sy-y)*32+sx+x]=Rgb(0x292234);
            }
            return px;
        }
        private static bool HasCompactGlyph(string id)=>id=="xbd-caution"||id=="xbd-cipher"||id=="xbd-spike"||id=="xbd-sever"||id=="case-crescent"||id=="case-comet"||id=="case-sprig"||id=="case-pulse"||id=="case-wave"||id=="case-cat";
        internal static string? OriginalMotif(string shape)=>shape switch
        {
            "luna"=>"case-crescent",
            "air"=>"case-comet",
            "sprout"=>"case-sprig",
            "chord"=>"case-pulse",
            "tide"=>"case-wave",
            "purr"=>"case-cat",
            _=>null
        };
        // Integer-pixel search. All visible motif pixels must fit inside the actual aperture;
        // the best valid translation stays as close as possible to its preferred anchor.
        internal static bool TryFitGlyph(Color32[] aperture,Color32[] glyph,int preferredX,int preferredY,out int bestX,out int bestY)
        {
            bestX=bestY=0;
            if(aperture.Length!=512||glyph.Length!=70)return false;
            int best=int.MaxValue;
            for(int y=0;y<=9;y++)for(int x=0;x<=22;x++)
            {
                int distance=(x-preferredX)*(x-preferredX)+(y-preferredY)*(y-preferredY);
                if(distance>=best)continue;
                bool fits=true;
                for(int v=0;v<7&&fits;v++)for(int u=0;u<10;u++)
                    if(glyph[v*10+u].a!=0&&aperture[(15-y-v)*32+x+u].a==0){fits=false;break;}
                if(fits){best=distance;bestX=x;bestY=y;}
            }
            return best!=int.MaxValue;
        }
        internal static void Release()
        {
            foreach(var p in generated)
            {
                if(loaded != null && loaded.Sprites.TryGetValue(p.Key,out var s) && ReferenceEquals(s,p.Value)) loaded.Sprites.Remove(p.Key);
                if(p.Value != null) { UnityEngine.Object.Destroy(p.Value.texture); UnityEngine.Object.Destroy(p.Value); }
            }
            ReleasePreview();sourcePixels.Clear();generated.Clear(); loaded=null;
        }
    }
}
