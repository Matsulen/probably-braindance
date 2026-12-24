using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using EPOOutline;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;

namespace BraindanceExpansion
{
    internal static class RentalManagement
    {
        private const string SpriteKey="bd-rental-wall-terminal";
        private static bool enabled;
        private static ModLog? log;
        private static GameObject? terminal;
        private static ConfigEntry<bool>? showTerminal;
        internal static void Enable(ModLog? logger)
        {
            enabled=true;log=logger;
            showTerminal=ModConfig.For(ExpansionMod.Id).Define("show_rental_wall_terminal",true,"General",()=>ExpansionMod.L("rental_terminal_show"));
            showTerminal.OnChanged+=VisibilityChanged;
            ModHelper.AddGameOptionSection(ExpansionMod.Id,"braindance",()=>ExpansionMod.L("rental_terminal_option_section"));
            ModHelper.AddGameOptionToggle(ExpansionMod.Id,"braindance","rental_terminal_visible",()=>ExpansionMod.L("rental_terminal_show"),()=>showTerminal?.Value??true,value=>showTerminal?.Set(value));
            ModHook.OnGameLoadedInit+=Reset;
            ModHook.OnGameLoadedLate+=Attach;
            ModHook.OnReturningStoreLate+=Attach;
            ModHook.OnGoingSleepEarly+=RentalManagementPanel.Close;
            ModHook.OnLeavingStoreEarly+=RentalManagementPanel.Close;
            ModHook.OnNewGameStarted+=NewGame;
        }
        internal static void Disable()
        {
            enabled=false;
            if(showTerminal!=null)showTerminal.OnChanged-=VisibilityChanged;
            showTerminal=null;
            ModHelper.RemoveGameOptions(ExpansionMod.Id);
            ModHook.OnGameLoadedInit-=Reset;
            ModHook.OnGameLoadedLate-=Attach;
            ModHook.OnReturningStoreLate-=Attach;
            ModHook.OnGoingSleepEarly-=RentalManagementPanel.Close;
            ModHook.OnLeavingStoreEarly-=RentalManagementPanel.Close;
            ModHook.OnNewGameStarted-=NewGame;
            Reset();log=null;
        }
        private static void VisibilityChanged(bool visible)
        { if(visible)Attach();else Reset(); }
        private static void NewGame(string _) { Reset();Attach(); }
        private static void Reset()
        {
            RentalManagementPanel.Close();
            if(terminal!=null)
            {
                var interactable=terminal.GetComponent<Interactable>();
                if(Interactable.currentHoveringInteractable==interactable)
                { Interactable.currentHoveringInteractable=null;Interactable.isHoveringInteractable=false; }
                terminal.SetActive(false);UnityEngine.Object.Destroy(terminal);
            }
            terminal=null;
        }

