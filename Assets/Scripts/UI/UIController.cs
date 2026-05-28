using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace DilopiaCorrector
{
    /// <summary>
    /// Controls all UI panels: welcome, calibration wizard, main menu,
    /// correction HUD, rehabilitation HUD, session summary, error screens.
    ///
    /// All UI is rendered in world-space canvas at ~1.5m in front of the user
    /// for comfortable Quest 3 reading distance.
    /// </summary>
    public class UIController : MonoBehaviour
    {
        [Header("Panels")]
        [SerializeField] private GameObject welcomePanel;
        [SerializeField] private GameObject calibrationPanel;
        [SerializeField] private GameObject mainMenuPanel;
        [SerializeField] private GameObject correctionHUDPanel;
        [SerializeField] private GameObject rehabHUDPanel;
        [SerializeField] private GameObject sessionSummaryPanel;
        [SerializeField] private GameObject errorPanel;
        [SerializeField] private GameObject rehabNotificationPanel;

        [Header("Calibration UI")]
        [SerializeField] private TextMeshProUGUI calibStepTitle;
        [SerializeField] private TextMeshProUGUI calibStepInstructions;
        [SerializeField] private TextMeshProUGUI calibStepCounter;
        [SerializeField] private Slider calibProgressBar;
        [SerializeField] private Image[] calibStepDots;

        [Header("Correction HUD")]
        [SerializeField] private TextMeshProUGUI hudStatusText;
        [SerializeField] private TextMeshProUGUI hudCorrectionTypeText;
        [SerializeField] private GameObject hudActiveIndicator;
        [SerializeField] private Button hudStopButton;
        [SerializeField] private Button hudRecalibrateButton;

        [Header("Rehabilitation HUD")]
        [SerializeField] private Slider rehabProgressBar;
        [SerializeField] private TextMeshProUGUI rehabCorrectionLevelText;
        [SerializeField] private TextMeshProUGUI rehabFusionStatusText;
        [SerializeField] private TextMeshProUGUI rehabTimeRemainingText;
        [SerializeField] private Image fusionIndicatorDot;
        [SerializeField] private Button rehabStopButton;

        [Header("Session Summary")]
        [SerializeField] private TextMeshProUGUI summaryDurationText;
        [SerializeField] private TextMeshProUGUI summaryFusionRateText;
        [SerializeField] private TextMeshProUGUI summaryImprovementText;
        [SerializeField] private TextMeshProUGUI summaryBreaksText;
        [SerializeField] private Slider summaryProgressBar;
        [SerializeField] private Button summaryContinueButton;

        [Header("Notification")]
        [SerializeField] private TextMeshProUGUI notificationText;
        [SerializeField] private CanvasGroup     notificationCanvasGroup;

        [Header("Error")]
        [SerializeField] private TextMeshProUGUI errorText;
        [SerializeField] private Button          errorRetryButton;

        [Header("World-Space Canvas")]
        [SerializeField] private Canvas   worldCanvas;
        [SerializeField] private float    canvasDistance = 1.5f;
        [SerializeField] private float    canvasWidth    = 0.6f;   // metres

        private Coroutine notificationCoroutine;
        private float rehabStartTime;

        private void Awake()
        {
            // Bind button callbacks
            if (hudStopButton)          hudStopButton.onClick.AddListener(OnStopPressed);
            if (hudRecalibrateButton)   hudRecalibrateButton.onClick.AddListener(OnRecalibratePressed);
            if (rehabStopButton)        rehabStopButton.onClick.AddListener(OnStopPressed);
            if (summaryContinueButton)  summaryContinueButton.onClick.AddListener(OnSummaryContinuePressed);
            if (errorRetryButton)       errorRetryButton.onClick.AddListener(OnErrorRetryPressed);

            // Subscribe to manager events
            if (DilopiaManager.Instance != null)
            {
                DilopiaManager.Instance.OnStateChanged += OnSystemStateChanged;
            }

            HideAllPanels();
        }

        private void Start()
        {
            PositionCanvas();
        }

        // ── Canvas Positioning ────────────────────────────────────────────────────

        private void PositionCanvas()
        {
            if (worldCanvas == null) return;
            worldCanvas.renderMode = RenderMode.WorldSpace;

            var rt = worldCanvas.GetComponent<RectTransform>();
            if (rt == null) return;

            // Scale: 1 unit = 1 metre, canvas at canvasDistance in front
            float scale = canvasWidth / rt.rect.width;
            rt.localScale = Vector3.one * scale;

            // Position in front of the camera at startup
            var cam = Camera.main;
            if (cam != null)
            {
                worldCanvas.transform.position =
                    cam.transform.position + cam.transform.forward * canvasDistance;
                worldCanvas.transform.rotation =
                    Quaternion.LookRotation(worldCanvas.transform.position - cam.transform.position);
            }
        }

        private void LateUpdate()
        {
            // Gently follow the user's gaze direction (lazy follow)
            if (worldCanvas == null || !worldCanvas.gameObject.activeSelf) return;

            var cam = Camera.main;
            if (cam == null) return;

            Vector3 targetPos = cam.transform.position +
                                cam.transform.forward * canvasDistance +
                                cam.transform.up * -0.05f;  // Slightly below eye level

            worldCanvas.transform.position = Vector3.Lerp(
                worldCanvas.transform.position, targetPos, Time.deltaTime * 2f
            );

            Quaternion targetRot = Quaternion.LookRotation(
                worldCanvas.transform.position - cam.transform.position
            );
            worldCanvas.transform.rotation = Quaternion.Slerp(
                worldCanvas.transform.rotation, targetRot, Time.deltaTime * 3f
            );
        }

        // ── Panel Management ──────────────────────────────────────────────────────

        private void HideAllPanels()
        {
            SetActive(welcomePanel,           false);
            SetActive(calibrationPanel,       false);
            SetActive(mainMenuPanel,          false);
            SetActive(correctionHUDPanel,     false);
            SetActive(rehabHUDPanel,          false);
            SetActive(sessionSummaryPanel,    false);
            SetActive(errorPanel,             false);
            SetActive(rehabNotificationPanel, false);
        }

        public void ShowWelcomeScreen()
        {
            HideAllPanels();
            SetActive(welcomePanel, true);
        }

        public void ShowMainMenu()
        {
            HideAllPanels();
            SetActive(mainMenuPanel, true);

            // Display statistics on menu
            var stats = DilopiaManager.Instance?.profileManager?.ComputeStatistics();
            if (stats != null && hudStatusText != null)
            {
                hudStatusText.text = $"Sessioni: {stats.TotalSessions} | " +
                                     $"Miglioramento: {stats.ImprovementPercent:F0}%";
            }
        }

        public void ShowCalibrationStep(string title, string instructions, int step, int totalSteps)
        {
            SetActive(calibrationPanel, true);
            SetActive(mainMenuPanel,    false);

            if (calibStepTitle)        calibStepTitle.text        = title;
            if (calibStepInstructions) calibStepInstructions.text = instructions;
            if (calibStepCounter)      calibStepCounter.text      = $"Passo {step} di {totalSteps}";
            if (calibProgressBar)      calibProgressBar.value     = (float)(step - 1) / (totalSteps - 1);

            // Update step dots
            if (calibStepDots != null)
            {
                for (int i = 0; i < calibStepDots.Length; i++)
                    if (calibStepDots[i] != null)
                        calibStepDots[i].color = i < step ? Color.white : new Color(1,1,1,0.3f);
            }
        }

        public void ShowCorrectionHUD()
        {
            HideAllPanels();
            SetActive(correctionHUDPanel, true);

            var profile = DilopiaManager.Instance?.ActiveProfile;
            if (profile != null)
            {
                if (hudCorrectionTypeText)
                    hudCorrectionTypeText.text = $"Correzione attiva — {profile.DilopiaType} " +
                                                 $"({profile.Origin})";
                if (hudStatusText)
                    hudStatusText.text = $"Forza: {profile.CorrectionStrength:P0}";
            }

            SetActive(hudActiveIndicator, true);
            StartCoroutine(PulseActiveIndicator());
        }

        public void ShowRehabHUD()
        {
            HideAllPanels();
            SetActive(rehabHUDPanel, true);
            rehabStartTime = Time.time;
            StartCoroutine(UpdateRehabHUD());
        }

        public void ShowSessionSummary(RehabSessionResult result)
        {
            HideAllPanels();
            SetActive(sessionSummaryPanel, true);

            if (summaryDurationText)
                summaryDurationText.text = $"{result.Duration.TotalMinutes:F0} minuti";
            if (summaryFusionRateText)
                summaryFusionRateText.text = $"{result.FusionSuccessRate:P0}";
            if (summaryBreaksText)
                summaryBreaksText.text = result.FusionBreakCount.ToString();

            float improvement = (1f - result.EndingCorrectionLevel) -
                                (1f - result.StartingCorrectionLevel);
            if (summaryImprovementText)
                summaryImprovementText.text = improvement > 0
                    ? $"+{improvement:P0} riduzione correzione!"
                    : "Nessun cambiamento — continua le sessioni.";

            if (summaryProgressBar)
                summaryProgressBar.value = 1f - result.EndingCorrectionLevel;
        }

        public void ShowError(string message)
        {
            HideAllPanels();
            SetActive(errorPanel, true);
            if (errorText) errorText.text = message;
        }

        public void ShowRehabNotification(string message)
        {
            if (notificationCoroutine != null) StopCoroutine(notificationCoroutine);
            notificationCoroutine = StartCoroutine(ShowNotificationCoroutine(message, 10f));
        }

        public void HideRehabNotification()
        {
            if (notificationCoroutine != null) StopCoroutine(notificationCoroutine);
            SetActive(rehabNotificationPanel, false);
        }

        // ── Coroutines ────────────────────────────────────────────────────────────

        private IEnumerator ShowNotificationCoroutine(string message, float duration)
        {
            SetActive(rehabNotificationPanel, true);
            if (notificationText) notificationText.text = message;

            if (notificationCanvasGroup != null)
            {
                notificationCanvasGroup.alpha = 0f;
                float fadeIn = 0.4f;
                float t = 0f;
                while (t < fadeIn) { t += Time.deltaTime; notificationCanvasGroup.alpha = t / fadeIn; yield return null; }
                notificationCanvasGroup.alpha = 1f;

                yield return new WaitForSeconds(duration - fadeIn * 2);

                t = 0f;
                while (t < fadeIn) { t += Time.deltaTime; notificationCanvasGroup.alpha = 1f - t / fadeIn; yield return null; }
            }
            else
            {
                yield return new WaitForSeconds(duration);
            }

            SetActive(rehabNotificationPanel, false);
        }

        private IEnumerator UpdateRehabHUD()
        {
            var session = FindObjectOfType<RehabilitationSession>();
            float targetMin = 15f;

            while (rehabHUDPanel.activeSelf)
            {
                float elapsed = Time.time - rehabStartTime;
                float remaining = Mathf.Max(0, targetMin * 60f - elapsed);

                if (rehabTimeRemainingText)
                    rehabTimeRemainingText.text =
                        $"{Mathf.FloorToInt(remaining / 60):00}:{Mathf.FloorToInt(remaining % 60):00}";

                if (session != null && rehabProgressBar)
                    rehabProgressBar.value = session.ProgressPercent;

                yield return new WaitForSeconds(0.5f);
            }
        }

        private IEnumerator PulseActiveIndicator()
        {
            if (hudActiveIndicator == null) yield break;
            var img = hudActiveIndicator.GetComponent<Image>();
            if (img == null) yield break;

            while (correctionHUDPanel.activeSelf)
            {
                float t = Mathf.PingPong(Time.time * 1.5f, 1f);
                img.color = Color.Lerp(new Color(0.2f, 0.9f, 0.3f, 0.4f),
                                       new Color(0.2f, 0.9f, 0.3f, 1.0f), t);
                yield return null;
            }
        }

        // ── Button Handlers ───────────────────────────────────────────────────────

        private void OnStopPressed()             => DilopiaManager.Instance?.StopCorrection();
        private void OnRecalibratePressed()      => DilopiaManager.Instance?.RecalibrateProfile();
        private void OnSummaryContinuePressed()  => ShowMainMenu();
        private void OnErrorRetryPressed()       => DilopiaManager.Instance?.StartCalibration();

        // ── System State Listener ─────────────────────────────────────────────────

        private void OnSystemStateChanged(SystemState state)
        {
            switch (state)
            {
                case SystemState.NeedsCalibration: ShowWelcomeScreen(); break;
                case SystemState.Ready:            ShowMainMenu();      break;
                case SystemState.Error:            break;               // error shown separately
            }
        }

        // ── Rehab Fusion Feedback ─────────────────────────────────────────────────

        public void UpdateFusionIndicator(bool fused)
        {
            if (fusionIndicatorDot == null) return;
            fusionIndicatorDot.color = fused
                ? new Color(0.2f, 0.9f, 0.3f)
                : new Color(0.9f, 0.3f, 0.2f);

            if (rehabFusionStatusText)
                rehabFusionStatusText.text = fused ? "Fusione OK ✓" : "Doppia visione ✗";
        }

        public void UpdateRehabCorrectionLevel(float level)
        {
            if (rehabCorrectionLevelText)
                rehabCorrectionLevelText.text = $"Correzione: {level:P0}";
        }

        // ── Helpers ───────────────────────────────────────────────────────────────

        private static void SetActive(GameObject go, bool active)
        {
            if (go != null) go.SetActive(active);
        }
    }
}
