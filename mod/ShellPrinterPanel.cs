using System;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;

namespace BraindanceExpansion
{
    // Uses the same modal paper canvas and point-filtered art as the rough cutter.
    internal sealed partial class ShellPrinterPanel : MonoBehaviour
    {
        private const int Width=480, Height=280, PageSize=5;
        private static readonly Color Ink=new Color32(32,30,36,255), Paper=new Color32(238,233,205,255),
            Cyan=new Color32(130,216,197,255), Good=new Color32(156,219,115,255),
            Amber=new Color32(240,181,111,255), Muted=new Color32(168,174,165,255),
            Steel=new Color32(83,88,92,255), Deep=new Color32(57,52,68,255);
        private static readonly string[] Kinds={ShellCatalog.Shape,ShellCatalog.Palette,ShellCatalog.Screen};
        private static ShellPrinterPanel? active;
        private RectTransform face=null!;
        private CustomUIManager manager=null!;
        private Func<bool> valid=null!;
        private Func<ShellAppearance,bool> commit=null!;
        private Func<ShellCatalog.Entry,string> hint=null!;
        private Action? closed;
        private ShellAppearance initial, choice;
        private bool vertical,square,isBlack,closing,submitting;
        private string original="",native="";
        private readonly string[][] options=new string[3][];
        private readonly int[] pages=new int[3];
        private readonly System.Collections.Generic.Dictionary<Sprite,Vector2> opticalCenters=new System.Collections.Generic.Dictionary<Sprite,Vector2>();
        private readonly TextMeshProUGUI[] selected=new TextMeshProUGUI[3], pageLabel=new TextMeshProUGUI[3], detail=new TextMeshProUGUI[3];
        private readonly Tile[,] tiles=new Tile[3,PageSize];
        private Image preview=null!;
        private GameObject? unlockOverlay;
        private Button start=null!;
        private Image startFace=null!;
        private TextMeshProUGUI startText=null!;

        private sealed class Tile
        {
            internal GameObject Root=null!;
            internal Image Art=null!;
            internal TextMeshProUGUI Fallback=null!;
            internal GameObject Selected=null!;
            internal GameObject Lock=null!;
            internal Button Button=null!;
        }