        // The scene is drawn on a 960x540 native pixel grid at 100 pixels per
        // world unit. This wall position is independent of the window resolution.
        internal static Vector2 ScenePoint(float x,float y)=>new Vector2((x-480f)/100f,(270f-y)/100f);
        [HarmonyPatch(typeof(StoreUIManager),"Start")]
        private static class StoreStart
        {
            private static void Postfix()=>Attach();
        }
        private static void Attach()
        {
            if(!enabled || showTerminal?.Value==false || terminal!=null || !PlayerStore.HasInstance ||
                PlayerStore.Instance.playerLocation!=PlayerStore.PlayerLocation.IN_STORE) return;
            var shop=EmporiumEntry.Instance;
            if(shop==null || shop.storeInteractables==null) return;
            var source=GameObject.Find("--Interactable/CalendarTop");
            var reference=source==null?null:source.GetComponent<SpriteRenderer>();
            var manager=CustomUIManager.Instance;
            if(reference==null || manager==null)return;
            var sprite=manager.GetModSprite(ExpansionMod.Id,SpriteKey,true);
            if(sprite==null || sprite.rect.width!=44 || sprite.rect.height!=40)return;
            try
            {
                var obj=new GameObject("BraindanceRentalWallTerminal");obj.SetActive(false);terminal=obj;
                // Inherit the native store's visibility, scene lifetime and renderer layer.
                obj.transform.SetParent(shop.storeInteractables.transform,false);
                var at=ScenePoint(280f,133f);
                var scale=sprite.pixelsPerUnit/100f;
                obj.transform.localScale=Vector3.one*scale;
                obj.transform.position=new Vector3(at.x,at.y,reference.transform.position.z-.01f)-
                    (Vector3)(Vector2)sprite.bounds.center*scale;
                var renderer=obj.AddComponent<SpriteRenderer>();renderer.sprite=sprite;
                sprite.texture.filterMode=FilterMode.Point;
                renderer.sortingLayerID=reference.sortingLayerID;renderer.sortingOrder=reference.sortingOrder+1;
                // Native physics event raycaster handles click dispatch, UI blocking and hover tooltip.
                var collider=obj.AddComponent<BoxCollider2D>();
                // The designed visible enclosure is x=6..37, y=3..37.
                collider.size=new Vector2(32f/sprite.pixelsPerUnit,35f/sprite.pixelsPerUnit);
                collider.offset=(new Vector2(22f,20f)-sprite.pivot)/sprite.pixelsPerUnit;
                obj.layer=source!.layer;
                var interactable=obj.AddComponent<Interactable>();
                interactable.isControlable=false;interactable.doNotOutline=false;
                // Interactable owns the same hover color, enter/exit and input lifecycle as CalendarTop.
                // Its automatically-required Outlinable has no serialized targets on a newly created object.
                var outline=obj.GetComponent<Outlinable>();
                var nativeOutline=source!.GetComponent<Outlinable>();
                var nativeTarget=nativeOutline?.OutlineTargets.FirstOrDefault(t=>t.Renderer==reference);
                var target=new OutlineTarget(renderer,nativeTarget?.CutoutTextureName??"_MainTex",nativeTarget?.CutoutThreshold??.1f);
                target.CutoutMask=nativeTarget?.CutoutMask??ColorMask.A;
                if(nativeOutline!=null)
                {
                    outline.OutlineLayer=nativeOutline.OutlineLayer;
                    outline.RenderStyle=nativeOutline.RenderStyle;
                    outline.DrawingMode=nativeOutline.DrawingMode;
                }
                outline.TryAddTarget(target);outline.enabled=false;
                AddAmbientGlow(obj,renderer);
                AddWallCable(obj,renderer);
                obj.AddComponent<RentalWallTerminal>();
                obj.AddComponent<TooltipContainer>();
                obj.SetActive(true);
            }
            catch(Exception e){Reset();log?.Warning("Rental wall terminal: "+e.GetType().Name+" "+e.Message);}
        }
        // A native-pixel-sized wall lead from the terminal's upper right to the
        // existing calendar-side cable. No collider or outline target is added.
        private static void AddWallCable(GameObject obj,SpriteRenderer renderer)
        {
            var sprite=CustomUIManager.Instance?.GetModSprite(ExpansionMod.Id,"bd-rental-terminal-wire",true);
            if(sprite==null)return;
            var cable=new GameObject("WallCable");cable.transform.SetParent(obj.transform,false);
            cable.layer=obj.layer;
            var visual=cable.AddComponent<SpriteRenderer>();visual.sprite=sprite;
            visual.sharedMaterial=renderer.sharedMaterial;
            visual.sortingLayerID=renderer.sortingLayerID;visual.sortingOrder=renderer.sortingOrder-2;
            // Canvas x=284..301, y=89..116; the bottom end sits behind the casing.
            var center=ScenePoint(293f,103f);
            var scale=sprite.pixelsPerUnit/100f;
            cable.transform.localScale=Vector3.one*scale/obj.transform.lossyScale.x;
            cable.transform.position=new Vector3(center.x,center.y,renderer.transform.position.z+.015f)
                -(Vector3)(Vector2)sprite.bounds.center*scale;
        }
        // A dedicated alpha-falloff halo keeps the same scene sorting and sprite shading
        // as the device. It does not depend on the native glow object being active or
        // on its original material/opacity, which vary across scene versions.
        private static void AddAmbientGlow(GameObject obj,SpriteRenderer renderer)
        {
            var sprite=CustomUIManager.Instance?.GetModSprite(ExpansionMod.Id,"bd-rental-terminal-glow",true);
            if(sprite==null)return;
            var glow=new GameObject("AmbientGlow");glow.transform.SetParent(obj.transform,false);
            glow.layer=obj.layer;
            var light=glow.AddComponent<SpriteRenderer>();light.sprite=sprite;
            light.sharedMaterial=renderer.sharedMaterial;
            light.sortingLayerID=renderer.sortingLayerID;light.sortingOrder=renderer.sortingOrder-1;
            var bounds=sprite.bounds;
            float scale=.84f/Math.Max(.001f,Math.Max(bounds.size.x,bounds.size.y))/obj.transform.lossyScale.x;
            glow.transform.localScale=Vector3.one*scale;
            glow.transform.localPosition=renderer.sprite.bounds.center-bounds.center*scale+new Vector3(0,.025f,.012f);
            light.color=Color.white;
        }
    }

