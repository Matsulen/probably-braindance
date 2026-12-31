// Engine/API boundary only. The linked production hooks run against ordered raycast hits.
// Real Unity sorting and game window behavior require the separate native verification.
namespace UnityEngine
{
    internal readonly struct Vector2;
    internal sealed class Transform(GameObject owner, Transform? parent)
    {
        internal readonly GameObject gameObject = owner;
        internal Transform? Parent = parent;
        internal bool IsChildOf(Transform candidate)
        {
            for (Transform? at = this; at != null; at = at.Parent)
                if (ReferenceEquals(at, candidate)) return true;
            return false;
        }
    }
    internal sealed class GameObject(string name, Transform? parent = null)
    {
        internal readonly string Name = name;
        internal Transform transform => field ??= new(this, parent);
        internal bool Visible = true;
        internal long Stamp;
    }
    internal static class Input
    {
        internal static Vector2 mousePosition => default;
        internal static int Down = -1;
        internal static bool GetMouseButtonDown(int button) => Down == button;
    }
}
namespace UnityEngine.EventSystems
{
    using UnityEngine;
    internal sealed class PointerEventData(EventSystem events)
    {
        internal readonly EventSystem Events = events;
        internal Vector2 position;
    }
    internal struct RaycastResult(GameObject? hit) { internal GameObject? gameObject = hit; }
    internal sealed class EventSystem
    {
        internal static EventSystem? current;
        internal GameObject?[] Hits = [];
        internal int Calls;
        internal void RaycastAll(PointerEventData data, List<RaycastResult> output)
        {
            if (!ReferenceEquals(data.Events, this)) throw new InvalidOperationException();
            Calls++;
            output.AddRange(Hits.Select(hit => new RaycastResult(hit)));
        }
    }
}
namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class HarmonyPatch(Type type, string method) : Attribute
    { internal Type Type = type; internal string Method = method; }
}
internal sealed class StoreUIManager
{
    internal bool hoveringStoreUI;
    public void CheckRaycast() { }
}
internal sealed class TreeNodeRender;
internal sealed class CustomEventHandler;
internal static class PaperPanelFocusStamp
{
    internal static long Clock;
    internal static int Bumps;
    internal static void BumpPanel(UnityEngine.GameObject panel) { panel.Stamp = ++Clock; Bumps++; }
}
namespace BraindanceExpansion
{
    internal static class EditorPanel
    {
        internal static UnityEngine.GameObject? Root;
        internal static UnityEngine.GameObject? InputRoot => Root?.Visible == true ? Root : null;
    }
}
