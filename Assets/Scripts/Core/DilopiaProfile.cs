using System;
using System.Collections.Generic;
using UnityEngine;

namespace DilopiaCorrector
{
    /// <summary>
    /// Complete user profile containing calibration data and history.
    /// Serializable for local persistence.
    /// </summary>
    [Serializable]
    public class DilopiaProfile
    {
        public string ProfileId;
        public string ProfileName;
        public DateTime CreatedAt;
        public DateTime LastUpdated;
        public bool IsCalibrated;

        // Diplopia classification
        public DilopiaType DilopiaType;
        public DilopiaOrigin Origin;         // Binocular or Monocular

        // Binocular correction parameters (primary)
        public Vector2 BinocularOffset;     // X = horizontal shift, Y = vertical shift (degrees)
        public float DeviationAngle;        // Rotation correction (degrees)
        public float CycloRotation;         // Torsional deviation (cyclodiplopia)
        public EyeDominance DominantEye;

        // Per-eye correction refinement
        public EyeCorrectionParams LeftEyeParams;
        public EyeCorrectionParams RightEyeParams;

        // Monocular correction parameters (ghost image suppression)
        public MonocularCorrectionParams MonocularParams;

        // Adaptive settings
        public float CorrectionStrength;        // 0.0 - 1.0 (1.0 = full correction)
        public float TransitionSmoothness;      // Seconds to blend between states
        public bool AdaptiveStrengthEnabled;    // Auto-reduce when brain adapts

        // Rehabilitation tracking
        public List<RehabSessionResult> RehabHistory = new();
        public float FusionProgressScore;       // 0-100, increases as rehab progresses
        public float CurrentRehabReduction;     // How much correction is reduced in rehab mode

        public static DilopiaProfile CreateDefault(string name)
        {
            return new DilopiaProfile
            {
                ProfileId = Guid.NewGuid().ToString(),
                ProfileName = name,
                CreatedAt = DateTime.UtcNow,
                LastUpdated = DateTime.UtcNow,
                IsCalibrated = false,
                DilopiaType = DilopiaType.Unknown,
                Origin = DilopiaOrigin.Binocular,
                BinocularOffset = Vector2.zero,
                DeviationAngle = 0f,
                CycloRotation = 0f,
                DominantEye = EyeDominance.Right,
                LeftEyeParams = EyeCorrectionParams.Default,
                RightEyeParams = EyeCorrectionParams.Default,
                MonocularParams = MonocularCorrectionParams.Default,
                CorrectionStrength = 1.0f,
                TransitionSmoothness = 0.3f,
                AdaptiveStrengthEnabled = true,
                FusionProgressScore = 0f,
                CurrentRehabReduction = 0f
            };
        }

        public CorrectionData ToCorrectionData()
        {
            return new CorrectionData
            {
                LeftEyeOffset = ComputeLeftEyeOffset(),
                RightEyeOffset = ComputeRightEyeOffset(),
                LeftEyeRotation = LeftEyeParams.RotationCorrection + (CycloRotation * 0.5f),
                RightEyeRotation = RightEyeParams.RotationCorrection - (CycloRotation * 0.5f),
                LeftEyeScale = LeftEyeParams.ScaleCorrection,
                RightEyeScale = RightEyeParams.ScaleCorrection,
                MonocularParams = MonocularParams,
                CorrectionStrength = CorrectionStrength,
                Origin = Origin
            };
        }

        private Vector2 ComputeLeftEyeOffset()
        {
            Vector2 baseOffset = -BinocularOffset * 0.5f;
            return baseOffset + LeftEyeParams.PositionOffset;
        }

        private Vector2 ComputeRightEyeOffset()
        {
            Vector2 baseOffset = BinocularOffset * 0.5f;
            return baseOffset + RightEyeParams.PositionOffset;
        }
    }

    [Serializable]
    public class EyeCorrectionParams
    {
        public Vector2 PositionOffset;      // Fine-tuning per eye (degrees)
        public float RotationCorrection;    // Per-eye torsion fix
        public Vector2 ScaleCorrection;     // For aniseikonia (unequal image sizes)
        public float PrismEquivalent;       // Diopters of prism being simulated

        public static EyeCorrectionParams Default => new()
        {
            PositionOffset = Vector2.zero,
            RotationCorrection = 0f,
            ScaleCorrection = Vector2.one,
            PrismEquivalent = 0f
        };
    }

    [Serializable]
    public class MonocularCorrectionParams
    {
        public bool Enabled;
        public float GhostSuppression;     // 0-1: blend factor to fade ghost image
        public float EdgeSharpening;       // Sharpen primary image to compensate blur
        public float ContrastBoost;        // Increase contrast of primary image
        public Vector2 GhostOffset;        // Where the ghost appears relative to primary
        public MonocularEye AffectedEye;

        public static MonocularCorrectionParams Default => new()
        {
            Enabled = false,
            GhostSuppression = 0f,
            EdgeSharpening = 0f,
            ContrastBoost = 0f,
            GhostOffset = Vector2.zero,
            AffectedEye = MonocularEye.Left
        };
    }

    [Serializable]
    public class CorrectionData
    {
        public Vector2 LeftEyeOffset;
        public Vector2 RightEyeOffset;
        public float LeftEyeRotation;
        public float RightEyeRotation;
        public Vector2 LeftEyeScale;
        public Vector2 RightEyeScale;
        public MonocularCorrectionParams MonocularParams;
        public float CorrectionStrength;
        public DilopiaOrigin Origin;
    }

    [Serializable]
    public class CalibrationResult
    {
        public bool Success;
        public string ErrorMessage;
        public DilopiaProfile GeneratedProfile;
        public float CalibrationConfidence;    // 0-1
        public TimeSpan CalibrationDuration;
    }

    [Serializable]
    public class RehabSessionResult
    {
        public string SessionId;
        public DateTime SessionDate;
        public TimeSpan Duration;
        public float StartingCorrectionLevel;
        public float EndingCorrectionLevel;
        public float FusionSuccessRate;        // % of time user achieved fusion
        public float AverageFusionDuration;    // Seconds of sustained fusion
        public int FusionBreakCount;
        public bool Completed;
        public string Notes;
    }

    public enum DilopiaType
    {
        Unknown,
        Horizontal,         // Left-right image separation
        Vertical,           // Up-down image separation
        Oblique,            // Diagonal separation
        Torsional,          // One image is rotated relative to other (cyclodiplopia)
        Mixed,              // Combination of the above
        Monocular           // Ghost image in single eye
    }

    public enum DilopiaOrigin
    {
        Binocular,          // Two eyes not aligning — most common
        Monocular           // Problem within a single eye
    }

    public enum EyeDominance
    {
        Left,
        Right,
        Ambiguous
    }

    public enum MonocularEye
    {
        Left,
        Right
    }
}