    internal sealed class RentalWallTerminal : TooltipInterface, IClickable
    {
        public override string GetTooltip()=>ExpansionMod.L("rental_management_title");
        public override bool IsTooltipEnabled()=>true;
        public void OnClick()
        {
            if(!PlayerStore.HasInstance || PlayerStore.Instance.playerLocation!=PlayerStore.PlayerLocation.IN_STORE ||
                PlayerStore.Instance.cinematicMode || StoreUIManager.Instance?.hoveringStoreUI==true) return;
            if(AudioManager.Exists)AudioManager.Instance.Play("interface_click");
            RentalManagementPanel.Open();
        }
    }
    internal sealed class RentalManagementPanel : MonoBehaviour
    {
        private const int Width=480,Height=280,PageSize=6;
        private static readonly Color Ink=new Color32(32,30,36,255), Screen=new Color32(39,33,50,255),
            Paper=new Color32(238,233,205,255), Cyan=new Color32(130,216,197,255),
            Good=new Color32(156,219,115,255), Amber=new Color32(240,181,111,255),
            Muted=new Color32(168,174,165,255), Steel=new Color32(83,88,92,255), Red=new Color32(231,117,117,255);
        private static RentalManagementPanel? active;
        private RectTransform face=null!, body=null!;
        private CustomUIManager manager=null!;
        private List<RentalLedger.DisplayRow>? rows;
        private int page;
        private bool closing;
        internal static void Open()
        {
            var canvas=StoreUIManager.Instance?.paperUICanvasObject;
            var manager=CustomUIManager.Instance;
            if(canvas==null || !canvas.activeInHierarchy || manager==null || !PlayerStore.HasInstance)return;
            Close();
            var root=new GameObject("Braindance.RentalManagement",typeof(RectTransform));
            root.SetActive(false);
            try
            {
                var rt=(RectTransform)root.transform;rt.SetParent(canvas.transform,false);
                rt.anchorMin=Vector2.zero;rt.anchorMax=Vector2.one;rt.offsetMin=rt.offsetMax=Vector2.zero;
                ReaderPointerShield.Attach(root);
                root.GetComponent<Image>().color=new Color32(16,13,25,154);
                var panel=root.AddComponent<RentalManagementPanel>();panel.manager=manager;
                active=panel;panel.Build();root.SetActive(true);PaperPanelFocusStamp.BumpPanel(root);
            }
            catch(Exception e)
            {
                if(active!=null)active.DisposePanel();else Destroy(root);
                Debug.LogWarning("[Braindance Expansion] Rental management: "+e.GetType().Name+" "+e.Message);
            }
        }
        internal static void Close(){if(active!=null)active.DisposePanel();}
        private void OnDisable()=>DisposePanel();
        private void DisposePanel()
        {
            if(closing)return;closing=true;if(ReferenceEquals(active,this))active=null;
            if(gameObject.activeSelf)gameObject.SetActive(false);Destroy(gameObject);
        }
        private static RectTransform Region(Transform parent,string name,int x,int y,int w,int h)
        {
            var r=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
            r.SetParent(parent,false);r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1);
            r.anchoredPosition=new Vector2(x*2,-y*2);r.sizeDelta=new Vector2(w*2,h*2);return r;
        }
        private static Image Art(Transform parent,string name,int x,int y,int w,int h,Color color,Sprite? sprite=null)
        {
            var result=Region(parent,name,x,y,w,h).gameObject.AddComponent<Image>();
            result.sprite=sprite;result.color=color;result.preserveAspect=sprite!=null;result.raycastTarget=false;return result;
        }
        private Sprite? Sprite(string key)
        {
            var s=manager.GetModSprite(ExpansionMod.Id,key,true);
            if(s!=null && s.texture!=null)s.texture.filterMode=FilterMode.Point;return s;
        }
        internal static TextMeshProUGUI Text(Transform parent,string name,string value,int x,int y,int w,int h,int size,Color color,
            bool left=false,bool bold=false,bool right=false)
        {
            var t=Region(parent,name,x,y,w,h).gameObject.AddComponent<TextMeshProUGUI>();
            var font=FontLoader.Instance?.GetFontByRole(FontLoader.FontRole.Noto_Sans,LocalizationSettings.SelectedLocale);
            if(font!=null)t.font=font;
            t.fontSize=t.fontSizeMax=size*2;t.fontSizeMin=10;t.enableAutoSizing=true;
            t.enableWordWrapping=false;t.overflowMode=TextOverflowModes.Ellipsis;t.raycastTarget=false;
            t.alignment=left?TextAlignmentOptions.MidlineLeft:right?TextAlignmentOptions.MidlineRight:TextAlignmentOptions.Midline;
            t.fontStyle=bold?FontStyles.Bold:FontStyles.Normal;t.color=color;t.text=value;return t;
        }
        private static void Bind(Image im,Action click)
        {
            im.raycastTarget=true;var b=im.gameObject.AddComponent<Button>();b.targetGraphic=im;
            var nav=b.navigation;nav.mode=Navigation.Mode.None;b.navigation=nav;
            b.onClick.AddListener(()=>{if(AudioManager.Exists)AudioManager.Instance.Play("light_click");click();});
        }
        private void Build()
        {
            face=(RectTransform)new GameObject("Face",typeof(RectTransform)).transform;
            face.SetParent(transform,false);face.anchorMin=face.anchorMax=face.pivot=new Vector2(.5f,.5f);
            face.sizeDelta=new Vector2(Width*2,Height*2);face.anchoredPosition=Vector2.zero;Fit();
            Art(face,"Housing",0,0,Width,Height,Color.white,Sprite("bd-shell-ui-face")??throw new InvalidOperationException("Missing rental UI face"));
            Art(face,"Icon",36,9,22,18,Color.white,Sprite("edit-chip-c-rental"));
            Text(face,"Heading",ExpansionMod.L("rental_management_title"),70,6,242,28,14,Ink,true,true);
            var close=Art(face,"Close",435,7,24,24,Color.white,Sprite("bd-shell-ui-key-close"));
            Text(close.transform,"X","×",0,0,24,24,15,Paper,false,true);Bind(close,DisposePanel);
            Art(face,"ScreenBorder",13,43,454,218,Steel);
            Art(face,"Screen",14,44,452,216,Screen);
            body=Region(face,"Contents",14,44,452,216);
            rows=RentalLedger.DisplayRows();
            Draw();
        }
        internal static int Pages(int count)=>Math.Max(1,(count+PageSize-1)/PageSize);
        private void Draw()
        {
            for(int i=body.childCount-1;i>=0;i--){var child=body.GetChild(i).gameObject;child.SetActive(false);Destroy(child);}
            if(rows==null)
            {
                Text(body,"Unavailable",ExpansionMod.L("rental_management_unavailable"),16,82,420,40,11,Amber);return;
            }
            int pages=Pages(rows.Count);page=Math.Max(0,Math.Min(pages-1,page));
            Text(body,"Count",ExpansionMod.L("rental_management_count",rows.Count),10,7,185,20,11,Cyan,true,true);
            Text(body,"Total",ExpansionMod.L("rental_management_total",rows.Sum(r=>r.Received)),188,7,254,20,11,Good,false,true,true);
            Art(body,"Rule",10,33,432,1,Steel);
            if(rows.Count==0) Text(body,"Empty",ExpansionMod.L("rental_management_empty"),16,82,420,40,12,Muted);
            for(int slot=0;slot<PageSize;slot++)
            {
                int index=page*PageSize+slot;if(index>=rows.Count)break;
                Card(rows[index],10+slot%3*147,36+slot/3*82);
            }
            if(pages>1)
            {
                if(page>0)Bind(Art(body,"Previous",181,201,14,14,Color.white,Sprite("bd-shell-ui-arrow-left")),()=>{page--;Draw();});
                if(page+1<pages)Bind(Art(body,"Next",257,201,14,14,Color.white,Sprite("bd-shell-ui-arrow-right")),()=>{page++;Draw();});
            }
            Text(body,"Page",(page+1).ToString("00")+" / "+pages.ToString("00"),196,201,60,14,9,Muted);
        }
        private void Card(RentalLedger.DisplayRow row,int x,int y)
        {
            var r=Art(body,"Card",x,y,139,80,row.AwaitingPickup?Good:Steel).transform;
            Art(r,"Fill",1,1,137,78,Ink);
            var content=row.Tape.Content;
            string title=content.Release is CinemaRelease film?ExpansionMod.L(film.TitleKey):ExpansionMod.L("primary_theme_"+content.PrimaryTheme);
            Text(r,"Theme",title,7,5,row.CanDismiss?70:85,12,10,Paper,true,true);
            Text(r,"Days",ExpansionMod.L("rental_management_days",row.Days),row.CanDismiss?76:91,5,41,12,8,Muted,false,false,true);
            if(row.CanDismiss)
            {
                var dismiss=Art(r,"Dismiss",121,3,15,15,new Color32(113,47,48,255));
                Text(dismiss.transform,"X","×",0,0,15,15,11,Paper,false,true);
                Bind(dismiss,()=>{if(RentalLedger.Dismiss(row.Id)){rows=RentalLedger.DisplayRows();Draw();}});
            }
            string key=content.Release is CinemaRelease release?CinemaArt.FilmSprite(release):
                row.Tape.IsSurplusValueOriginal?SpriteKeys.SurplusValueDisc:SpriteKeys.TapeForFootprint(TapeRole.Finished,true,false,content);
            if(ShellArt.Supports(row.Tape) && ShellAppearance.TryRead(row.Shell,out var look) && !look.Empty)
                key=ShellArt.Resolve(look,false,false,key,key);
            Art(r,"Tape",7,21,41,21,Color.white,Sprite(key));
            Text(r,"ValueLabel",ExpansionMod.L("rental_management_value"),50,25,39,14,8,Muted,false,false,true);
            Text(r,"Value",row.Value.ToString("N0"),90,20,42,22,15,Paper,false,true,true);
            Art(r,"Rule",7,46,125,1,new Color32(62,57,73,255));
            Text(r,"Daily",ExpansionMod.L("rental_management_daily",row.Daily),7,49,60,12,10,Paper,true,true);
            Text(r,"Received",ExpansionMod.L("rental_management_received",row.Received),66,49,66,12,10,Good,false,true,true);
            var statusColor=row.Tracked?Cyan:Amber;
            var badge=Art(r,"Tracking",7,64,62,12,statusColor).transform;
            Art(badge,"Background",1,1,60,10,row.Tracked?new Color32(32,58,53,255):new Color32(68,49,40,255));
            Art(badge,"Tracker",3,1,10,10,Color.white,Sprite(row.Tracked?"edit-chip-c-tracked-rental":"edit-chip-c-rental"));
            Text(badge,"Label",ExpansionMod.L(row.Tracked?"rental_management_tracked":"rental_management_untracked"),14,0,47,12,8,statusColor,true,true);
            var state=row.Status;
            var statusKey=state switch {
                RentalLedger.DisplayStatus.Lost=>"rental_management_lost",
                RentalLedger.DisplayStatus.Seized=>"rental_management_seized",
                RentalLedger.DisplayStatus.Tracking=>"rental_management_tracking",
                RentalLedger.DisplayStatus.Pickup=>"rental_management_pickup",
                RentalLedger.DisplayStatus.Review=>"rental_management_review",_=>"rental_management_active"};
            Color stateColor=row.CanDismiss?Red:state==RentalLedger.DisplayStatus.Tracking||row.Review?Amber:row.AwaitingPickup?Good:Cyan;
            // Allow longer localized seizure captions to fit without covering the tracker badge.
            Text(r,"Status",ExpansionMod.L(statusKey),71,64,61,12,8,stateColor,false,row.CanDismiss,true);
        }
        private void OnRectTransformDimensionsChange(){if(face!=null&&!closing)Fit();}
        private void Fit()
        {
            var r=((RectTransform)transform).rect;if(r.width<=0||r.height<=0)return;
            float scale=Mathf.Min(1f,Mathf.Min(r.width*.90f/(Width*2),r.height*.86f/(Height*2)));
            face.localScale=new Vector3(scale,scale,1);
        }
    }
}