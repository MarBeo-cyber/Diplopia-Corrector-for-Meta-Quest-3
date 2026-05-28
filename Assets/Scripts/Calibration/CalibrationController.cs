using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace DilopiaCorrector
{
    /// <summary>
    /// Guides the user through a multi-step calibration process to measure
    /// their diplopia type, magnitude, and eye dominance.
    /// 
    /// Calibration steps:
    ///   1. Eye Dominance Test  — determines which eye is dominant
    ///   2. Diplopia Origin Test — binocular vs monocular
    ///   3. Separation Measurement — horizontal/vertical offset in degrees
    ///   4. Torsion Measurement — rotational offset (cyclodiplopia)
    ///   5. Fine Tuning — per-eye micro-adjustments
    ///   6. Validation — confirm correction produces fusion
    /// </summary>
    public class CalibrationController : MonoBehaviour
    {
        [Header("Calibration Targets")]
        [SerializeField] private GameObject dominanceTestTarget;
        [SerializeField] private GameObject separationTestGrid;
        [SerializeField] private GameObject torsionTestLines;
        [SerializeField] private GameObject fusionValidationTarget;

        [Header("Settings")]
        [SerializeField] private float stepTransitionDuration = 1.0f;
        [SerializeField] private int measurementSamples = 5;        // Average over N measurements
        [SerializeField] private float degreePerControllerUnit = 0.5f;

        private CalibrationState currentStep = CalibrationState.Idle;
        private DilopiaProfile workingProfile;
        private Action<CalibrationResult> completionCallback;
        private List<Vector2> offsetSamples = new();
        private List<float> angleSamples = new();
        private DateTime calibrationStartTime;

        // Live preview of correction being applied during calibration
        private CorrectionEngine correctionEngine;

        private void Awake()
        {
            correctionEngine = GetComponent<CorrectionEngine>() 
                ?? FindObjectOfType<CorrectionEngine>();
        }

        public void BeginCalibration(Action<CalibrationResult> callback)
        {
            completionCallback = callback;
            workingProfile = DilopiaProfile.CreateDefault("Utente");
            calibrationStartTime = DateTime.UtcNow;
            offsetSamples.Clear();
            angleSamples.Clear();

            StartCoroutine(RunCalibrationFlow());
        }

        private IEnumerator RunCalibrationFlow()
        {
            // ─── Step 1: Eye Dominance ───────────────────────────────────────────
            SetStep(CalibrationState.EyeDominanceTest);
            DilopiaManager.Instance.uiController?.ShowCalibrationStep(
                "Test occhio dominante",
                "Guarda il bersaglio al centro. Chiudi l'occhio SINISTRO.\n" +
                "Il bersaglio si è spostato? Premi A per Sì, B per No.",
                1, 6
            );
            ShowTarget(dominanceTestTarget);

            bool leftEyeClosed_shifted = false;
            yield return WaitForBinaryInput(result => leftEyeClosed_shifted = result);

            DilopiaManager.Instance.uiController?.ShowCalibrationStep(
                "Test occhio dominante",
                "Ora chiudi l'occhio DESTRO.\n" +
                "Il bersaglio si è spostato? Premi A per Sì, B per No.",
                1, 6
            );

            bool rightEyeClosed_shifted = false;
            yield return WaitForBinaryInput(result => rightEyeClosed_shifted = result);

            // If closing left eye doesn't shift target → left eye is dominant
            workingProfile.DominantEye = !leftEyeClosed_shifted ? EyeDominance.Left :
                                         !rightEyeClosed_shifted ? EyeDominance.Right :
                                         EyeDominance.Ambiguous;

            HideTarget(dominanceTestTarget);

            // ─── Step 2: Binocular vs Monocular ─────────────────────────────────
            SetStep(CalibrationState.OriginTest);
            DilopiaManager.Instance.uiController?.ShowCalibrationStep(
                "Tipo di diplopia",
                "Copri l'occhio SINISTRO con la mano.\n" +
                "Vedi ancora l'immagine doppia? Premi A per Sì, B per No.",
                2, 6
            );

            bool doubleWithLeftCovered = false;
            yield return WaitForBinaryInput(result => doubleWithLeftCovered = result);

            bool doubleWithRightCovered = false;
            if (!doubleWithLeftCovered)
            {
                DilopiaManager.Instance.uiController?.ShowCalibrationStep(
                    "Tipo di diplopia",
                    "Copri l'occhio DESTRO con la mano.\n" +
                    "Vedi ancora l'immagine doppia? Premi A per Sì, B per No.",
                    2, 6
                );
                yield return WaitForBinaryInput(result => doubleWithRightCovered = result);
            }

            if (doubleWithLeftCovered || doubleWithRightCovered)
            {
                workingProfile.Origin = DilopiaOrigin.Monocular;
                workingProfile.MonocularParams.Enabled = true;
                workingProfile.MonocularParams.AffectedEye = doubleWithLeftCovered
                    ? MonocularEye.Left : MonocularEye.Right;
                yield return RunMonocularCalibration();
            }
            else
            {
                workingProfile.Origin = DilopiaOrigin.Binocular;
                yield return RunBinocularCalibration();
            }

            // ─── Step 6: Final Validation ────────────────────────────────────────
            SetStep(CalibrationState.Validation);
            correctionEngine.Activate(workingProfile, OperationMode.Continuous);
            ShowTarget(fusionValidationTarget);

            DilopiaManager.Instance.uiController?.ShowCalibrationStep(
                "Validazione finale",
                "La correzione è applicata. Guarda il bersaglio.\n" +
                "Riesci a vedere un'immagine singola e nitida?\n" +
                "Premi A per Sì (salva) oppure B per No (ricalibra).",
                6, 6
            );

            bool validationPassed = false;
            yield return WaitForBinaryInput(result => validationPassed = result);

            HideTarget(fusionValidationTarget);
            correctionEngine.Deactivate();

            if (!validationPassed)
            {
                // Restart calibration
                completionCallback?.Invoke(new CalibrationResult
                {
                    Success = false,
                    ErrorMessage = "Validazione non superata. Ripeti la calibrazione con aggiustamenti più precisi."
                });
                SetStep(CalibrationState.Idle);
                yield break;
            }

            // ─── Finalize ────────────────────────────────────────────────────────
            workingProfile.IsCalibrated = true;
            workingProfile.LastUpdated = DateTime.UtcNow;

            completionCallback?.Invoke(new CalibrationResult
            {
                Success = true,
                GeneratedProfile = workingProfile,
                CalibrationConfidence = ComputeConfidenceScore(),
                CalibrationDuration = DateTime.UtcNow - calibrationStartTime
            });

            SetStep(CalibrationState.Idle);
        }

        private IEnumerator RunBinocularCalibration()
        {
            // ─── Step 3a: Horizontal Separation ─────────────────────────────────
            SetStep(CalibrationState.HorizontalMeasurement);
            ShowTarget(separationTestGrid);
            offsetSamples.Clear();

            DilopiaManager.Instance.uiController?.ShowCalibrationStep(
                "Misura separazione orizzontale",
                "Guarda la croce centrale. Usa lo stick SINISTRO ←→\n" +
                "per sovrapporre le due immagini orizzontalmente.\n" +
                "Premi A quando le immagini sono allineate orizzontalmente.",
                3, 6
            );

            Vector2 horizontalOffset = Vector2.zero;
            yield return WaitForAxisInput(
                axis => horizontalOffset.x = axis,
                () => CommitOffset(horizontalOffset, ref workingProfile.BinocularOffset)
            );

            // ─── Step 3b: Vertical Separation ────────────────────────────────────
            DilopiaManager.Instance.uiController?.ShowCalibrationStep(
                "Misura separazione verticale",
                "Ora usa lo stick SINISTRO ↑↓\n" +
                "per sovrapporre le due immagini verticalmente.\n" +
                "Premi A quando le immagini sono allineate verticalmente.",
                3, 6
            );

            Vector2 verticalOffset = Vector2.zero;
            yield return WaitForAxisInput(
                axis => verticalOffset.y = axis,
                () => {
                    workingProfile.BinocularOffset.x = horizontalOffset.x;
                    workingProfile.BinocularOffset.y = verticalOffset.y;
                    workingProfile.DilopiaType = ClassifyDilopiaType(workingProfile.BinocularOffset, 0f);
                }
            );

            HideTarget(separationTestGrid);

            // ─── Step 4: Torsional (Cyclo) Measurement ───────────────────────────
            SetStep(CalibrationState.TorsionMeasurement);
            ShowTarget(torsionTestLines);
            angleSamples.Clear();

            DilopiaManager.Instance.uiController?.ShowCalibrationStep(
                "Misura torsione (se presente)",
                "Guarda le linee parallele. Usa lo stick DESTRO ←→\n" +
                "per ruotare una delle linee finché appaiono parallele.\n" +
                "Se le linee sembrano già parallele, premi A senza regolare.",
                4, 6
            );

            float torsionAngle = 0f;
            yield return WaitForAxisInput(
                axis => torsionAngle = axis,
                () => {
                    workingProfile.CycloRotation = torsionAngle;
                    workingProfile.DilopiaType = ClassifyDilopiaType(workingProfile.BinocularOffset, torsionAngle);
                }
            );

            HideTarget(torsionTestLines);

            // ─── Step 5: Fine Tuning ──────────────────────────────────────────────
            SetStep(CalibrationState.FineTuning);
            ShowTarget(fusionValidationTarget);

            // Apply current correction for preview during fine-tuning
            correctionEngine.Activate(workingProfile, OperationMode.Continuous);

            DilopiaManager.Instance.uiController?.ShowCalibrationStep(
                "Regolazione fine",
                "La correzione base è applicata. Usa gli stick per\n" +
                "micro-aggiustamenti finché l'immagine è perfettamente singola.\n" +
                "Premi A quando sei soddisfatto.",
                5, 6
            );

            yield return WaitForFineTuning(
                delta => {
                    workingProfile.BinocularOffset += delta * degreePerControllerUnit * 0.1f;
                    correctionEngine.UpdateCorrection(workingProfile.ToCorrectionData());
                }
            );

            correctionEngine.Deactivate();
            HideTarget(fusionValidationTarget);
        }

        private IEnumerator RunMonocularCalibration()
        {
            SetStep(CalibrationState.MonocularMeasurement);

            DilopiaManager.Instance.uiController?.ShowCalibrationStep(
                "Calibrazione diplopia monoculare",
                "Indica dove appare l'immagine fantasma rispetto alla principale.\n" +
                "Usa lo stick SINISTRO per posizionare il marcatore sull'immagine fantasma.\n" +
                "Premi A per confermare.",
                3, 6
            );

            Vector2 ghostOffset = Vector2.zero;
            yield return WaitForAxisInput(
                axis => ghostOffset = new Vector2(axis, ghostOffset.y),
                () => workingProfile.MonocularParams.GhostOffset = ghostOffset
            );

            workingProfile.MonocularParams.GhostSuppression = 0.7f;
            workingProfile.MonocularParams.EdgeSharpening = 0.4f;
            workingProfile.MonocularParams.ContrastBoost = 0.3f;
            workingProfile.DilopiaType = DilopiaType.Monocular;
        }

        // ── Input Helpers ─────────────────────────────────────────────────────────

        private IEnumerator WaitForBinaryInput(Action<bool> result)
        {
            bool confirmed = false;
            while (!confirmed)
            {
                if (OVRInput.GetDown(OVRInput.Button.One))   // A button
                {
                    result(true);
                    confirmed = true;
                }
                else if (OVRInput.GetDown(OVRInput.Button.Two))  // B button
                {
                    result(false);
                    confirmed = true;
                }
                yield return null;
            }
            yield return new WaitForSeconds(0.3f);
        }

        private IEnumerator WaitForAxisInput(Action<float> onAxisChange, Action onConfirm)
        {
            bool confirmed = false;
            while (!confirmed)
            {
                Vector2 leftStick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick);
                Vector2 rightStick = OVRInput.Get(OVRInput.Axis2D.SecondaryThumbstick);
                float combinedAxis = leftStick.x + leftStick.y + rightStick.x;

                if (Mathf.Abs(combinedAxis) > 0.05f)
                    onAxisChange?.Invoke(combinedAxis * degreePerControllerUnit * Time.deltaTime);

                if (OVRInput.GetDown(OVRInput.Button.One))
                {
                    onConfirm?.Invoke();
                    confirmed = true;
                }
                yield return null;
            }
            yield return new WaitForSeconds(0.3f);
        }

        private IEnumerator WaitForFineTuning(Action<Vector2> onDelta)
        {
            bool confirmed = false;
            while (!confirmed)
            {
                Vector2 leftStick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick);
                if (leftStick.magnitude > 0.05f)
                    onDelta?.Invoke(leftStick);

                if (OVRInput.GetDown(OVRInput.Button.One))
                    confirmed = true;

                yield return null;
            }
        }

        // ── Utilities ─────────────────────────────────────────────────────────────

        private void CommitOffset(Vector2 measured, ref Vector2 target)
        {
            offsetSamples.Add(measured);
            if (offsetSamples.Count >= measurementSamples)
            {
                Vector2 avg = Vector2.zero;
                foreach (var s in offsetSamples) avg += s;
                target = avg / offsetSamples.Count;
                offsetSamples.Clear();
            }
            else
            {
                target = measured;
            }
        }

        private DilopiaType ClassifyDilopiaType(Vector2 offset, float torsion)
        {
            bool hasH = Mathf.Abs(offset.x) > 0.5f;
            bool hasV = Mathf.Abs(offset.y) > 0.5f;
            bool hasT = Mathf.Abs(torsion) > 1.0f;

            if (hasT && !hasH && !hasV) return DilopiaType.Torsional;
            if (hasH && !hasV && !hasT) return DilopiaType.Horizontal;
            if (hasV && !hasH && !hasT) return DilopiaType.Vertical;
            if ((hasH || hasV) && hasT) return DilopiaType.Mixed;
            if (hasH && hasV) return DilopiaType.Oblique;
            return DilopiaType.Horizontal;
        }

        private float ComputeConfidenceScore()
        {
            // Confidence is higher when offset measurements are consistent
            if (offsetSamples.Count == 0) return 0.85f;
            float variance = 0f;
            Vector2 mean = Vector2.zero;
            foreach (var s in offsetSamples) mean += s;
            mean /= offsetSamples.Count;
            foreach (var s in offsetSamples) variance += (s - mean).sqrMagnitude;
            variance /= offsetSamples.Count;
            return Mathf.Clamp01(1f - variance * 0.1f);
        }

        private void SetStep(CalibrationState step)
        {
            currentStep = step;
            Debug.Log($"[Calibration] Step → {step}");
        }

        private void ShowTarget(GameObject target) { if (target) target.SetActive(true); }
        private void HideTarget(GameObject target) { if (target) target.SetActive(false); }
    }

    public enum CalibrationState
    {
        Idle,
        EyeDominanceTest,
        OriginTest,
        HorizontalMeasurement,
        TorsionMeasurement,
        MonocularMeasurement,
        FineTuning,
        Validation
    }
}
