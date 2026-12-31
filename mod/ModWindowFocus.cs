using UnityEngine;

namespace BraindanceExpansion
{
    // Register only this mod's real window roots. The native paper focus stamp owns
    // z-order, cross-family focus and Escape; no competing Canvas or global stack.
    internal sealed class ModWindowFocus : MonoBehaviour
    {
        private static int activeCount;
        internal static bool AnyActive => activeCount > 0;
        internal GameObject? Root => isActiveAndEnabled ? gameObject : null;

        internal static void Register(GameObject root)
        {
            if (root.GetComponent<ModWindowFocus>() == null) root.AddComponent<ModWindowFocus>();
        }

        private void OnEnable() => activeCount++;
        private void OnDisable() => activeCount--;
    }
}
