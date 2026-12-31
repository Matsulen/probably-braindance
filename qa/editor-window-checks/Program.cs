using System.Reflection;
using BraindanceExpansion;
using UnityEngine;
using UnityEngine.EventSystems;

var type = typeof(EditorWindowInput);
const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
var hover = type.GetNestedType("NativeHover", BindingFlags.NonPublic)!.GetMethod("Postfix", flags)!;
var doubleClick = type.GetNestedType("NativeDoubleClick", BindingFlags.NonPublic)!.GetMethod("Postfix", flags)!;
var store = new StoreUIManager();
var editor = new GameObject("Editor");
var face = new GameObject("Face", editor.transform);
var button = new GameObject("Button", face.transform);
var native = new GameObject("Container");
var confirm = new GameObject("Confirmation");
var events = new EventSystem();
ModWindowFocus.Register(editor);
EventSystem.current = events;
int checks = 0;
void Check(bool condition, string label)
{
    if (!condition) throw new Exception(label);
    Console.WriteLine("PASS " + label); checks++;
}
void Hover(int buttonDown, bool nativeHover, params GameObject?[] hits)
{
    events.Hits = hits; Input.Down = buttonDown; store.hoveringStoreUI = nativeHover;
    hover.Invoke(null, [store]);
}
TreeNodeRender? DoubleClick(params GameObject?[] hits)
{
    events.Hits = hits; object?[] args = [new TreeNodeRender()];
    doubleClick.Invoke(null, args); return (TreeNodeRender?)args[0];
}
Hover(-1, false, face, native);
Check(store.hoveringStoreUI && PaperPanelFocusStamp.Bumps == 0, "hover on editor face blocks native underlying selection without raising it");
Hover(0, false, button, native);
Check(store.hoveringStoreUI && editor.Stamp == 1, "click on editor child raises via native paper focus stamp");
Hover(1, false, face, native);
Check(store.hoveringStoreUI && editor.Stamp == 2, "right click uses same native focus order");
Hover(0, false, native, face);
Check(!store.hoveringStoreUI && editor.Stamp == 2, "native container on top keeps pointer and focus");
Hover(0, true, confirm, face, native);
Check(store.hoveringStoreUI && editor.Stamp == 2, "native confirmation on top unchanged");
Hover(0, false, native);
Check(!store.hoveringStoreUI && editor.Stamp == 2, "uncovered native X may close its own window");
Hover(0, true);
Check(store.hoveringStoreUI && editor.Stamp == 2, "empty raycast preserves native decision");
Hover(0, false, (GameObject?)null, face);
Check(!store.hoveringStoreUI && editor.Stamp == 2, "invalid top result is not bypassed");
Check(DoubleClick(button, native) == null, "editor top hit prevents native double-click through editor");
Check(DoubleClick(native, face) != null, "native top hit retains original native double-click");
Check(DoubleClick(confirm, face, native) != null, "native confirmation not intercepted");
Check(DoubleClick() != null, "empty raycast leaves result unchanged");
editor.Visible = false;
var prior = events.Calls;
Hover(0, false, button, native);
Check(!store.hoveringStoreUI && events.Calls == prior, "hidden editor doesn't interfere");
Check(DoubleClick(button, native) != null && events.Calls == prior, "hidden editor doesn't scan or alter native double-click");
editor.Visible = false;
Hover(0, true, button);
Check(store.hoveringStoreUI && events.Calls == prior, "closed editor has no global effects");
editor.Visible = true;
EventSystem.current = null;
Hover(0, false, button);
Check(!store.hoveringStoreUI && events.Calls == prior, "scene teardown without EventSystem is safe");
EventSystem.current = events;
Hover(0, false, button);
Check(store.hoveringStoreUI && editor.Stamp == 3, "reopened/active editor remains usable after scene boundary");
// Native CloseTopmostEscapeTarget compares the last focus stamp across
// the movable window family and active paper roots. Model that boundary;
// actual canvas parenting and Escape handler execution belong to native QA.
GameObject? Escape(params GameObject[] windows)
{
    var top = windows.Where(w => w.Visible).OrderByDescending(w => w.Stamp).FirstOrDefault();
    if (top != null) top.Visible = false;
    return top;
}
void OpenNative(GameObject window) { window.Visible = true; window.Stamp = ++PaperPanelFocusStamp.Clock; }
OpenNative(native);
editor.Visible = true;
PaperPanelFocusStamp.BumpPanel(editor);
Check(ReferenceEquals(Escape(editor, native), editor) && native.Visible,
    "opening editor after a container makes Escape close only editor");
