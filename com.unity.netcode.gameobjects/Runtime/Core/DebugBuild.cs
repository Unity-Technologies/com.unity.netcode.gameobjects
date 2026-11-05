using UnityEngine;

namespace Unity.Netcode
{
    /// <summary>
    /// Whether editor and development build checks are enabled.
    /// </summary>
    /// <remarks>
    /// Before Unity 7000.0, DEBUG is defined in the Editor and in development builds.
    /// From Unity 7000.0, Development Build no longer changes C# compilation, and DEBUG is only defined by the Debug managed code variant.
    /// Guard checks with <c>#if DEBUG || UNITY_7000_0_OR_NEWER</c> and test <see cref="IsEnabled"/> inside the guard.
    /// </remarks>
    internal static class DebugBuild
    {
#if DEBUG
        public static bool IsEnabled => true;
#else
        public static bool IsEnabled => Debug.isDebugBuild;
#endif
    }
}
