using System.Collections;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DilopiaCorrector
{
    /// <summary>
    /// Real-time correction engine. Applies per-eye image transformations
    /// using custom shader material on the camera's post-process stack.
    ///
    /// Correction pipeline for binocular diplopia:
    ///   1. Capture left/right eye render textures via passthrough
    ///   2. Apply UV offset (translation) to shift image position
    ///   3. Apply rotation matrix to correct torsional deviation
    ///   4. Apply scale to correct aniseikonia
    ///   5. Blend with correction strength factor (0-1)
    ///   6. Render to display
    ///
    /// For monocular diplopia:
    ///   - Apply ghost suppression mask to secondary image layer
    ///   - Enhance edge sharpness of primary image via unsharp masking
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class CorrectionEngine : MonoBehaviour
    {
        [Header("Shader References")]
        [SerializeField] private Shader binocularCorrectionShader;
        [SerializeField] private Shader monocularCorrectionShader;

        [Header("Passthrough")]
        [SerializeField] private OVRPassthroughLayer passthroughLayer;

        [Header("Performance")]
        [SerializeField] private bool useNativeResolution = true;
        [SerializeField] private float updateRateHz = 72f;   // Match Quest 3 display rate

        private Material leftEyeMat;
        private Material rightEyeMat;
        private Material monocularMat;

        private RenderTexture leftEyeRT;
        private RenderTexture rightEyeRT;

        private CorrectionData currentCorrection;
        private bool isActive = false;
        private OperationMode currentMode;

        private float smoothedStrength = 0f;
        private float targetStrength = 0f;
        private float smoothingTime = 0.3f;

        private void Awake()
        {
            InitializeMaterials();
            InitializeRenderTextures();
        }

        private void InitializeMaterials()
        {
            if (binocularCorrectionShader == null)
                binocularCorrectionShader = Shader.Find("DilopiaCorrector/BinocularCorrection");
            if (monocularCorrectionShader == null)
                monocularCorrectionShader = Shader.Find("DilopiaCorrector/MonocularCorrection");

            if (binocularCorrectionShader)
            {
                leftEyeMat  = new Material(binocularCorrectionShader) { name = "LeftEyeCorrection" };
                rightEyeMat = new Material(binocularCorrectionShader) { name = "RightEyeCorrection" };
            }
            else
            {
                Debug.LogError("[CorrectionEngine] BinocularCorrection shader not found! " +
                               "Ensure shader is in Resources/Shaders/.");
            }

            if (monocularCorrectionShader)
                monocularMat = new Material(monocularCorrectionShader) { name = "MonocularCorrection" };
        }

        private void InitializeRenderTextures()
        {
            var desc = new RenderTextureDescriptor(
                Screen.width / 2, Screen.height,
                RenderTextureFormat.ARGB32, 24
            );
            leftEyeRT  = new RenderTexture(desc) { name = "LeftEyeRT" };
            rightEyeRT = new RenderTexture(desc) { name = "RightEyeRT" };
        }

        // ── Public API ────────────────────────────────────────────────────────────

        public void Activate(DilopiaProfile profile, OperationMode mode)
        {
            currentCorrection = profile.ToCorrectionData();
            currentMode = mode;
            targetStrength = profile.CorrectionStrength;
            smoothingTime = profile.TransitionSmoothness;
            isActive = true;

            ApplyCorrectionToMaterials(currentCorrection);
            StartCoroutine(SmoothStrengthActivation());

            Debug.Log($"[CorrectionEngine] Activated — Mode: {mode}, " +
                      $"Origin: {currentCorrection.Origin}, " +
                      $"Strength: {targetStrength:F2}");
        }

        public void Deactivate()
        {
            StartCoroutine(SmoothStrengthDeactivation());
        }

        public void UpdateCorrection(CorrectionData newData)
        {
            currentCorrection = newData;
            ApplyCorrectionToMaterials(newData);
        }

        public void SetCorrectionStrength(float strength)
        {
            targetStrength = Mathf.Clamp01(strength);
        }

        // ── Shader Parameter Update ───────────────────────────────────────────────

        private void ApplyCorrectionToMaterials(CorrectionData data)
        {
            if (data.Origin == DilopiaOrigin.Binocular)
                ApplyBinocularCorrection(data);
            else
                ApplyMonocularCorrection(data);
        }

        private void ApplyBinocularCorrection(CorrectionData data)
        {
            if (leftEyeMat == null || rightEyeMat == null) return;

            // Convert degree offsets to UV space (assuming 90° FOV → 1 degree ≈ 0.011 UV units)
            const float degToUV = 1f / 90f;

            Vector2 leftUVOffset  = data.LeftEyeOffset  * degToUV;
            Vector2 rightUVOffset = data.RightEyeOffset * degToUV;

            // Left eye material
            leftEyeMat.SetVector("_UVOffset", new Vector4(leftUVOffset.x, leftUVOffset.y, 0, 0));
            leftEyeMat.SetFloat("_RotationAngle", data.LeftEyeRotation * Mathf.Deg2Rad);
            leftEyeMat.SetVector("_Scale", new Vector4(data.LeftEyeScale.x, data.LeftEyeScale.y, 1, 1));
            leftEyeMat.SetFloat("_CorrectionStrength", smoothedStrength);

            // Right eye material
            rightEyeMat.SetVector("_UVOffset", new Vector4(rightUVOffset.x, rightUVOffset.y, 0, 0));
            rightEyeMat.SetFloat("_RotationAngle", data.RightEyeRotation * Mathf.Deg2Rad);
            rightEyeMat.SetVector("_Scale", new Vector4(data.RightEyeScale.x, data.RightEyeScale.y, 1, 1));
            rightEyeMat.SetFloat("_CorrectionStrength", smoothedStrength);
        }

        private void ApplyMonocularCorrection(CorrectionData data)
        {
            if (monocularMat == null) return;

            var mp = data.MonocularParams;
            monocularMat.SetInt("_AffectedEye", (int)mp.AffectedEye);
            monocularMat.SetFloat("_GhostSuppression", mp.GhostSuppression * smoothedStrength);
            monocularMat.SetFloat("_EdgeSharpening", mp.EdgeSharpening);
            monocularMat.SetFloat("_ContrastBoost", mp.ContrastBoost);
            monocularMat.SetVector("_GhostOffset", new Vector4(mp.GhostOffset.x, mp.GhostOffset.y, 0, 0));
            monocularMat.SetFloat("_CorrectionStrength", smoothedStrength);
        }

        // ── Render Hooks ──────────────────────────────────────────────────────────

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (!isActive || currentCorrection == null)
            {
                Graphics.Blit(source, destination);
                return;
            }

            // Determine which eye is rendering (Quest 3 renders eyes sequentially)
            int eyeIndex = (int)Camera.current.stereoActiveEye;
            Material eyeMat = eyeIndex == 0 ? leftEyeMat : rightEyeMat;

            if (currentCorrection.Origin == DilopiaOrigin.Monocular)
            {
                bool isAffectedEye = (int)currentCorrection.MonocularParams.AffectedEye == eyeIndex;
                Graphics.Blit(source, destination, isAffectedEye ? monocularMat : null);
            }
            else
            {
                if (eyeMat != null)
                    Graphics.Blit(source, destination, eyeMat);
                else
                    Graphics.Blit(source, destination);
            }
        }

        // ── Smooth Transitions ────────────────────────────────────────────────────

        private IEnumerator SmoothStrengthActivation()
        {
            float elapsed = 0f;
            float startStrength = smoothedStrength;

            while (elapsed < smoothingTime)
            {
                elapsed += Time.deltaTime;
                smoothedStrength = Mathf.Lerp(startStrength, targetStrength, elapsed / smoothingTime);
                UpdateMaterialStrength();
                yield return null;
            }
            smoothedStrength = targetStrength;
            UpdateMaterialStrength();
        }

        private IEnumerator SmoothStrengthDeactivation()
        {
            float elapsed = 0f;
            float startStrength = smoothedStrength;

            while (elapsed < smoothingTime)
            {
                elapsed += Time.deltaTime;
                smoothedStrength = Mathf.Lerp(startStrength, 0f, elapsed / smoothingTime);
                UpdateMaterialStrength();
                yield return null;
            }

            smoothedStrength = 0f;
            isActive = false;
            UpdateMaterialStrength();
        }

        private void UpdateMaterialStrength()
        {
            if (leftEyeMat)  leftEyeMat.SetFloat("_CorrectionStrength", smoothedStrength);
            if (rightEyeMat) rightEyeMat.SetFloat("_CorrectionStrength", smoothedStrength);
            if (monocularMat) monocularMat.SetFloat("_CorrectionStrength", smoothedStrength);
        }

        private void Update()
        {
            if (!isActive) return;

            // Adaptive: if correction strength should change (rehab mode), lerp smoothly
            if (!Mathf.Approximately(smoothedStrength, targetStrength))
            {
                smoothedStrength = Mathf.MoveTowards(
                    smoothedStrength, targetStrength, Time.deltaTime / smoothingTime
                );
                UpdateMaterialStrength();
            }
        }

        private void OnDestroy()
        {
            if (leftEyeRT)  leftEyeRT.Release();
            if (rightEyeRT) rightEyeRT.Release();
            if (leftEyeMat)  Destroy(leftEyeMat);
            if (rightEyeMat) Destroy(rightEyeMat);
            if (monocularMat) Destroy(monocularMat);
        }
    }
}
