using System;
using UnityEngine;
using UnityEngine.XR;
using Unity.XR.CoreUtils;

namespace DilopiaCorrector
{
    /// <summary>
    /// Central manager for the diplopia correction system.
    /// Coordinates calibration, correction modes, and session management.
    /// </summary>
    public class DilopiaManager : MonoBehaviour
    {
        public static DilopiaManager Instance { get; private set; }

        [Header("Subsystem References")]
        [SerializeField] private CalibrationController calibrationController;
        [SerializeField] private CorrectionEngine correctionEngine;
        [SerializeField] private RehabilitationSession rehabilitationSession;
        [SerializeField] private UserProfileManager profileManager;
        [SerializeField] private UIController uiController;

        [Header("XR References")]
        [SerializeField] private XROrigin xrOrigin;
        [SerializeField] private Camera leftEyeCamera;
        [SerializeField] private Camera rightEyeCamera;

        // System state
        public SystemState CurrentState { get; private set; } = SystemState.Initializing;
        public DilopiaProfile ActiveProfile { get; private set; }
        public OperationMode CurrentMode { get; private set; } = OperationMode.None;

        // Events
        public event Action<SystemState> OnStateChanged;
        public event Action<DilopiaProfile> OnProfileLoaded;
        public event Action<OperationMode> OnModeChanged;
        public event Action<CorrectionData> OnCorrectionApplied;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void Start()
        {
            InitializeSystem();
        }

        private async void InitializeSystem()
        {
            Debug.Log("[DilopiaManager] Initializing system...");
            SetState(SystemState.Initializing);

            // Initialize XR
            bool xrReady = await XRInitializer.Initialize();
            if (!xrReady)
            {
                SetState(SystemState.Error);
                uiController?.ShowError("Impossibile inizializzare il visore Meta Quest 3.");
                return;
            }

            // Load user profile if exists
            ActiveProfile = profileManager.LoadProfile();

            if (ActiveProfile != null && ActiveProfile.IsCalibrated)
            {
                Debug.Log($"[DilopiaManager] Profile loaded: {ActiveProfile.ProfileName}");
                SetState(SystemState.Ready);
                OnProfileLoaded?.Invoke(ActiveProfile);
                uiController?.ShowMainMenu();
            }
            else
            {
                // First run: go to calibration
                SetState(SystemState.NeedsCalibration);
                uiController?.ShowWelcomeScreen();
            }
        }

        public void StartCalibration()
        {
            SetState(SystemState.Calibrating);
            calibrationController.BeginCalibration(OnCalibrationComplete);
        }

        private void OnCalibrationComplete(CalibrationResult result)
        {
            if (!result.Success)
            {
                uiController?.ShowError("Calibrazione non completata. Riprova.");
                SetState(SystemState.NeedsCalibration);
                return;
            }

            ActiveProfile = result.GeneratedProfile;
            profileManager.SaveProfile(ActiveProfile);

            Debug.Log($"[DilopiaManager] Calibration complete. Type: {ActiveProfile.DilopiaType}, " +
                      $"Offset: {ActiveProfile.BinocularOffset}, " +
                      $"Angle: {ActiveProfile.DeviationAngle}°");

            SetState(SystemState.Ready);
            uiController?.ShowMainMenu();
        }

        public void StartContinuousMode()
        {
            if (ActiveProfile == null || !ActiveProfile.IsCalibrated)
            {
                StartCalibration();
                return;
            }

            SetMode(OperationMode.Continuous);
            correctionEngine.Activate(ActiveProfile, OperationMode.Continuous);
            SetState(SystemState.Correcting);
            uiController?.ShowCorrectionHUD();
        }

        public void StartRehabilitationMode()
        {
            if (ActiveProfile == null || !ActiveProfile.IsCalibrated)
            {
                StartCalibration();
                return;
            }

            SetMode(OperationMode.Rehabilitation);
            rehabilitationSession.StartSession(ActiveProfile, OnRehabSessionComplete);
            SetState(SystemState.Rehabilitating);
            uiController?.ShowRehabHUD();
        }

        private void OnRehabSessionComplete(RehabSessionResult result)
        {
            profileManager.RecordRehabSession(result);
            correctionEngine.Deactivate();
            SetState(SystemState.Ready);
            uiController?.ShowSessionSummary(result);
        }

        public void StopCorrection()
        {
            correctionEngine.Deactivate();
            rehabilitationSession.StopSession();
            SetMode(OperationMode.None);
            SetState(SystemState.Ready);
            uiController?.ShowMainMenu();
        }

        public void RecalibrateProfile()
        {
            StopCorrection();
            StartCalibration();
        }

        private void SetState(SystemState newState)
        {
            CurrentState = newState;
            OnStateChanged?.Invoke(newState);
            Debug.Log($"[DilopiaManager] State → {newState}");
        }

        private void SetMode(OperationMode mode)
        {
            CurrentMode = mode;
            OnModeChanged?.Invoke(mode);
        }

        private void OnApplicationPause(bool pause)
        {
            if (pause && CurrentState == SystemState.Correcting)
            {
                // Save state but keep correction active
                profileManager.SaveProfile(ActiveProfile);
            }
        }

        private void OnDestroy()
        {
            correctionEngine?.Deactivate();
        }
    }

    public enum SystemState
    {
        Initializing,
        NeedsCalibration,
        Calibrating,
        Ready,
        Correcting,
        Rehabilitating,
        Error
    }

    public enum OperationMode
    {
        None,
        Continuous,
        Rehabilitation
    }
}
