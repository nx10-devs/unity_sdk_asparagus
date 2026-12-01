#if UNITY_5_3_OR_NEWER
using NX10.Internal.Runtime;
using UnityEngine;

namespace NX10
{
    /// <summary>
    /// Auto-bootstrapped hidden <see cref="MonoBehaviour"/> host attached to a <c>DontDestroyOnLoad</c>
    /// GameObject (<c>"[NX10SDK]"</c>). Studios never need to add this component to scenes or prefabs.
    /// Every Unity lifecycle callback is strictly wrapped in <c>try/catch</c>.
    /// </summary>
    [DisallowMultipleComponent]
    internal sealed class NX10Behaviour : MonoBehaviour
    {
        private const string HostObjectName = "[NX10SDK]";
        private static NX10Behaviour _instance;

        internal NX10Runtime Runtime { get; private set; }

        internal static NX10Behaviour EnsureCreated(NX10Runtime runtime)
        {
            try
            {
                if (_instance != null)
                {
                    if (_instance.Runtime == null || _instance.Runtime.IsShutdown)
                    {
                        _instance.Runtime = runtime;
                    }
                    return _instance;
                }

                GameObject go = new GameObject(HostObjectName);
                go.hideFlags = HideFlags.HideInHierarchy;
                DontDestroyOnLoad(go);
                NX10Behaviour host = go.AddComponent<NX10Behaviour>();
                host.Runtime = runtime;
                _instance = host;
                return host;
            }
            catch
            {
                return null;
            }
        }

        internal static void ClearInstanceIfMatches(NX10Behaviour host)
        {
            if (_instance == host)
            {
                _instance = null;
            }
        }

        private void Update()
        {
            try
            {
                NX10Runtime rt = Runtime;
                if (rt != null && !rt.IsShutdown)
                {
                    rt.Tick();
                }
            }
            catch
            {
                // Total fault containment: never throw into Unity frame loop.
            }
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            try
            {
                NX10Runtime rt = Runtime;
                if (rt != null && !rt.IsShutdown)
                {
                    rt.OnApplicationPause(pauseStatus);
                }
            }
            catch
            {
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            try
            {
                NX10Runtime rt = Runtime;
                if (rt != null && !rt.IsShutdown)
                {
                    rt.OnApplicationFocus(hasFocus);
                }
            }
            catch
            {
            }
        }

        private void OnApplicationQuit()
        {
            try
            {
                NX10Runtime rt = Runtime;
                if (rt != null && !rt.IsShutdown)
                {
                    rt.OnApplicationQuit();
                }
            }
            catch
            {
            }
        }

        private void OnDestroy()
        {
            try
            {
                NX10Runtime rt = Runtime;
                Runtime = null;
                ClearInstanceIfMatches(this);
                if (rt != null && !rt.IsShutdown)
                {
                    rt.Shutdown();
                }
            }
            catch
            {
            }
        }
    }
}
#endif
