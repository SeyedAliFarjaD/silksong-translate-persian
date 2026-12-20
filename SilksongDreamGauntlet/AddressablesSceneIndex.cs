using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace SilksongDreamGauntlet
{
    internal static class AddressablesSceneIndex
    {
        private static bool _built;
        private static readonly Dictionary<string, IResourceLocation> _locationsByKey =
            new Dictionary<string, IResourceLocation>(StringComparer.OrdinalIgnoreCase);

        public static void EnsureBuilt()
        {
            if (_built)
                return;

            _built = true;
            _locationsByKey.Clear();

            foreach (IResourceLocator locator in Addressables.ResourceLocators)
            {
                if (locator == null)
                    continue;

                foreach (object keyObj in locator.Keys)
                {
                    if (!(keyObj is string keyStr) || string.IsNullOrEmpty(keyStr))
                        continue;

                    // Scene locations are keyed as "Scenes/<Name>", "<Name>.unity", or (for some DLC "Bay"
                    // scenes) as the plain scene name / lowercase bundle key, so probe every string key.
                    if (!locator.Locate(keyObj, typeof(SceneInstance), out IList<IResourceLocation> locs) ||
                        locs == null || locs.Count == 0)
                    {
                        continue;
                    }

                    IResourceLocation loc = locs[0];
                    if (loc == null)
                        continue;

                    RegisterAliases(keyStr, loc);
                }
            }

            DreamGauntletPlugin.Log.LogInfo(
                $"[AddressablesSceneIndex] Indexed {_locationsByKey.Count} scene lookup keys.");
        }

        private static void RegisterAliases(string rawKey, IResourceLocation loc)
        {
            if (string.IsNullOrEmpty(rawKey))
                return;

            string normalized = rawKey.Replace('\\', '/');
            _locationsByKey[normalized] = loc;

            string stripped = normalized;
            if (stripped.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                stripped = stripped.Substring(0, stripped.Length - ".unity".Length);
            _locationsByKey[stripped] = loc;

            int slashIdx = stripped.LastIndexOf('/');
            if (slashIdx >= 0 && slashIdx + 1 < stripped.Length)
            {
                string shortName = stripped.Substring(slashIdx + 1);
                if (!_locationsByKey.ContainsKey(shortName))
                    _locationsByKey[shortName] = loc;

                string canonical = "Scenes/" + shortName;
                if (!_locationsByKey.ContainsKey(canonical))
                    _locationsByKey[canonical] = loc;
            }
        }

        public static bool TryGetSceneLocation(string sceneName, out IResourceLocation location)
        {
            EnsureBuilt();
            location = null;
            if (string.IsNullOrEmpty(sceneName))
                return false;

            string trimmed = sceneName.Trim();
            if (_locationsByKey.TryGetValue(trimmed, out location) ||
                _locationsByKey.TryGetValue("Scenes/" + trimmed, out location) ||
                _locationsByKey.TryGetValue("Scenes/" + trimmed + ".unity", out location))
            {
                return true;
            }

            string[] candidates =
            {
                trimmed,
                "Scenes/" + trimmed,
                "Scenes/" + trimmed + ".unity"
            };

            foreach (IResourceLocator locator in Addressables.ResourceLocators)
            {
                if (locator == null)
                    continue;

                foreach (string candidate in candidates)
                {
                    if (locator.Locate(candidate, typeof(SceneInstance), out IList<IResourceLocation> locs) &&
                        locs != null && locs.Count > 0 && locs[0] != null)
                    {
                        location = locs[0];
                        RegisterAliases(candidate, location);
                        return true;
                    }
                }
            }

            // Final fallback: case-insensitive leaf-name scan over every locator key (handles plain /
            // lowercase keys such as "scenes/bay_raft" or "Bay_Island_Clam").
            foreach (IResourceLocator locator in Addressables.ResourceLocators)
            {
                if (locator == null)
                    continue;

                foreach (object keyObj in locator.Keys)
                {
                    if (!(keyObj is string keyStr) || string.IsNullOrEmpty(keyStr))
                        continue;

                    string norm = keyStr.Replace('\\', '/');
                    int slash = norm.LastIndexOf('/');
                    string leaf = slash >= 0 && slash + 1 < norm.Length ? norm.Substring(slash + 1) : norm;
                    if (leaf.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                        leaf = leaf.Substring(0, leaf.Length - ".unity".Length);

                    if (!string.Equals(leaf, trimmed, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(norm, trimmed, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(leaf, "Scenes/" + trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (locator.Locate(keyObj, typeof(SceneInstance), out IList<IResourceLocation> locs) &&
                        locs != null && locs.Count > 0 && locs[0] != null)
                    {
                        location = locs[0];
                        RegisterAliases(keyStr, location);
                        return true;
                    }
                }
            }

            return false;
        }

        public static string GetFallbackKey(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName))
                return sceneName;

            if (sceneName.StartsWith("Scenes/", StringComparison.OrdinalIgnoreCase))
                return sceneName;

            return "Scenes/" + sceneName;
        }
    }

    internal sealed class SceneLoaderCache
    {
        private const int MaxCachedScenes = 10;

        private sealed class CachedScene
        {
            public string SceneName;
            public AsyncOperationHandle<SceneInstance> Handle;
            public Scene UnityScene;
            public bool IsLoaded;
            public bool Failed;
        }

        public static readonly HashSet<string> SuppressedScenes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, CachedScene> _entries =
            new Dictionary<string, CachedScene>(StringComparer.OrdinalIgnoreCase);

        private readonly List<string> _lruOrder = new List<string>();
        private readonly HashSet<string> _inFlight =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, AsyncOperationHandle<SceneInstance>> _inFlightHandles =
            new Dictionary<string, AsyncOperationHandle<SceneInstance>>(StringComparer.OrdinalIgnoreCase);
        private int _generation;

        private string _activeScenePin;
        private string _prefetchScenePin;

        public void SetPins(string activeScene, string prefetchScene)
        {
            _activeScenePin = activeScene;
            _prefetchScenePin = prefetchScene;
        }

        public bool IsLoaded(string sceneName)
        {
            return !string.IsNullOrEmpty(sceneName) &&
                   _entries.TryGetValue(sceneName, out CachedScene entry) &&
                   entry.IsLoaded &&
                   entry.UnityScene.IsValid() &&
                   entry.UnityScene.isLoaded;
        }

        public IEnumerator EnsureSceneLoaded(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName))
                yield break;

            int generation = _generation;

            if (_entries.TryGetValue(sceneName, out CachedScene existing))
            {
                if (existing.IsLoaded && existing.UnityScene.IsValid() && existing.UnityScene.isLoaded)
                {
                    TouchLru(sceneName);
                    yield break;
                }

                if (existing.Failed)
                    yield break;
            }

            // Wait for a concurrent load of the same scene, bounded in time and abortable via UnloadAll().
            float waitElapsed = 0f;
            while (_inFlight.Contains(sceneName))
            {
                if (generation != _generation)
                    yield break;

                waitElapsed += Time.unscaledDeltaTime;
                if (waitElapsed >= 30f)
                {
                    DreamGauntletPlugin.Log.LogWarning(
                        $"[SceneLoaderCache] Timed out waiting for in-flight load of '{sceneName}'.");
                    yield break;
                }
                yield return null;
            }

            if (generation != _generation)
                yield break;

            if (_entries.TryGetValue(sceneName, out existing))
            {
                if (existing.IsLoaded && existing.UnityScene.IsValid() && existing.UnityScene.isLoaded)
                {
                    TouchLru(sceneName);
                    yield break;
                }

                if (existing.Failed)
                    yield break;

                // Stale entry whose scene is no longer loaded: release the old handle before reloading.
                ReleaseCachedHandle(existing);
                _entries.Remove(sceneName);
            }

            _inFlight.Add(sceneName);
            try
            {
                AsyncOperationHandle<SceneInstance> loadHandle = default;
                bool started = false;

                try
                {
                    if (AddressablesSceneIndex.TryGetSceneLocation(sceneName, out IResourceLocation loc))
                        loadHandle = Addressables.LoadSceneAsync(loc, LoadSceneMode.Additive, activateOnLoad: false);
                    else
                        loadHandle = Addressables.LoadSceneAsync(
                            AddressablesSceneIndex.GetFallbackKey(sceneName),
                            LoadSceneMode.Additive,
                            activateOnLoad: false);

                    started = true;
                }
                catch (Exception ex)
                {
                    DreamGauntletPlugin.Log.LogWarning(
                        $"[SceneLoaderCache] Exception starting load for '{sceneName}': {ex.Message}");
                }

                if (!started)
                {
                    _entries[sceneName] = new CachedScene { SceneName = sceneName, Failed = true };
                    yield break;
                }

                _inFlightHandles[sceneName] = loadHandle;

                while (!loadHandle.IsDone)
                {
                    if (generation != _generation)
                        yield break; // UnloadAll() already took ownership of the pending handle.

                    yield return null;
                }

                if (generation != _generation)
                    yield break;

                if (loadHandle.Status != AsyncOperationStatus.Succeeded)
                {
                    DreamGauntletPlugin.Log.LogWarning(
                        $"[SceneLoaderCache] Failed loading scene '{sceneName}': {loadHandle.OperationException}");
                    try
                    {
                        if (loadHandle.IsValid())
                            Addressables.Release(loadHandle);
                    }
                    catch { }

                    _entries[sceneName] = new CachedScene { SceneName = sceneName, Failed = true };
                    yield break;
                }

                SceneInstance sceneInstance = loadHandle.Result;
                SuppressedScenes.Add(sceneName);
                if (!string.IsNullOrEmpty(sceneInstance.Scene.name))
                    SuppressedScenes.Add(sceneInstance.Scene.name);

                AsyncOperation activateOp = null;
                try
                {
                    activateOp = sceneInstance.ActivateAsync();
                }
                catch (Exception ex)
                {
                    DreamGauntletPlugin.Log.LogWarning(
                        $"[SceneLoaderCache] ActivateAsync failed for '{sceneName}': {ex.Message}");
                }

                if (activateOp != null)
                {
                    while (!activateOp.isDone)
                    {
                        if (generation != _generation)
                            yield break;

                        yield return null;
                    }
                }

                if (generation != _generation)
                    yield break;

                Scene unityScene = sceneInstance.Scene;
                DeactivateSceneContents(unityScene);

                _entries[sceneName] = new CachedScene
                {
                    SceneName = sceneName,
                    Handle = loadHandle,
                    UnityScene = unityScene,
                    IsLoaded = true,
                    Failed = false
                };

                TouchLru(sceneName);
                EvictUnpinnedIfNeeded();
            }
            finally
            {
                _inFlight.Remove(sceneName);
                _inFlightHandles.Remove(sceneName);
            }
        }

        private static void ReleaseCachedHandle(CachedScene entry)
        {
            if (entry == null || !entry.Handle.IsValid())
                return;

            try
            {
                if (entry.UnityScene.IsValid() && entry.UnityScene.isLoaded)
                    Addressables.UnloadSceneAsync(entry.Handle, autoReleaseHandle: true);
                else
                    Addressables.Release(entry.Handle);
            }
            catch { }
        }

        private static void ReleaseInFlightHandle(AsyncOperationHandle<SceneInstance> handle)
        {
            try
            {
                if (!handle.IsValid())
                    return;

                if (handle.IsDone)
                {
                    if (handle.Status == AsyncOperationStatus.Succeeded &&
                        handle.Result.Scene.IsValid() && handle.Result.Scene.isLoaded)
                    {
                        Addressables.UnloadSceneAsync(handle, autoReleaseHandle: true);
                    }
                    else
                    {
                        Addressables.Release(handle);
                    }
                    return;
                }

                // Still loading: wait for completion in the background, then unload/release the scene.
                handle.Completed += h =>
                {
                    try
                    {
                        if (!h.IsValid())
                            return;

                        if (h.Status == AsyncOperationStatus.Succeeded &&
                            h.Result.Scene.IsValid() && h.Result.Scene.isLoaded)
                        {
                            Addressables.UnloadSceneAsync(h, autoReleaseHandle: true);
                        }
                        else
                        {
                            Addressables.Release(h);
                        }
                    }
                    catch { }
                };
            }
            catch (Exception ex)
            {
                DreamGauntletPlugin.Log.LogWarning($"[SceneLoaderCache] Failed to release in-flight load: {ex.Message}");
            }
        }

        private static void DeactivateSceneContents(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
                return;

            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                GameObject root = roots[i];
                if (root == null)
                    continue;

                root.SetActive(false);

                foreach (Camera cam in root.GetComponentsInChildren<Camera>(true))
                {
                    if (cam != null)
                        cam.enabled = false;
                }

                foreach (AudioListener listener in root.GetComponentsInChildren<AudioListener>(true))
                {
                    if (listener != null)
                        listener.enabled = false;
                }
            }
        }

        private void TouchLru(string sceneName)
        {
            _lruOrder.RemoveAll(s => string.Equals(s, sceneName, StringComparison.OrdinalIgnoreCase));
            _lruOrder.Add(sceneName);
        }

        public void EvictUnpinnedIfNeeded()
        {
            while (_lruOrder.Count > MaxCachedScenes)
            {
                int victimIndex = -1;
                for (int i = 0; i < _lruOrder.Count; i++)
                {
                    string candidate = _lruOrder[i];
                    if (string.Equals(candidate, _activeScenePin, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(candidate, _prefetchScenePin, StringComparison.OrdinalIgnoreCase) ||
                        _inFlight.Contains(candidate))
                    {
                        continue;
                    }

                    victimIndex = i;
                    break;
                }

                if (victimIndex < 0)
                    break;

                string toUnload = _lruOrder[victimIndex];
                _lruOrder.RemoveAt(victimIndex);
                UnloadEntry(toUnload);
            }
        }

        private void UnloadEntry(string sceneName)
        {
            if (!_entries.TryGetValue(sceneName, out CachedScene entry))
                return;

            _entries.Remove(sceneName);
            if (!entry.IsLoaded)
                return;

            try
            {
                if (entry.UnityScene.IsValid() && entry.UnityScene.isLoaded && entry.Handle.IsValid())
                    Addressables.UnloadSceneAsync(entry.Handle, autoReleaseHandle: true);
                else if (entry.Handle.IsValid())
                    Addressables.Release(entry.Handle);
            }
            catch (Exception ex)
            {
                DreamGauntletPlugin.Log.LogWarning(
                    $"[SceneLoaderCache] Unload error for '{sceneName}': {ex.Message}");
            }
            finally
            {
                SuppressedScenes.Remove(sceneName);
                if (!string.IsNullOrEmpty(entry.UnityScene.name))
                    SuppressedScenes.Remove(entry.UnityScene.name);
            }
        }

        public void UnloadAll()
        {
            // Invalidate any running EnsureSceneLoaded coroutines and take ownership of their pending loads.
            _generation++;
            _activeScenePin = null;
            _prefetchScenePin = null;

            if (_inFlightHandles.Count > 0)
            {
                List<AsyncOperationHandle<SceneInstance>> pending =
                    new List<AsyncOperationHandle<SceneInstance>>(_inFlightHandles.Values);
                _inFlightHandles.Clear();
                _inFlight.Clear();
                for (int i = 0; i < pending.Count; i++)
                    ReleaseInFlightHandle(pending[i]);
            }
            _inFlight.Clear();

            List<string> keys = new List<string>(_entries.Keys);
            for (int i = 0; i < keys.Count; i++)
                UnloadEntry(keys[i]);

            _lruOrder.Clear();
            SuppressedScenes.Clear();
        }

        public GameObject FindEnemyTemplate(string sceneName, string objectPath, bool fromPool, string expectedName)
        {
            if (string.IsNullOrEmpty(sceneName) || !_entries.TryGetValue(sceneName, out CachedScene entry))
                return null;

            if (!entry.IsLoaded || !entry.UnityScene.IsValid() || !entry.UnityScene.isLoaded)
                return null;

            GameObject[] roots = entry.UnityScene.GetRootGameObjects();
            if (roots == null || roots.Length == 0)
                return null;

            if (fromPool)
                return FindPoolPrefab(roots, objectPath, expectedName);

            List<GameObject> exactMatches = new List<GameObject>();
            if (!string.IsNullOrEmpty(objectPath))
            {
                string[] parts = objectPath.Split('/');
                for (int i = 0; i < roots.Length; i++)
                {
                    if (roots[i] == null || roots[i].name != parts[0])
                        continue;

                    CollectPathMatches(roots[i].transform, parts, 1, exactMatches);
                }
            }

            for (int i = 0; i < exactMatches.Count; i++)
            {
                if (exactMatches[i].GetComponent<HealthManager>() != null)
                    return exactMatches[i];
            }

            for (int i = 0; i < exactMatches.Count; i++)
            {
                HealthManager childHm = exactMatches[i].GetComponentInChildren<HealthManager>(true);
                if (childHm != null)
                    return childHm.gameObject;
            }

            if (exactMatches.Count > 0)
                return exactMatches[0];

            // Fallback: match by leaf name across all HealthManagers in scene
            string leafName = ExtractLeafName(objectPath);
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i] == null)
                    continue;

                foreach (HealthManager hm in roots[i].GetComponentsInChildren<HealthManager>(true))
                {
                    if (hm == null)
                        continue;

                    if (hm.gameObject.name == leafName ||
                        (!string.IsNullOrEmpty(expectedName) &&
                         hm.gameObject.name.IndexOf(expectedName, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        return hm.gameObject;
                    }
                }
            }

            return null;
        }

        private static void CollectPathMatches(Transform current, string[] parts, int partIndex, List<GameObject> results)
        {
            if (current == null)
                return;

            if (partIndex >= parts.Length)
            {
                results.Add(current.gameObject);
                return;
            }

            string target = parts[partIndex];
            for (int i = 0; i < current.childCount; i++)
            {
                Transform child = current.GetChild(i);
                if (child != null && child.name == target)
                    CollectPathMatches(child, parts, partIndex + 1, results);
            }
        }

        private static GameObject FindPoolPrefab(GameObject[] roots, string objectPath, string expectedName)
        {
            string leafName = ExtractLeafName(objectPath);
            List<PersonalObjectPool> pools = new List<PersonalObjectPool>();

            if (!string.IsNullOrEmpty(objectPath))
            {
                string[] parts = objectPath.Split('/');
                List<GameObject> pathHits = new List<GameObject>();
                for (int i = 0; i < roots.Length; i++)
                {
                    if (roots[i] != null && roots[i].name == parts[0])
                        CollectPathMatches(roots[i].transform, parts, 1, pathHits);
                }

                for (int i = 0; i < pathHits.Count; i++)
                    pools.AddRange(pathHits[i].GetComponentsInChildren<PersonalObjectPool>(true));
            }

            if (pools.Count == 0)
            {
                for (int i = 0; i < roots.Length; i++)
                {
                    if (roots[i] != null)
                        pools.AddRange(roots[i].GetComponentsInChildren<PersonalObjectPool>(true));
                }
            }

            GameObject fallback = null;
            for (int p = 0; p < pools.Count; p++)
            {
                PersonalObjectPool pool = pools[p];
                if (pool == null || pool.startupPool == null)
                    continue;

                for (int s = 0; s < pool.startupPool.Count; s++)
                {
                    GameObject prefab = pool.startupPool[s].prefab;
                    if (prefab == null || prefab.GetComponent<HealthManager>() == null)
                        continue;

                    if ((!string.IsNullOrEmpty(expectedName) &&
                         prefab.name.IndexOf(expectedName, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(leafName) &&
                         prefab.name.IndexOf(leafName, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        return prefab;
                    }

                    if (fallback == null)
                        fallback = prefab;
                }
            }

            // Fallback for pool-spawned enemies (e.g. Gloomfly) loaded in dependency bundles
            // Search exact loaded HealthManager names BEFORE returning an unrelated pool fallback.
            foreach (HealthManager loadedHm in Resources.FindObjectsOfTypeAll<HealthManager>())
            {
                if (loadedHm == null || loadedHm.gameObject == null)
                    continue;

                string goName = loadedHm.gameObject.name;
                if (string.IsNullOrEmpty(goName) || goName.StartsWith("[DG]", StringComparison.Ordinal))
                    continue;

                if ((!string.IsNullOrEmpty(expectedName) &&
                     goName.IndexOf(expectedName, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(leafName) &&
                     goName.IndexOf(leafName, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return loadedHm.gameObject;
                }
            }

            if (fallback != null)
            {
                DreamGauntletPlugin.Log.LogWarning(
                    $"[SceneLoaderCache] Pool prefab name mismatch for '{objectPath}' (expected '{expectedName}'); using fallback '{fallback.name}'.");
                return fallback;
            }

            return null;
        }

        private static string ExtractLeafName(string objectPath)
        {
            if (string.IsNullOrEmpty(objectPath))
                return string.Empty;

            int idx = objectPath.LastIndexOf('/');
            return idx >= 0 && idx + 1 < objectPath.Length ? objectPath.Substring(idx + 1) : objectPath;
        }
    }
}
