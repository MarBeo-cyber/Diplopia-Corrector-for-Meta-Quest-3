using System;
using System.IO;
using UnityEngine;
using System.Security.Cryptography;
using System.Text;

namespace DilopiaCorrector
{
    /// <summary>
    /// Handles serialization and secure local persistence of DilopiaProfile.
    /// Storage: Android internal storage (Quest 3), AES-256 encrypted JSON.
    /// Profile is never transmitted over network; stays on-device only.
    /// </summary>
    public class UserProfileManager : MonoBehaviour
    {
        private const string PROFILE_FILENAME   = "diplopia_profile.enc";
        private const string SESSIONS_FILENAME  = "rehab_sessions.enc";
        private const int    AES_KEY_SIZE       = 256;
        private const int    MAX_SESSION_HISTORY = 90;  // 90 days rolling window

        private string profilePath;
        private string sessionsPath;

        // Derived from device ID — no user password needed
        private byte[] encryptionKey;
        private byte[] encryptionIV;

        private void Awake()
        {
            string dataDir = Application.persistentDataPath;
            profilePath  = Path.Combine(dataDir, PROFILE_FILENAME);
            sessionsPath = Path.Combine(dataDir, SESSIONS_FILENAME);

            DeriveEncryptionKey();
        }

        // ── Key Derivation ────────────────────────────────────────────────────────

        private void DeriveEncryptionKey()
        {
            // Use device unique ID as passphrase — consistent per device, no user input
            string deviceId   = SystemInfo.deviceUniqueIdentifier;
            string salt       = "DilopiaCorrector_v1_" + SystemInfo.deviceModel;
            byte[] saltBytes  = Encoding.UTF8.GetBytes(salt);

            using var deriv = new Rfc2898DeriveBytes(deviceId, saltBytes, 10000, HashAlgorithmName.SHA256);
            encryptionKey = deriv.GetBytes(32);  // 256-bit key
            encryptionIV  = deriv.GetBytes(16);  // 128-bit IV
        }

        // ── Profile CRUD ──────────────────────────────────────────────────────────

        public DilopiaProfile LoadProfile()
        {
            if (!File.Exists(profilePath))
            {
                Debug.Log("[ProfileManager] No profile found — first run.");
                return null;
            }

            try
            {
                string encrypted = File.ReadAllText(profilePath);
                string json      = DecryptString(encrypted);
                var profile      = JsonUtility.FromJson<DilopiaProfile>(json);

                Debug.Log($"[ProfileManager] Profile loaded: {profile.ProfileName}, " +
                          $"Calibrated: {profile.IsCalibrated}");
                return profile;
            }
            catch (Exception e)
            {
                Debug.LogError($"[ProfileManager] Failed to load profile: {e.Message}");
                return null;
            }
        }

        public bool SaveProfile(DilopiaProfile profile)
        {
            if (profile == null) return false;

            try
            {
                profile.LastUpdated = DateTime.UtcNow;
                string json      = JsonUtility.ToJson(profile, prettyPrint: false);
                string encrypted = EncryptString(json);
                File.WriteAllText(profilePath, encrypted);

                Debug.Log($"[ProfileManager] Profile saved: {profile.ProfileName}");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[ProfileManager] Failed to save profile: {e.Message}");
                return false;
            }
        }

        public bool DeleteProfile()
        {
            try
            {
                if (File.Exists(profilePath))  File.Delete(profilePath);
                if (File.Exists(sessionsPath)) File.Delete(sessionsPath);
                Debug.Log("[ProfileManager] Profile deleted.");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[ProfileManager] Delete failed: {e.Message}");
                return false;
            }
        }

        // ── Rehabilitation History ────────────────────────────────────────────────

        public bool RecordRehabSession(RehabSessionResult result)
        {
            try
            {
                var history = LoadSessionHistory();
                history.sessions ??= new RehabSessionResult[0];

                // Append + trim to rolling window
                var list = new System.Collections.Generic.List<RehabSessionResult>(history.sessions);
                list.Add(result);
                if (list.Count > MAX_SESSION_HISTORY)
                    list.RemoveRange(0, list.Count - MAX_SESSION_HISTORY);

                history.sessions = list.ToArray();

                string json      = JsonUtility.ToJson(history, prettyPrint: false);
                string encrypted = EncryptString(json);
                File.WriteAllText(sessionsPath, encrypted);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[ProfileManager] Failed to record session: {e.Message}");
                return false;
            }
        }

        public RehabSessionResult[] GetSessionHistory()
        {
            return LoadSessionHistory().sessions ?? new RehabSessionResult[0];
        }

        private SessionHistoryWrapper LoadSessionHistory()
        {
            if (!File.Exists(sessionsPath))
                return new SessionHistoryWrapper();

            try
            {
                string encrypted = File.ReadAllText(sessionsPath);
                string json      = DecryptString(encrypted);
                return JsonUtility.FromJson<SessionHistoryWrapper>(json)
                       ?? new SessionHistoryWrapper();
            }
            catch
            {
                return new SessionHistoryWrapper();
            }
        }

        // ── AES-256 Encryption ────────────────────────────────────────────────────

        private string EncryptString(string plainText)
        {
            using var aes = Aes.Create();
            aes.Key  = encryptionKey;
            aes.IV   = encryptionIV;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;

            using var encryptor = aes.CreateEncryptor();
            byte[] inputBytes   = Encoding.UTF8.GetBytes(plainText);
            byte[] encrypted    = encryptor.TransformFinalBlock(inputBytes, 0, inputBytes.Length);

            return Convert.ToBase64String(encrypted);
        }

        private string DecryptString(string cipherText)
        {
            using var aes = Aes.Create();
            aes.Key  = encryptionKey;
            aes.IV   = encryptionIV;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;

            using var decryptor = aes.CreateDecryptor();
            byte[] cipherBytes  = Convert.FromBase64String(cipherText);
            byte[] decrypted    = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);

            return Encoding.UTF8.GetString(decrypted);
        }

        // ── Serialization Helpers ─────────────────────────────────────────────────

        [Serializable]
        private class SessionHistoryWrapper
        {
            public RehabSessionResult[] sessions;
        }

        // ── Statistics ────────────────────────────────────────────────────────────

        public RehabStatistics ComputeStatistics()
        {
            var history = GetSessionHistory();
            if (history.Length == 0)
                return new RehabStatistics();

            float totalMinutes   = 0f;
            float totalFusion    = 0f;
            float minCorrection  = 1f;
            int   totalBreaks    = 0;
            int   completedCount = 0;

            foreach (var s in history)
            {
                totalMinutes  += (float)s.Duration.TotalMinutes;
                totalFusion   += s.FusionSuccessRate;
                totalBreaks   += s.FusionBreakCount;
                if (s.EndingCorrectionLevel < minCorrection)
                    minCorrection = s.EndingCorrectionLevel;
                if (s.Completed) completedCount++;
            }

            return new RehabStatistics
            {
                TotalSessions      = history.Length,
                CompletedSessions  = completedCount,
                TotalMinutes       = totalMinutes,
                AverageFusionRate  = totalFusion / history.Length,
                TotalFusionBreaks  = totalBreaks,
                BestCorrectionLevel = minCorrection,
                ImprovementPercent  = (1f - minCorrection) * 100f
            };
        }
    }

    [Serializable]
    public class RehabStatistics
    {
        public int   TotalSessions;
        public int   CompletedSessions;
        public float TotalMinutes;
        public float AverageFusionRate;
        public int   TotalFusionBreaks;
        public float BestCorrectionLevel;
        public float ImprovementPercent;
    }
}