editor.Visible = true;
PaperPanelFocusStamp.BumpPanel(editor);
OpenNative(native);
Hover(0, false, face, native);
Check(ReferenceEquals(Escape(editor, native), editor) && native.Visible,
    "clicking exposed editor after native container was focused restores its Escape priority");
editor.Visible = true;
PaperPanelFocusStamp.BumpPanel(editor);
OpenNative(native);
Hover(0, false, native, face);
Check(ReferenceEquals(Escape(editor, native), native) && editor.Visible,
    "clicking native container leaves Escape targeting only container");
OpenNative(native);
Hover(0, false, native);
native.Visible = false; // Native X acts on its own PixelWindow.
Check(editor.Visible, "native X leaves editor session available");
Hover(0, false, button);
Check(ReferenceEquals(Escape(editor, native), editor), "editor continues responding after native window closes");
// Each custom window root participates independently; native confirmations retain priority.
foreach (var name in new [] { "ShellPrinter", "RentalManagement", "RoughCut", "Reader", "Market", "ProgrammableChip" })
{
    var root = new GameObject(name);
    var child = new GameObject("Control", root.transform);
    ModWindowFocus.Register(root);
    ModWindowFocus.Register(root);
    Hover(0, false, child, face, native);
    Check(store.hoveringStoreUI && root.Stamp > editor.Stamp, name + " child raises only its own window");
    Check(DoubleClick(child, native) == null, name + " shields native items underneath");
    var stamp = root.Stamp;
    Hover(-1, false, child);
    Check(store.hoveringStoreUI && root.Stamp == stamp, name + " hover does not raise");
    Hover(0, true, confirm, child);
    Check(root.Stamp == stamp, name + " does not bypass native confirmation");
    root.Visible = false;
    Hover(0, false, child, native);
    Check(root.Stamp == stamp, name + " hidden root not raised");
}
var show = type.GetNestedType("NativePaperShow", BindingFlags.NonPublic)!.GetMethod("Postfix", flags)!;
var guide = new GameObject("ModGuide");
var otherGuide = new GameObject("VanillaGuide");
show.Invoke(null, [new PaperUI(ExpansionMod.Id, guide)]);
show.Invoke(null, [new PaperUI("vanilla", otherGuide)]);
Hover(0, false, guide);
Check(store.hoveringStoreUI && guide.Stamp > 0, "native PaperUI.Show registers own handbook and document");
Hover(0, true, otherGuide, guide);
Check(otherGuide.Stamp == 0 && DoubleClick(otherGuide, guide) != null, "foreign paper is unchanged");
guide.Visible = false;
var builder = new GameObject("Builder");
var window = new CustomUIWindow(builder);
NativeBuilderWindowFocus.Attach(window);
window.Rect.position = new Vector3(128, 87, 20);
window.Rect.canvas = new Canvas { renderMode = RenderMode.ScreenSpaceCamera, worldCamera = new Camera() };
var nextWindow = new CustomUIWindow(new GameObject("Redrawn"));
nextWindow.Rect.parent!.position = new Vector3(0, 0, 100);
NativeBuilderWindowFocus.RestorePosition(nextWindow, NativeBuilderWindowFocus.ScreenPosition(window));
Check(nextWindow.Rect.position == new Vector3(128, 87, 100), "builder redraw preserves screen point on the new canvas plane");
Check(window.IsAlive && builder.Stamp > 0, "builder attaches to native focus on show");
builder.Visible = false;
Check(window.Closes == 1 && !window.IsAlive, "native Escape hide closes builder exactly once");
builder.Visible = true;
builder.Visible = false;
Check(window.Closes == 1, "no repeated close after a stale builder hide");
var manuallyClosed = new GameObject("ManualBuilder");
var manualWindow = new CustomUIWindow(manuallyClosed);
NativeBuilderWindowFocus.Attach(manualWindow);
manualWindow.Close();
manuallyClosed.Visible = false;
Check(manualWindow.Closes == 1, "normal native close does not reenter builder close watcher");
Console.WriteLine($"{checks}/{checks} focus/input boundary checks passed.");