        internal static int PageCount(int count)=>Math.Max(1,(count+PageSize-1)/PageSize);
        internal static int PageFor(int index)=>Math.Max(0,index)/PageSize;
        internal static int StepIndex(int index,int direction,int count)=>count<=0?-1:(Math.Max(0,Math.Min(count-1,index))+Math.Sign(direction)+count)%count;
        internal static int PageIndex(int page,int slot,int count)
        {
            int index=page*PageSize+slot;
            return page>=0&&slot>=0&&slot<PageSize&&index>=0&&index<count?index:-1;
        }
        internal static bool Open(CustomUIManager manager,ShellAppearance look,int work,string original,string native,
            bool vertical,bool square,bool isBlack,Func<bool> valid,Func<ShellAppearance,bool> commit,
            Func<ShellCatalog.Entry,string> hint,Action closed)
        {
            var canvas=StoreUIManager.Instance?.paperUICanvasObject;
            if(canvas==null||!canvas.activeInHierarchy||!valid())return false;
            Close();
            var root=new GameObject("Braindance.ShellPrinter",typeof(RectTransform));
            root.SetActive(false);
            try
            {
                var rect=(RectTransform)root.transform;
                rect.SetParent(canvas.transform,false);
                rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
                rect.offsetMin=rect.offsetMax=Vector2.zero;
                ReaderPointerShield.Attach(root);
                root.GetComponent<Image>().color=new Color32(16,13,25,154);
                var panel=root.AddComponent<ShellPrinterPanel>();
                panel.manager=manager;panel.valid=valid;panel.commit=commit;panel.hint=hint;panel.closed=closed;
                panel.initial=look;panel.choice=ShellCatalog.NormalizeFor(look,isBlack);panel.original=original;panel.native=native;
                panel.vertical=vertical;panel.square=square;panel.isBlack=isBlack;
                active=panel;
                panel.Build(work);
                root.SetActive(true);
                PaperPanelFocusStamp.BumpPanel(root);
                return true;
            }
            catch(Exception e)
            {
                var panel=root.GetComponent<ShellPrinterPanel>();
                if(panel!=null)panel.DisposePanel();else Destroy(root);
                Debug.LogWarning("[Braindance Expansion] Shell printer panel: "+e.GetType().Name+" "+e.Message);
                return false;
            }
        }
        internal static void Close(){if(active!=null)active.DisposePanel();}
        private void OnDisable()=>DisposePanel();
        private void DisposePanel()
        {
            if(closing)return;
            closing=true;
            if(ReferenceEquals(active,this))active=null;
            var notify=closed;closed=null;
            if(gameObject.activeSelf)gameObject.SetActive(false);
            ReleaseThumbnails();
            ShellArt.ReleasePreview();
            Destroy(gameObject);
            notify?.Invoke();
        }
        private RectTransform Region(Transform parent,string name,int x,int y,int w,int h)
        {
            var rt=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
            rt.SetParent(parent,false);rt.anchorMin=rt.anchorMax=rt.pivot=new Vector2(0,1);
            rt.anchoredPosition=new Vector2(x*2,-y*2);rt.sizeDelta=new Vector2(w*2,h*2);
            return rt;
        }
        private Image Art(Transform parent,string name,int x,int y,int w,int h,Sprite? sprite=null,Color? tint=null)
        {
            var im=Region(parent,name,x,y,w,h).gameObject.AddComponent<Image>();
            im.sprite=sprite;im.color=tint??Color.white;im.raycastTarget=false;
            im.preserveAspect=sprite!=null;
            return im;
        }
        private Sprite? Sprite(string key)
        {
            var s=manager.GetModSprite(ExpansionMod.Id,key,true);
            if(s!=null&&s.texture!=null)s.texture.filterMode=FilterMode.Point;
            return s;
        }
        private TextMeshProUGUI Label(Transform parent,string name,string text,int x,int y,int w,int h,int size,Color col,bool left=false,bool bold=false)
        {
            var t=Region(parent,name,x,y,w,h).gameObject.AddComponent<TextMeshProUGUI>();
            var font=FontLoader.Instance?.GetFontByRole(FontLoader.FontRole.Noto_Sans,LocalizationSettings.SelectedLocale);
            if(font!=null)t.font=font;
            t.fontSize=t.fontSizeMax=size*2;t.fontSizeMin=12;t.enableAutoSizing=true;
            t.enableWordWrapping=false;t.overflowMode=TextOverflowModes.Ellipsis;
            t.alignment=left?TextAlignmentOptions.MidlineLeft:TextAlignmentOptions.Midline;
            t.fontStyle=bold?FontStyles.Bold:FontStyles.Normal;t.color=col;t.raycastTarget=false;t.text=text;
            return t;
        }
        private Button Key(string name,int x,int y,int w,int h,Color tint,string caption,Action press,out Image fill,out TextMeshProUGUI text,Transform? parent=null)
        {
            string? skin=name=="Start"?"bd-shell-ui-key-start":name=="Reset"?"bd-shell-ui-key-reset":name=="Close"?"bd-shell-ui-key-close":null;
            var sprite=skin==null?null:Sprite(skin);
            var baseImage=Art(parent??face,name,x,y,w,h,sprite,sprite==null?Ink:Color.white);
            if(sprite!=null)fill=baseImage;
            else
            {
                Art(baseImage.transform,"Bevel",1,1,w-2,h-2,null,Steel);
                fill=Art(baseImage.transform,"Surface",2,1,w-4,h-4,null,tint);
                Art(baseImage.transform,"Highlight",4,1,w-8,1,null,Paper);
            }
            text=Label(baseImage.transform,"Caption",caption,3,0,w-6,h-2,10,Ink,false,true);
            return Bind(baseImage,fill,press,name=="Start"?"module_insert":"interface_click");
        }
        private static Button Bind(Image hit,Graphic target,Action click,string sound="effect_button2")
        {
            hit.raycastTarget=true;
            var b=hit.gameObject.AddComponent<Button>();b.targetGraphic=target;
            var colors=b.colors;colors.normalColor=Color.white;colors.highlightedColor=new Color32(255,243,195,255);
            colors.pressedColor=new Color32(170,170,170,255);colors.selectedColor=Color.white;
            colors.disabledColor=new Color32(140,140,140,255);b.colors=colors;b.onClick.AddListener(()=>{if(AudioManager.Exists)AudioManager.Instance.Play(sound);click();});
            var nav=b.navigation;nav.mode=Navigation.Mode.None;b.navigation=nav;return b;
        }
        private void Arrow(int row,int x,int y,int direction)
        {
            var sprite=Sprite("bd-shell-ui-arrow-"+(direction<0?"left":"right"));
            var im=Art(editor,"PageArrow",x,y,20,20,sprite);
            Bind(im,im,()=>{if(!Valid())return;int index=StepIndex(Array.IndexOf(options[row],Axis(row)),direction,options[row].Length);if(index>=0){choice=choice.WithAxis(row,options[row][index]);pages[row]=PageFor(index);Refresh();}},"light_click");
        }
        private bool Valid()
        {
            if(closing||submitting)return false;
            if(valid())return true;
            DisposePanel();return false;
        }
        private void Build(int work)
        {
            face=(RectTransform)new GameObject("PrinterFace",typeof(RectTransform)).transform;
            face.SetParent(transform,false);face.anchorMin=face.anchorMax=face.pivot=new Vector2(.5f,.5f);
            face.sizeDelta=new Vector2(Width*2,Height*2);face.anchoredPosition=Vector2.zero;Fit();
            var background=Sprite("bd-shell-ui-face")??throw new InvalidOperationException("Printer face is missing.");
            Art(face,"Housing",0,0,Width,Height,background);
            var printerIcon=Art(face,"Printer",33,9,26,21,Sprite(ShellPrinter.Id+"_off"));
            CenterArt(printerIcon,new Vector2(0,1),new Vector2(92,-39));
            Label(face,"Title",ExpansionMod.L("shell_printer"),70,6,106,28,14,Ink,true,true);
            Key("Close",435,7,24,24,new Color32(182,89,75,255),"×",DisposePanel,out _,out var closeText);closeText.color=Paper;
            Label(face,"Preview",ExpansionMod.L("shell_preview"),339,48,116,18,11,Cyan,false,true);
            preview=Art(face,"PreviewArt",341,84,112,56,Sprite(original));
            preview.rectTransform.pivot=new Vector2(.5f,.5f);
            preview.rectTransform.anchoredPosition=new Vector2(794,-224);
            workLabel=Label(face,"Work",ExpansionMod.L("shell_work_cost",work),336,160,122,15,10,Paper,false,true);
            start=Key("Start",338,187,118,28,Good,ExpansionMod.L("shell_start"),Submit,out startFace,out startText);
            Key("Reset",338,230,85,23,Muted,ExpansionMod.L("shell_reset"),ResetChoice,out var resetFace,out _);
            resetFace.preserveAspect=false;
            editor=Region(face,"Styles",0,0,Width,Height);
            BuildFavoriteControls();
            for(int row=0;row<3;row++)
            {
                int r=row,y=51+r*68;
                options[r]=ShellCatalog.OptionsFor(Kinds[r],isBlack);pages[r]=PageFor(Array.IndexOf(options[r],Axis(r)));
                Art(editor,"AxisIcon",23,y,15,15,Sprite("bd-shell-ui-"+Kinds[r]));
                Label(editor,"Axis",ExpansionMod.L("shell_axis_"+Kinds[r]),42,y,50,15,10,Paper,true,true);
                selected[r]=Label(editor,"Selected","",94,y,157,15,9,Cyan,true);
                pageLabel[r]=Label(editor,"Page","",254,y,52,15,8,Muted);
                detail[r]=Label(editor,"Unlock","",44,y+53,242,12,8,Amber,true);
                Arrow(r,22,y+25,-1);Arrow(r,290,y+25,1);
                for(int slot=0;slot<PageSize;slot++)tiles[r,slot]=BuildTile(r,slot,44+slot*49,y+20);
            }
            Refresh();
        }
        private Tile BuildTile(int row,int slot,int x,int y)
        {
            var border=Art(editor,"Tile",x,y,46,32,Sprite("bd-shell-ui-tile")??throw new InvalidOperationException("Tile skin missing."));
            var fill=border;

            var art=Art(border.transform,"Option",3,4,40,24);
            CenterArt(art,new Vector2(.5f,.5f),Vector2.zero);
            var fallback=Label(border.transform,"Default","",3,3,40,26,8,Paper);
            var selectedFrame=Art(border.transform,"SelectedFrame",0,0,46,32,
                Sprite("bd-shell-ui-selected")??throw new InvalidOperationException("Selection frame missing.")).gameObject;
            var lockRoot=Art(border.transform,"Locked",32,0,14,14,
                Sprite("bd-shell-ui-locked")??throw new InvalidOperationException("Lock badge missing.")).gameObject;
            var lockImage=lockRoot.GetComponent<Image>();Bind(lockImage,lockImage,()=>OpenUnlock(row,slot),"interface_click");
            var button=Bind(border,fill,()=>Select(row,slot));
            return new Tile{Root=border.gameObject,Art=art,Fallback=fallback,Selected=selectedFrame,Lock=lockRoot,Button=button};
        }
        private void CloseUnlock()
        {
            if(unlockOverlay==null)return;
            unlockOverlay.SetActive(false);
            Destroy(unlockOverlay);
            unlockOverlay=null;
        }
        private void OpenUnlock(int row,int slot)
        {
            if(!Valid()||unlockOverlay!=null)return;
            int index=PageIndex(pages[row],slot,options[row].Length);
            if(index<0)return;
            string id=options[row][index];
            var entry=ShellCatalog.Find(Kinds[row],id);
            if(entry==null||ShellCatalog.Unlocked(entry))return;
            // A child modal covers all parent controls, while remaining in the native paper focus group.
            var shade=Art(face,"UnlockOverlay",0,0,Width,Height,null,new Color32(16,13,25,180));
            shade.raycastTarget=true;
            unlockOverlay=shade.gameObject;
            var frame=Art(shade.transform,"UnlockFrame",102,70,276,140,null,Ink);
            Art(frame.transform,"Case",2,2,272,136,null,new Color32(196,196,176,255));
            Art(frame.transform,"Panel",6,24,264,78,null,Deep);
            Label(frame.transform,"Title",entry.Name,10,3,244,18,12,Ink,false,true);
            Key("CloseUnlock",250,4,18,17,new Color32(182,89,75,255),"×",CloseUnlock,out _,out var closeText,frame.transform);
            closeText.color=Paper;
            var icon=tiles[row,slot].Art.sprite;
            Art(frame.transform,"Option",14,32,60,38,icon);
            string route=entry.Route=="merchant"?"shell_unlock_purchase":
                entry.Route=="sales"?"shell_unlock_sales":entry.Route=="market"?"shell_unlock_market":
                entry.Faction=="FACTION_BLACK_MARKET"?"shell_unlock_black":"shell_unlock_upper";
            Label(frame.transform,"Requirement",entry.Route=="market"?ExpansionMod.L("market_shell_"+entry.Id+"_title"):ExpansionMod.L(route),83,30,178,16,10,Paper,true,true);
            var progress=ShellCatalog.Progress(entry);
            var meets=ShellCatalog.CanClaim(entry,isBlack);
            string current=entry.Route=="reputation"?progress.ToString("0.##",System.Globalization.CultureInfo.CurrentCulture):progress.ToString("0",System.Globalization.CultureInfo.CurrentCulture);
            string line=ExpansionMod.L(entry.Route=="merchant"?"shell_unlock_balance":"shell_unlock_progress",current,ShellCatalog.Target(entry));
            Label(frame.transform,"Progress",line,83,48,178,18,11,meets?Good:Amber,true,true);
            // Fixed progress bar, including cash affordability. The numeric readout is never clamped.
            Art(frame.transform,"Track",83,72,174,9,null,Ink);
            int w=double.IsNaN(progress)?0:(int)Math.Round(170*Math.Max(0,Math.Min(1,progress/Math.Max(1,ShellCatalog.Target(entry)))));
            if(w>0)Art(frame.transform,"Fill",85,74,w,5,null,meets?Good:Cyan);
            Label(frame.transform,"Status",ExpansionMod.L(meets?"shell_unlock_ready":"shell_unlock_not_ready"),83,83,178,14,9,meets?Good:Muted,true);
            Key("Cancel",12,110,110,22,Muted,ExpansionMod.L("shell_unlock_cancel"),CloseUnlock,out _,out _,frame.transform);
            var claim=Key("Claim",146,110,118,22,meets?Good:Muted,
                ExpansionMod.L(entry.Route=="merchant"?"shell_unlock_buy":"shell_unlock_claim"),()=>
                {
                    if(!Valid())return;
                    if(ShellCatalog.TryClaim(entry,isBlack))
                    {
                        CloseUnlock();favorites.Reload();choice=choice.WithAxis(row,id);Refresh();
                        if(AudioManager.Exists && entry.Route!="merchant")AudioManager.Instance.Play("module_insert");
                    }
                    else { CloseUnlock();Refresh();int retry=Array.IndexOf(options[row],id);if(retry>=0&&!ShellCatalog.Unlocked(entry)){pages[row]=PageFor(retry);RefreshRow(row);OpenUnlock(row,retry%PageSize);} }
                },out _,out _,frame.transform);
            claim.interactable=meets;
        }
        private string Axis(int row)=>(row==0?choice.Shape:row==1?choice.Palette:choice.Screen)??"";
        private void Select(int row,int slot)
        {
            if(!Valid())return;
            int index=PageIndex(pages[row],slot,options[row].Length);
            if(index<0)return;
            choice=choice.WithAxis(row,options[row][index]);Refresh();
        }
        private void ResetChoice()
        {
            if(!Valid())return;
            choice=default;for(int r=0;r<3;r++)pages[r]=0;Refresh();
        }
        private void Submit()
        {
            if(!Valid()||!ShellCatalog.CanPrintFor(choice,isBlack)||choice.Equals(initial))return;
            submitting=true;
            try{if(commit(choice))DisposePanel();}
            finally{submitting=false;}
        }
        private void Refresh()
        {
            for(int r=0;r<3;r++)
            {
                options[r]=ShellCatalog.OptionsFor(Kinds[r],isBlack);
                pages[r]=PageFor(Array.IndexOf(options[r],Axis(r)));
                RefreshRow(r);
            }
            preview.sprite=ShellArt.Preview(choice,vertical,square,original,native);preview.enabled=preview.sprite!=null;preview.preserveAspect=true;
            bool can=ShellCatalog.CanPrintFor(choice,isBlack)&&!choice.Equals(initial);
            start.interactable=can;startFace.color=can?Color.white:(Color)new Color32(155,155,155,255);startText.color=Ink;
            RefreshFavorites();
        }
        private void RefreshRow(int row)
        {
            string id=Axis(row);
            selected[row].text=ShellCatalog.Label(Kinds[row],id);
            pageLabel[row].text=(pages[row]+1)+"/"+PageCount(options[row].Length);
            var entry=ShellCatalog.Find(Kinds[row],id);
            bool locked=entry!=null&&!ShellCatalog.Unlocked(entry);
            bool ready=locked&&ShellCatalog.CanClaim(entry!,isBlack);
            detail[row].text=locked?ExpansionMod.L(ready?"shell_unlock_ready":"shell_locked")+" "+hint(entry!):"";
            detail[row].color=ready?Good:Amber;
            selected[row].color=locked?Amber:Cyan;
            for(int s=0;s<PageSize;s++)
            {
                var t=tiles[row,s];
                int index=PageIndex(pages[row],s,options[row].Length);
                t.Root.SetActive(index>=0);if(index<0)continue;
                string opt=options[row][index];var e=ShellCatalog.Find(Kinds[row],opt);
                string key=opt.Length==0?"":row==0?(e?.IrregularScreen==true&&ShellArt.OriginalMotif(opt)==null?"bd-shell-option-shape-":"bd-shell-shape-")+opt:
                    row==1?"bd-shell-swatch-"+opt:"bd-shell-option-screen-"+opt;
                t.Art.sprite=key.Length==0?(row==0?Sprite(native):null):Sprite(key);t.Art.enabled=t.Art.sprite!=null;t.Art.preserveAspect=true;CenterArt(t.Art,new Vector2(.5f,.5f),Vector2.zero);
                t.Fallback.gameObject.SetActive(!t.Art.enabled);
                t.Fallback.text=ShellCatalog.Label(Kinds[row],opt);
                t.Lock.SetActive(e!=null&&!ShellCatalog.Unlocked(e));
                t.Selected.SetActive(opt==id);
            }
        }
        // Unity's preserveAspect shrinks a rectangle about its pivot. A top-left
        // pivot leaves unused space on the right/bottom, even with symmetric margins.
        // Use a true center pivot, then correct any transparent pixel padding.
        internal static (float x,float y) FitOffset(float spriteWidth,float spriteHeight,float boxWidth,float boxHeight,float dx,float dy)
        {
            if(spriteWidth<=0||spriteHeight<=0)return (0,0);
            float scale=Math.Min(boxWidth/spriteWidth,boxHeight/spriteHeight);
            return (dx*scale,dy*scale);
        }
        private void CenterArt(Image image,Vector2 anchor,Vector2 center)
        {
            var rt=image.rectTransform;
            rt.anchorMin=rt.anchorMax=anchor;
            rt.pivot=new Vector2(.5f,.5f);
            rt.anchoredPosition=center;
            var sprite=image.sprite;
            if(sprite==null)return;
            if(!opticalCenters.TryGetValue(sprite,out var shift))
            {
                shift=Vector2.zero;
                try
                {
                    var tex=sprite.texture;
                    var r=sprite.rect;
                    if(tex!=null&&tex.isReadable&&r.width>0&&r.height>0)
                    {
                        int width=Mathf.RoundToInt(r.width),height=Mathf.RoundToInt(r.height);
                        int ox=Mathf.RoundToInt(r.x),oy=Mathf.RoundToInt(r.y);
                        var pixels=tex.GetPixels32();
                        int minX=width,minY=height,maxX=-1,maxY=-1;
                        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
                            if(pixels[(oy+y)*tex.width+ox+x].a!=0)
                            {minX=Math.Min(minX,x);minY=Math.Min(minY,y);maxX=Math.Max(maxX,x);maxY=Math.Max(maxY,y);}
                        if(maxX>=0)
                            shift=new Vector2((width-1-minX-maxX)*.5f,(height-1-minY-maxY)*.5f);
                    }
                }
                catch(Exception) { /* Keep the centered texture rectangle if pixels are unavailable. */ }
                opticalCenters[sprite]=shift;
            }
            var offset=FitOffset(sprite.rect.width,sprite.rect.height,rt.sizeDelta.x,rt.sizeDelta.y,shift.x,shift.y);
            rt.anchoredPosition=center+new Vector2(offset.x,offset.y);
        }
        private void OnRectTransformDimensionsChange(){if(face!=null&&!closing)Fit();}
        private void Fit()
        {
            var r=((RectTransform)transform).rect;if(r.width<=0||r.height<=0)return;
            float scale=Mathf.Min(1f,Mathf.Min(r.width*.84f/(2*Width),r.height*.82f/(2*Height)));
            face.localScale=new Vector3(scale,scale,1);
        }
    }
}
