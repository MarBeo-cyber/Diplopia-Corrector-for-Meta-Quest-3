using System;
using System.Collections;
using UnityEngine;

namespace DilopiaCorrector
{
    /// <summary>
    /// Manages timed rehabilitation sessions that train the visual system
    /// to fuse images with progressively less artificial correction.
    ///
    /// Rehabilitation strategy:
    ///   - Start at the user's full calibrated correction
    ///   - Every ReductionIntervalSeconds, reduce correction by ReductionStepSize
    ///   - Monitor fusion quality in real time (eye-tracking convergence proxy)
    ///   - If fusion breaks (user reports double vision), restore and hold
    ///   - Session ends after TargetDurationMinutes or manual stop
    ///   - Progress saved: next session starts from improved baseline
    ///
    /// This approach mirrors prism adaptation therapy used by orthoptists,
    /// but delivered non-invasively in XR.
    /// </summary>
    public class RehabilitationSession : MonoBehaviour
    {
        [Header("Session Parameters")]
        [SerializeField] private float targetDurationMinutes   = 15f;
        [SerializeField] private float reductionIntervalSec    = 120f;  // every 2 min
        [SerializeField] private float reductionStepSize       = 0.05f; // 5% per step
        [SerializeField] private float minCorrectionFloor      = 0.05f; // never go below 5%
        [SerializeField] private float fusionBreakHoldSec      = 30f;   // pause after break

        [Header("Fusion Monitoring")]
        [SerializeField] private bool useFusionProxyMonitor    = true;
        [SerializeField] private float fusionCheckIntervalSec  = 2f;
        [SerializeField] private float convergenceThreshold    = 0.8f;  // OVR eye tracking

        private CorrectionEngine correctionEngine;
        private DilopiaProfile   activeProfile;
        private Action<RehabSessionResult> completionCallback;

        private Coroutine sessionCoroutine;
        private Coroutine fusionMonitorCoroutine;
        private RehabSessionResult currentResult;

        // Real-time metrics
        private float sessionStartTime;
        private float totalFusionTime;
        private float lastFusionCheckTime;
        private bool  inFusion;
        private int   fusionBreakCount;
        private float currentCorrectionLevel;

        public bool IsActive { get; private set; }
        public float ProgressPercent => ComputeProgress();

        // Events for HUD
        public event Action<float> OnCorrectionLevelChanged;
        public event Action<bool>  OnFusionStateChanged;
        public event Action<float> OnSessionProgressChanged;
        public event Action<RehabSessionResult> OnSessionComplete;

        private void Awake()
        {
            correctionEngine = FindObjectOfType<CorrectionEngine>();
        }

        // ── Session Lifecycle ─────────────────────────────────────────────────────

        public void StartSession(DilopiaProfile profile, Action<RehabSessionResult> callback)
        {
            if (IsActive)
            {
                Debug.LogWarning("[RehabSession] Session already active. Stopping previous.");
                StopSession();
            }

            activeProfile    = profile;
            completionCallback = callback;
            currentCorrectionLevel = profile.CorrectionStrength;

            currentResult = new RehabSessionResult
            {
                SessionId             = Guid.NewGuid().ToString(),
                SessionDate           = DateTime.UtcNow,
                StartingCorrectionLevel = currentCorrectionLevel,
                Completed             = false
            };

            IsActive = true;
            sessionStartTime = Time.time;

            // Activate correction engine at profile's current level
            correctionEngine.Activate(profile, OperationMode.Rehabilitation);

            sessionCoroutine       = StartCoroutine(RunSession());
            fusionMonitorCoroutine = StartCoroutine(MonitorFusion());

            Debug.Log($"[RehabSession] Started. Duration: {targetDurationMinutes}min, " +
                      $"Start strength: {currentCorrectionLevel:P0}");
        }

        public void StopSession()
        {
            if (!IsActive) return;

            if (sessionCoroutine       != null) StopCoroutine(sessionCoroutine);
            if (fusionMonitorCoroutine != null) StopCoroutine(fusionMonitorCoroutine);

            FinalizeSession(completed: false);
        }

        // ── Main Session Loop ─────────────────────────────────────────────────────

        private IEnumerator RunSession()
        {
            float sessionDurationSec = targetDurationMinutes * 60f;
            float nextReductionTime  = Time.time + reductionIntervalSec;

            while (Time.time - sessionStartTime < sessionDurationSec)
            {
                float elapsed  = Time.time - sessionStartTime;
                float progress = elapsed / sessionDurationSec;
                OnSessionProgressChanged?.Invoke(progress);

                // Periodic reduction attempt
                if (Time.time >= nextReductionTime)
                {
                    yield return TryReduceCorrection();
                    nextReductionTime = Time.time + reductionIntervalSec;
                }

                // Update HUD every second
                yield return new WaitForSeconds(1f);
            }

            FinalizeSession(completed: true);
        }

