using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.Audio;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;

namespace SilksongDreamGauntlet
{
    internal static class GauntletMusicDirector
    {
        private const string FallbackCombatSnapshotCueName = "Enemy Battle Mid";

        private static bool _indexBuilt;
        private static readonly Dictionary<string, IResourceLocation> _cueLocations =
            new Dictionary<string, IResourceLocation>(StringComparer.OrdinalIgnoreCase);

        private static string _activeTrackName;
        private static MonoBehaviour _host;
        private static Coroutine _switchRoutine;
        private static AsyncOperationHandle<MusicCue> _pendingCueHandle;
        private static bool _hasPendingCueHandle;
        private static AsyncOperationHandle<MusicCue> _activeCueHandle;
        private static bool _hasActiveCueHandle;
        private static AsyncOperationHandle<MusicCue> _staleCueHandle;
        private static bool _hasStaleCueHandle;
        private static AsyncOperationHandle<MusicCue> _snapshotCueHandle;
        private static bool _hasSnapshotCueHandle;
        private static AudioMixerSnapshot _fallbackCombatSnapshot;

        private static void EnsureMusicIndexBuilt()
        {
            if (_indexBuilt)
                return;

            _indexBuilt = true;
            _cueLocations.Clear();

            foreach (IResourceLocator locator in Addressables.ResourceLocators)
            {
                if (locator == null)
                    continue;

                foreach (object keyObj in locator.Keys)
                {
                    if (keyObj == null)
                        continue;

                    if (!locator.Locate(keyObj, typeof(MusicCue), out IList<IResourceLocation> locs) ||
                        locs == null || locs.Count == 0 || locs[0] == null)
                    {
                        continue;
                    }

                    for (int i = 0; i < locs.Count; i++)
                    {
                        IResourceLocation loc = locs[i];
                        if (loc == null)
                            continue;

                        if (!string.IsNullOrEmpty(loc.InternalId))
                            RegisterLocationAliases(loc.InternalId, loc);
                        if (!string.IsNullOrEmpty(loc.PrimaryKey))
                            RegisterLocationAliases(loc.PrimaryKey, loc);
                    }
                    if (keyObj is string keyStr)
                        RegisterLocationAliases(keyStr, locs[0]);
                }
            }

            if (_cueLocations.Count == 0)
            {
                foreach (IResourceLocator locator in Addressables.ResourceLocators)
                {
                    if (locator == null)
                        continue;

                    foreach (object keyObj in locator.Keys)
                    {
                        if (keyObj == null)
                            continue;

                        if (!locator.Locate(keyObj, typeof(UnityEngine.Object), out IList<IResourceLocation> locs) ||
                            locs == null || locs.Count == 0)
                        {
                            continue;
                        }

                        for (int i = 0; i < locs.Count; i++)
                        {
                            IResourceLocation loc = locs[i];
                            if (loc != null &&
                                !string.IsNullOrEmpty(loc.InternalId) &&
                                loc.InternalId.IndexOf("MusicCues", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                RegisterLocationAliases(loc.InternalId, loc);
                            }
                        }
                    }
                }
            }

            DreamGauntletPlugin.Log.LogInfo($"[GauntletMusic] Indexed {_cueLocations.Count} MusicCue lookup keys.");
        }

        private static void RegisterLocationAliases(string rawKey, IResourceLocation loc)
        {
            if (string.IsNullOrEmpty(rawKey) || loc == null)
                return;

            string norm = rawKey.Replace('\\', '/');
            _cueLocations[norm] = loc;

            string stripped = norm.EndsWith(".asset", StringComparison.OrdinalIgnoreCase)
                ? norm.Substring(0, norm.Length - ".asset".Length)
                : norm;
            _cueLocations[stripped] = loc;

            int slash = stripped.LastIndexOf('/');
            string shortName = slash >= 0 && slash + 1 < stripped.Length
                ? stripped.Substring(slash + 1)
                : stripped;

            if (!string.IsNullOrEmpty(shortName) && !_cueLocations.ContainsKey(shortName))
                _cueLocations[shortName] = loc;
        }

        private static bool TryGetCueLocation(string cueName, out IResourceLocation location)
        {
            EnsureMusicIndexBuilt();
            location = null;
            if (string.IsNullOrEmpty(cueName))
                return false;

            if (_cueLocations.TryGetValue(cueName, out location) ||
                _cueLocations.TryGetValue(cueName + ".asset", out location) ||
                _cueLocations.TryGetValue("Assets/Audio/MusicCues/" + cueName + ".asset", out location) ||
                _cueLocations.TryGetValue("MusicCues/" + cueName + ".asset", out location))
            {
                return true;
            }

            string[] candidates =
            {
                cueName,
                cueName + ".asset",
                "Assets/Audio/MusicCues/" + cueName + ".asset",
                "MusicCues/" + cueName + ".asset"
            };

            foreach (IResourceLocator locator in Addressables.ResourceLocators)
            {
                if (locator == null)
                    continue;

                for (int i = 0; i < candidates.Length; i++)
                {
                    if (locator.Locate(candidates[i], typeof(MusicCue), out IList<IResourceLocation> locs) &&
                        locs != null && locs.Count > 0 && locs[0] != null)
                    {
                        location = locs[0];
                        RegisterLocationAliases(candidates[i], location);
                        return true;
                    }
                }
            }

            return false;
        }

        public static void EnsureTrackForWave(MonoBehaviour host, int waveOneBased, bool isVoidMode = false)
        {
            if (host == null)
                return;

            string desiredName = GetTrackNameForWave(waveOneBased, isVoidMode);
            if (string.Equals(_activeTrackName, desiredName, StringComparison.Ordinal))
                return;

            _activeTrackName = desiredName;
            if (_switchRoutine != null)
            {
                if (_host != null)
                {
                    try { _host.StopCoroutine(_switchRoutine); } catch { }
                }
                _switchRoutine = null;
                // The stopped coroutine may have been waiting on an in-flight MusicCue load; release it.
                ReleasePendingHandle();
                ReleaseStaleHandle();
            }

            _host = host;
            _switchRoutine = host.StartCoroutine(SwitchTrackRoutine(host, desiredName));
        }

        public static void ReleaseAll()
        {
            _activeTrackName = null;
            if (_switchRoutine != null && _host != null)
            {
                try { _host.StopCoroutine(_switchRoutine); } catch { }
            }
            _switchRoutine = null;
            _host = null;
            _fallbackCombatSnapshot = null;
            ReleasePendingHandle();
            ReleaseStaleHandle();

            // Detach AudioManager before releasing the cue asset so it never keeps a destroyed MusicCue.
            try
            {
                GameManager gm = GameManager.instance;
                AudioManager am = gm != null ? gm.AudioManager : null;
                if (am != null &&
                    _hasActiveCueHandle &&
                    _activeCueHandle.IsValid() &&
                    _activeCueHandle.Status == AsyncOperationStatus.Succeeded &&
                    am.CurrentMusicCue == _activeCueHandle.Result)
                {
                    am.StopAndClearMusic();
                }
            }
            catch { }

            if (_hasActiveCueHandle)
            {
                try
                {
                    if (_activeCueHandle.IsValid())
                        Addressables.Release(_activeCueHandle);
                }
                catch { }
                _activeCueHandle = default;
                _hasActiveCueHandle = false;
            }

            if (_hasSnapshotCueHandle)
            {
                try
                {
                    if (_snapshotCueHandle.IsValid())
                        Addressables.Release(_snapshotCueHandle);
                }
                catch { }
                _snapshotCueHandle = default;
                _hasSnapshotCueHandle = false;
            }
        }

        private static void ReleasePendingHandle()
        {
            if (!_hasPendingCueHandle)
                return;

            try
            {
                if (_pendingCueHandle.IsValid())
                    Addressables.Release(_pendingCueHandle);
            }
            catch { }
            _pendingCueHandle = default;
            _hasPendingCueHandle = false;
        }

        private static void ClearPendingHandle()
        {
            _pendingCueHandle = default;
            _hasPendingCueHandle = false;
        }

        private static void ReleaseStaleHandle()
        {
            if (!_hasStaleCueHandle)
                return;

            try
            {
                if (_staleCueHandle.IsValid())
                    Addressables.Release(_staleCueHandle);
            }
            catch { }
            _staleCueHandle = default;
            _hasStaleCueHandle = false;
        }

        private static void ResetTrackIfStill(string trackName)
        {
            if (string.Equals(_activeTrackName, trackName, StringComparison.Ordinal))
                _activeTrackName = null;
        }

        private static AsyncOperationHandle<MusicCue> LoadCueHandle(string cueName)
        {
            if (TryGetCueLocation(cueName, out IResourceLocation loc))
                return Addressables.LoadAssetAsync<MusicCue>(loc);

            return Addressables.LoadAssetAsync<MusicCue>(cueName + ".asset");
        }

        private static IEnumerator SwitchTrackRoutine(MonoBehaviour host, string trackName)
        {
            // Ensure a non-muted combat AudioMixerSnapshot is cached for MusicCues whose own Snapshot field is null.
            if (_fallbackCombatSnapshot == null)
            {
                if (!_hasSnapshotCueHandle)
                {
                    _snapshotCueHandle = LoadCueHandle(FallbackCombatSnapshotCueName);
                    _hasSnapshotCueHandle = true;
                }

                if (_snapshotCueHandle.IsValid() && !_snapshotCueHandle.IsDone)
                    yield return _snapshotCueHandle;

                if (_snapshotCueHandle.IsValid() &&
                    _snapshotCueHandle.Status == AsyncOperationStatus.Succeeded &&
                    _snapshotCueHandle.Result != null)
                {
                    _fallbackCombatSnapshot = _snapshotCueHandle.Result.Snapshot;
                }
            }

            AsyncOperationHandle<MusicCue> newHandle;
            try
            {
                newHandle = LoadCueHandle(trackName);
            }
            catch (Exception ex)
            {
                DreamGauntletPlugin.Log.LogWarning($"[GauntletMusic] Failed to start load for '{trackName}': {ex.Message}");
                ResetTrackIfStill(trackName);
                _switchRoutine = null;
                yield break;
            }

            _pendingCueHandle = newHandle;
            _hasPendingCueHandle = true;

            if (newHandle.IsValid() && !newHandle.IsDone)
                yield return newHandle;

            if (!string.Equals(_activeTrackName, trackName, StringComparison.Ordinal) || host == null)
            {
                ReleasePendingHandle();
                yield break;
            }

            if (!newHandle.IsValid() ||
                newHandle.Status != AsyncOperationStatus.Succeeded ||
                newHandle.Result == null)
            {
                DreamGauntletPlugin.Log.LogWarning($"[GauntletMusic] Failed to load '{trackName}'.");
                ReleasePendingHandle();
                ResetTrackIfStill(trackName);
                _switchRoutine = null;
                yield break;
            }

            float waitElapsed = 0f;
            while (waitElapsed < 5f &&
                   (GameManager.instance == null ||
                    GameManager.instance.AudioManager == null ||
                    AudioManager.BlockAudioChange))
            {
                waitElapsed += Time.unscaledDeltaTime;
                yield return null;
                if (!string.Equals(_activeTrackName, trackName, StringComparison.Ordinal) || host == null)
                {
                    ReleasePendingHandle();
                    yield break;
                }
            }

            GameManager gm = GameManager.instance;
            AudioManager am = gm != null ? gm.AudioManager : null;
            if (am == null || AudioManager.BlockAudioChange)
            {
                DreamGauntletPlugin.Log.LogWarning(
                    $"[GauntletMusic] AudioManager unavailable or audio change blocked for '{trackName}'; will retry on a later wave.");
                ReleasePendingHandle();
                ResetTrackIfStill(trackName);
                _switchRoutine = null;
                yield break;
            }

            MusicCue cue = newHandle.Result;
            try
            {
                cue.Preload(host.gameObject);
            }
            catch { }

            AudioMixerSnapshot snap = cue.Snapshot != null ? cue.Snapshot : _fallbackCombatSnapshot;
            if (snap != null)
            {
                am.ApplyMusicSnapshot(snap, 0f, 0.8f);
            }

            am.ApplyMusicCue(cue, 0f, 0.8f, false);

            AsyncOperationHandle<MusicCue> previousHandle = _activeCueHandle;
            bool hadPreviousHandle = _hasActiveCueHandle;
            _activeCueHandle = newHandle;
            _hasActiveCueHandle = true;
            ClearPendingHandle();

            if (hadPreviousHandle)
            {
                _staleCueHandle = previousHandle;
                _hasStaleCueHandle = true;
                yield return new WaitForSecondsRealtime(0.25f);
                ReleaseStaleHandle();
            }

            _switchRoutine = null;

            DreamGauntletPlugin.Log.LogInfo($"[GauntletMusic] Now playing '{cue.name}'.");
        }

        private static string GetTrackNameForWave(int wave, bool isVoidMode)
        {
            if (wave <= 12) return isVoidMode ? "Enemy Battle Abyss" : "BellBattle";
            if (wave <= 21) return "LaceBattle";
            if (wave <= 30) return "SongGolem";
            if (wave <= 38) return "RipAndShred";
            if (wave <= 48) return "Creepy Boss Main";
            if (wave <= 54) return "SpinnerRage";
            if (wave <= 66) return "Phantom";
            if (wave <= 75) return "FinalJudge";
            if (wave <= 83) return "FirstWeaver";
            if (wave <= 95) return "Enemy Battle Grind";
            if (wave <= 108) return "TormentedTrobbio";
            if (wave <= 121) return "Grand Forum Battle";
            if (wave <= 130) return "Seth Battle";
            if (wave <= 139) return "CloverDancers";
            if (wave <= 147) return "Coral Tower Battle";
            if (wave <= 148) return "Hunter Queen Carmelita";
            // DLC "Bay" waves (149+)
            if (wave <= 156) return "BayIsland";
            if (wave <= 161) return "BayKelpCaves";
            if (wave <= 168) return "BayFort";
            if (wave <= 175) return "BayArmada";
            if (wave <= 176) return "BayPirateFight";
            if (wave <= 177) return "BayGalleonEscape";
            if (wave <= 178) return "BayIslandStorm";
            return "BayStormIsland";
        }
    }
}
