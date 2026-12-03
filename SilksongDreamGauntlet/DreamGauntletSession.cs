using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using UnityEngine;

namespace SilksongDreamGauntlet
{
    internal static class DreamGauntletSession
    {
        public const string ArenaSceneName = "DreamGauntlet_Arena";
        public const string BackingSceneName = "Memory_Ant_Queen";
        public const string ArenaEntryGate = "DreamGauntlet_Enter";
        public const string ReturnGateName = "DreamGauntlet_GateReturn";
        public const string ReturnRespawnMarker = "DreamGauntlet_Return";
        public const string VoidReturnGateName = "DreamGauntlet_VoidGateReturn";
        public const string VoidReturnRespawnMarker = "DreamGauntlet_VoidReturn";
        public const int CompletionRosaryReward = 5000;
        public const int VoidCompletionRosaryReward = 10000;

        public static bool IsActiveSession { get; private set; }
        public static bool IsVoidMode { get; private set; }
        public static SceneLoaderCache SceneCache { get; } = new SceneLoaderCache();

        public static string ActiveReturnGateName => IsVoidMode ? VoidReturnGateName : ReturnGateName;
        public static string ActiveReturnRespawnMarker => IsVoidMode ? VoidReturnRespawnMarker : ReturnRespawnMarker;
        public static int ActiveCompletionReward => IsVoidMode ? VoidCompletionRosaryReward : CompletionRosaryReward;

        public static int BestWave { get; private set; }
        public static int ClearCount { get; private set; }
        public static int VoidBestWave { get; private set; }
        public static int VoidClearCount { get; private set; }

        private static bool _progressLoaded;
        private static string ProgressFilePath =>
            Path.Combine(Paths.ConfigPath, "SilksongDreamGauntlet_Progress.txt");

        private static readonly Dictionary<string, GameObject> _stashedArenaTemplates =
            new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);

        private static GameObject _stashRoot;
        private static int _queuedRosaryReward;
        private static bool _queuedVictory;
        private static bool _queuedVoidReward;

        public static bool HasPendingReward => _queuedVictory && _queuedRosaryReward > 0;

        public static void EnsureProgressLoaded()
        {
            if (_progressLoaded)
                return;

            _progressLoaded = true;
            try
            {
                if (!File.Exists(ProgressFilePath))
                    return;

                string[] lines = File.ReadAllLines(ProgressFilePath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string[] kv = lines[i].Split('=');
                    if (kv.Length != 2) continue;
                    if (kv[0] == "BestWave" && int.TryParse(kv[1], out int bw))
                        BestWave = Math.Max(0, bw);
                    else if (kv[0] == "ClearCount" && int.TryParse(kv[1], out int cc))
                        ClearCount = Math.Max(0, cc);
                    else if (kv[0] == "VoidBestWave" && int.TryParse(kv[1], out int vbw))
                        VoidBestWave = Math.Max(0, vbw);
                    else if (kv[0] == "VoidClearCount" && int.TryParse(kv[1], out int vcc))
                        VoidClearCount = Math.Max(0, vcc);
                }
            }
            catch { }
        }

        public static void RecordWaveDefeated(int waveOneBased)
        {
            EnsureProgressLoaded();
            if (IsVoidMode)
            {
                if (waveOneBased > VoidBestWave)
                {
                    VoidBestWave = waveOneBased;
                    SaveProgress();
                }
            }
            else if (waveOneBased > BestWave)
            {
                BestWave = waveOneBased;
                SaveProgress();
            }
        }

        public static void RecordVictory(int totalWaves)
        {
            EnsureProgressLoaded();
            if (IsVoidMode)
            {
                if (totalWaves > VoidBestWave)
                    VoidBestWave = totalWaves;
                VoidClearCount++;
            }
            else
            {
                if (totalWaves > BestWave)
                    BestWave = totalWaves;
                ClearCount++;
            }
            SaveProgress();
        }

        private static void SaveProgress()
        {
            try
            {
                Directory.CreateDirectory(Paths.ConfigPath);
                File.WriteAllText(
                    ProgressFilePath,
                    $"BestWave={BestWave}{Environment.NewLine}" +
                    $"ClearCount={ClearCount}{Environment.NewLine}" +
                    $"VoidBestWave={VoidBestWave}{Environment.NewLine}" +
                    $"VoidClearCount={VoidClearCount}{Environment.NewLine}");
            }
            catch { }
        }

        public static void ArmSession(bool voidMode = false)
        {
            EnsureProgressLoaded();
            IsVoidMode = voidMode;
            IsActiveSession = true;
            ClearStashedTemplates();
        }

        public static void EndSession(bool victory)
        {
            bool wasVoid = IsVoidMode;
            int reward = wasVoid ? VoidCompletionRosaryReward : CompletionRosaryReward;

            IsActiveSession = false;
            IsVoidMode = false;
            SceneCache.UnloadAll();
            ClearStashedTemplates();

            if (victory)
            {
                _queuedVictory = true;
                _queuedVoidReward = wasVoid;
                _queuedRosaryReward = reward;
            }
        }

        public static void QueueVictoryReward(int rosaries)
        {
            _queuedVictory = true;
            _queuedVoidReward = IsVoidMode;
            _queuedRosaryReward = Math.Max(0, rosaries);
        }

        public static bool ConsumePendingReward(bool voidShrine, out int rosaries, out bool isVictory)
        {
            if (!_queuedVictory || _queuedRosaryReward <= 0 || _queuedVoidReward != voidShrine)
            {
                rosaries = 0;
                isVictory = false;
                return false;
            }

            rosaries = _queuedRosaryReward;
            isVictory = _queuedVictory;
            _queuedRosaryReward = 0;
            _queuedVictory = false;
            _queuedVoidReward = false;
            return true;
        }

        public static void StashArenaTemplate(string key, GameObject sourceObject)
        {
            if (string.IsNullOrEmpty(key) || sourceObject == null)
                return;

            if (_stashRoot == null)
            {
                _stashRoot = new GameObject("DreamGauntlet_ArenaStash");
                _stashRoot.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_stashRoot);
            }

            if (_stashedArenaTemplates.TryGetValue(key, out GameObject existing) && existing != null)
                UnityEngine.Object.DestroyImmediate(existing);

            GameObject copy = UnityEngine.Object.Instantiate(sourceObject, _stashRoot.transform);
            copy.name = sourceObject.name;
            copy.SetActive(true);
            _stashedArenaTemplates[key] = copy;
        }

        public static GameObject TryGetStashedTemplate(string key, string fallbackName)
        {
            if (!string.IsNullOrEmpty(key) &&
                _stashedArenaTemplates.TryGetValue(key, out GameObject exact) &&
                exact != null)
            {
                return exact;
            }

            if (!string.IsNullOrEmpty(fallbackName) &&
                _stashedArenaTemplates.TryGetValue(fallbackName, out GameObject byName) &&
                byName != null)
            {
                return byName;
            }

            return null;
        }

        public static void ClearStashedTemplates()
        {
            _stashedArenaTemplates.Clear();
            if (_stashRoot != null)
            {
                UnityEngine.Object.Destroy(_stashRoot);
                _stashRoot = null;
            }
        }
    }
}
