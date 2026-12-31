// Engine/API boundary only. The linked production hooks run against ordered raycast hits.
// Real Unity sorting and game window behavior require the separate native verification.
namespace UnityEngine
{
    internal readonly record struct Vector2(float X, float Y);
    internal readonly record struct Vector3(float X, float Y, float Z);
    internal class Camera;
    internal enum RenderMode { ScreenSpaceOverlay, ScreenSpaceCamera }
    internal sealed class Canvas { internal RenderMode renderMode; internal Camera? worldCamera; }
    internal sealed class RectTransform
    {
        internal Vector3 position;
        internal RectTransform? parent;
        internal Canvas? canvas;
        internal T? GetComponentInParent<T>() where T : class => canvas as T;
    }
    internal static class RectTransformUtility
    {
        internal static Vector2 WorldToScreenPoint(Camera? camera, Vector3 world) => new(world.X, world.Y);
        internal static bool ScreenPointToWorldPointInRectangle(RectTransform parent, Vector2 screen, Camera? camera, out Vector3 point)
        { point = new(screen.X, screen.Y, parent.position.Z); return true; }
    }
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
    internal class MonoBehaviour
    {
        internal GameObject gameObject = null!;
        internal bool isActiveAndEnabled => gameObject.Visible;
    }
    internal sealed class GameObject(string name, Transform? parent = null)
    {
        internal readonly string Name = name;
        internal Transform transform => field ??= new(this, parent);
        private bool visible = true;
        private readonly Dictionary<Type, MonoBehaviour> components = [];
        internal bool Visible
        {
            get => visible;
            set { if (visible == value) return; visible = value; foreach (var component in components.Values) Invoke(component, value ? "OnEnable" : "OnDisable"); }
        }
        internal bool activeSelf => Visible;
        internal T? GetComponent<T>() where T : MonoBehaviour => components.TryGetValue(typeof(T), out var value) ? (T)value : null;
        internal T? GetComponentInParent<T>() where T : MonoBehaviour
        {
            for (Transform? at = transform; at != null; at = at.Parent)
                if (at.gameObject.GetComponent<T>() is T component) return component;
            return null;
        }
        internal T AddComponent<T>() where T : MonoBehaviour, new()
        {
            var value = new T { gameObject = this }; components.Add(typeof(T), value);
            if (Visible) Invoke(value, "OnEnable");
            return value;
        }
        private static void Invoke(MonoBehaviour target, string method) =>
            target.GetType().GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.Invoke(target, null);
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
    internal sealed class HarmonyPatch : Attribute
    {
        internal HarmonyPatch(Type type, string method) {}
        internal HarmonyPatch(Type type, string method, Type[] types) {}
    }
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
internal sealed class PaperUI(string modId, UnityEngine.GameObject root)
{
    internal string ModId = modId;
    internal UnityEngine.GameObject Root = root;
    public PaperUI Show() => this;
}
internal sealed class CustomUIWindow(UnityEngine.GameObject obj)
{
    internal UnityEngine.GameObject root = obj;
    internal bool IsAlive = true;
    internal UnityEngine.RectTransform Rect = new() { parent = new UnityEngine.RectTransform() };
    internal int Closes;
    internal void Close() { IsAlive = false; Closes++; }
}
namespace BraindanceExpansion
{
    internal static class ExpansionMod { internal const string Id = "braindance_expansion"; }
}
