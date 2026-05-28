using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.XR.Management;

namespace DilopiaCorrector
{
    /// <summary>
    /// Handles XR subsystem initialization and passthrough setup for Meta Quest 3.
    /// </summary>
    public static class XRInitializer
    {
        public static async Task<bool> Initialize()
        {
            var xrManager = XRGeneralSettings.Instance?.Manager;
            if (xrManager == null)
            {
                Debug.LogError("[XRInitializer] XRGeneralSettings not configured.");
                return false;
            }

            if (!xrManager.isInitializationComplete)
            {
                xrManager.InitializeLoaderSync();
                await Task.Delay(500); // Allow subsystems to start
            }

            if (xrManager.activeLoader == null)
            {
                Debug.LogError("[XRInitializer] No active XR loader found. " +
                               "Ensure Oculus XR Plugin is installed and configured.");
                return false;
            }

            xrManager.StartSubsystems();

            // Enable Meta Quest 3 Passthrough
            bool passthroughOk = InitializePassthrough();

            Debug.Log($"[XRInitializer] XR Ready. Loader: {xrManager.activeLoader.name}, " +
                      $"Passthrough: {passthroughOk}");
            return true;
        }

        private static bool InitializePassthrough()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!OVRManager.IsPassthroughSupported())
            {
                Debug.LogWarning("[XRInitializer] Passthrough not supported on this device.");
                return false;
            }
            OVRManager.instance.isInsightPassthroughEnabled = true;
            return true;
#else
            Debug.Log("[XRInitializer] Passthrough: Editor mode — simulating.");
            return true;
#endif
        }
    }
}