        private IEnumerator TryReduceCorrection()
        {
            float newLevel = Mathf.Max(
                currentCorrectionLevel - reductionStepSize,
                minCorrectionFloor
            );

            if (Mathf.Approximately(currentCorrectionLevel, minCorrectionFloor))
            {
                Debug.Log("[RehabSession] Minimum correction reached — holding.");
                yield break;
            }

            Debug.Log($"[RehabSession] Reducing correction: {currentCorrectionLevel:P0} → {newLevel:P0}");

            currentCorrectionLevel = newLevel;
            correctionEngine.SetCorrectionStrength(currentCorrectionLevel);
            OnCorrectionLevelChanged?.Invoke(currentCorrectionLevel);

            // Show UI notification
            DilopiaManager.Instance.uiController?.ShowRehabNotification(
                $"Correzione ridotta al {currentCorrectionLevel:P0}.\n" +
                "Premi A se vedi doppio."
            );

            // Wait to see if user reports double vision (manual override)
            float waitEnd = Time.time + 15f;
            while (Time.time < waitEnd)
            {
                if (OVRInput.GetDown(OVRInput.Button.One))  // A = "double vision!"
                {
                    yield return HandleFusionBreak();
                    yield break;
                }
                yield return null;
            }
        }

        // ── Fusion Monitoring ─────────────────────────────────────────────────────

        private IEnumerator MonitorFusion()
        {
            while (IsActive)
            {
                yield return new WaitForSeconds(fusionCheckIntervalSec);

                if (!useFusionProxyMonitor) continue;

                bool currentlyFused = CheckFusionState();

                if (currentlyFused != inFusion)
                {
                    inFusion = currentlyFused;
                    OnFusionStateChanged?.Invoke(inFusion);

                    if (!inFused)
                    {
                        fusionBreakCount++;
                        Debug.Log($"[RehabSession] Fusion break #{fusionBreakCount} detected.");
                        yield return HandleFusionBreak();
                    }
                }

                if (inFusion)
                    totalFusionTime += fusionCheckIntervalSec;
            }
        }

        private bool CheckFusionState()
        {
            // Proxy metric: use OVR eye tracking to measure convergence distance.
            // If both eyes' gaze rays intersect within expected range → fusing.
            // Falls back to "assume fusing" if eye tracking unavailable.

#if UNITY_ANDROID && !UNITY_EDITOR
            if (!OVREyeGaze.IsSupported) return true;

            var leftGaze  = OVRPlugin.GetNodeState(OVRPlugin.Node.EyeLeft,  OVRPlugin.Step.Render);
            var rightGaze = OVRPlugin.GetNodeState(OVRPlugin.Node.EyeRight, OVRPlugin.Step.Render);

            if (!leftGaze.HasOrientation || !rightGaze.HasOrientation) return true;

            // Approximate vergence angle
            Vector3 leftFwd  = leftGaze.Orientation.FromFlippedZQuatf()  * Vector3.forward;
            Vector3 rightFwd = rightGaze.Orientation.FromFlippedZQuatf() * Vector3.forward;
            float   angle    = Vector3.Angle(leftFwd, rightFwd);

            // Comfortable fusion range: ~2–6° vergence for typical distances
            return angle > 1.5f && angle < 7f;
#else
            return true; // In editor, assume fusing
#endif
        }

        private IEnumerator HandleFusionBreak()
        {
            Debug.Log("[RehabSession] Fusion break — restoring correction partially.");
            fusionBreakCount++;

            // Restore a step
            float restoredLevel = Mathf.Min(
                currentCorrectionLevel + reductionStepSize,
                activeProfile.CorrectionStrength
            );

            currentCorrectionLevel = restoredLevel;
            correctionEngine.SetCorrectionStrength(currentCorrectionLevel);
            OnCorrectionLevelChanged?.Invoke(currentCorrectionLevel);

            DilopiaManager.Instance.uiController?.ShowRehabNotification(
                $"Correzione ripristinata al {currentCorrectionLevel:P0}.\n" +
                "Riposa e concentrati sulla fusione."
            );

            yield return new WaitForSeconds(fusionBreakHoldSec);

            DilopiaManager.Instance.uiController?.HideRehabNotification();
        }

        // ── Finalization ──────────────────────────────────────────────────────────

        private void FinalizeSession(bool completed)
        {
            IsActive = false;

            float sessionDuration = Time.time - sessionStartTime;

            currentResult.Duration              = TimeSpan.FromSeconds(sessionDuration);
            currentResult.EndingCorrectionLevel = currentCorrectionLevel;
            currentResult.FusionSuccessRate     = sessionDuration > 0
                ? totalFusionTime / sessionDuration : 0f;
            currentResult.AverageFusionDuration = fusionBreakCount > 0
                ? totalFusionTime / (fusionBreakCount + 1) : totalFusionTime;
            currentResult.FusionBreakCount      = fusionBreakCount;
            currentResult.Completed             = completed;

            // Update profile: next session starts from improved baseline
            float improvement = activeProfile.CorrectionStrength - currentCorrectionLevel;
            if (improvement > 0 && currentResult.FusionSuccessRate > 0.7f)
            {
                activeProfile.CorrectionStrength = Mathf.Max(
                    currentCorrectionLevel,
                    minCorrectionFloor
                );
                activeProfile.FusionProgressScore += improvement * 100f;
                activeProfile.CurrentRehabReduction = improvement;
            }

            correctionEngine.Deactivate();

            Debug.Log($"[RehabSession] Complete. Duration: {currentResult.Duration.TotalMinutes:F1}min, " +
                      $"Fusion: {currentResult.FusionSuccessRate:P0}, " +
                      $"Breaks: {fusionBreakCount}, " +
                      $"Final correction: {currentCorrectionLevel:P0}");

            OnSessionComplete?.Invoke(currentResult);
            completionCallback?.Invoke(currentResult);
        }

        private float ComputeProgress()
        {
            if (!IsActive) return 0f;
            float elapsed = Time.time - sessionStartTime;
            return Mathf.Clamp01(elapsed / (targetDurationMinutes * 60f));
        }
    }
}
