using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilksongDreamGauntlet
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class DreamGauntletPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.silksong.dreamgauntlet";
        public const string PluginName = "Silksong Dream Gauntlet";
        public const string PluginVersion = "2.1.0";
        public const int MaxEnemiesPerWave = 5;

        internal static ManualLogSource Log { get; private set; }
        private static ConfigEntry<int> _startWaveConfig;
        private static ConfigEntry<int> _enemiesPerWaveConfig;
        private static DreamGauntletPlugin _instance;
        private static DateTime _lastConfigWriteUtc = DateTime.MinValue;
        private Harmony _harmony;

        private void Awake()
        {
            _instance = this;
            Log = Logger;
            _startWaveConfig = Config.Bind(
                "Testing",
                "StartWave",
                1,
                new ConfigDescription(
                    "1-based starting wave index for testing (set to 1 for full run).",
                    new AcceptableValueRange<int>(1, EnemyManifest.Entries.Length)));

            _enemiesPerWaveConfig = Config.Bind(
                "Gameplay",
                "EnemiesPerWave",
                1,
                new ConfigDescription(
                    "How many clones of each enemy spawn per wave (1-5). Chosen in the pre-run selector inside the arena.",
                    new AcceptableValueRange<int>(1, MaxEnemiesPerWave)));

            try
            {
                if (File.Exists(Config.ConfigFilePath))
                    _lastConfigWriteUtc = File.GetLastWriteTimeUtc(Config.ConfigFilePath);
            }
            catch { }

            _harmony = new Harmony(PluginGuid);
            _harmony.PatchAll(typeof(DreamGauntletHooks));
            _harmony.PatchAll(typeof(VoidBlackThreadHooks));

            Log.LogInfo($"{PluginName} v{PluginVersion} initialized ({EnemyManifest.Entries.Length} Dream Gauntlet foes registered).");
        }

        // Reload the config only when the file on disk actually changed instead of every call.
        private static void ReloadConfigIfChanged()
        {
            if (_instance == null)
                return;

            try
            {
                string path = _instance.Config.ConfigFilePath;
                DateTime stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
                if (stamp != _lastConfigWriteUtc)
                {
                    _lastConfigWriteUtc = stamp;
                    _instance.Config.Reload();
                }
            }
            catch { }
        }

        internal static int GetConfiguredStartWave()
        {
            ReloadConfigIfChanged();
            int raw = _startWaveConfig != null ? _startWaveConfig.Value : 1;
            return Mathf.Clamp(raw, 1, EnemyManifest.Entries.Length);
        }

        internal static int GetConfiguredEnemyCount()
        {
            ReloadConfigIfChanged();
            int raw = _enemiesPerWaveConfig != null ? _enemiesPerWaveConfig.Value : 1;
            return Mathf.Clamp(raw, 1, MaxEnemiesPerWave);
        }

        internal static void SetConfiguredEnemyCount(int count)
        {
            count = Mathf.Clamp(count, 1, MaxEnemiesPerWave);
            if (_enemiesPerWaveConfig == null || _enemiesPerWaveConfig.Value == count)
                return;

            _enemiesPerWaveConfig.Value = count;
            try
            {
                if (_instance != null)
                {
                    _instance.Config.Save();
                    if (File.Exists(_instance.Config.ConfigFilePath))
                        _lastConfigWriteUtc = File.GetLastWriteTimeUtc(_instance.Config.ConfigFilePath);
                }
            }
            catch { }
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
            DreamGauntletSession.EndSession(victory: false);
        }
    }

    internal static class DreamGauntletHooks
    {
        [HarmonyPatch(typeof(GameManager), nameof(GameManager.SetupSceneRefs))]
        [HarmonyPrefix]
        private static void OnSetupSceneRefsPrefix(GameManager __instance)
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid())
                return;

            if (DreamGauntletSession.IsActiveSession &&
                string.Equals(activeScene.name, DreamGauntletSession.BackingSceneName, StringComparison.OrdinalIgnoreCase))
            {
                DreamGauntletArena.PrepareArenaScene(activeScene);
            }
            else if (DreamGauntletSession.IsActiveSession &&
                     !string.Equals(activeScene.name, DreamGauntletSession.BackingSceneName, StringComparison.OrdinalIgnoreCase))
            {
                // Player died, quit to menu, or otherwise transitioned out of Memory arena
                DreamGauntletSession.EndSession(victory: false);
            }

            if (string.Equals(activeScene.name, "Belltown", StringComparison.OrdinalIgnoreCase))
            {
                // Spawn shrine + RespawnMarker/TransitionPoint BEFORE BeginScene/EnterHero runs Respawn()
                BellhartDreamShrine.SpawnInBelltown();
            }
        }

        [HarmonyPatch(typeof(GameManager), nameof(GameManager.SetupSceneRefs))]
        [HarmonyPostfix]
        private static void OnSetupSceneRefsPostfix(GameManager __instance)
        {
            if (!DreamGauntletSession.IsActiveSession)
                return;

            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() ||
                !string.Equals(activeScene.name, DreamGauntletSession.BackingSceneName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            // GameManager.SetupSceneRefs resets forceCurrentSceneMemory = false as its very first instruction,
            // so the memory flag must be re-applied after it runs (before BeginScene / EnteredNewMapZone / OnNextLevelReady).
            if (__instance != null)
                __instance.ForceCurrentSceneIsMemory(true);

            CustomSceneManager csm = UnityEngine.Object.FindFirstObjectByType<CustomSceneManager>();
            if (csm != null)
            {
                if (ForceNotMemoryField != null)
                {
                    try { ForceNotMemoryField.SetValue(csm, false); }
                    catch { }
                }
                if (csm.mapZone != MapZone.MEMORY)
                    csm.mapZone = MapZone.MEMORY;
            }
        }

        private static readonly FieldInfo ForceNotMemoryField =
            AccessTools.Field(typeof(CustomSceneManager), "forceNotMemory");

        [HarmonyPatch(typeof(GameManager), nameof(GameManager.UpdateSceneName))]
        [HarmonyPostfix]
        private static void OnUpdateSceneNamePostfix(GameManager __instance)
        {
            if (!DreamGauntletSession.IsActiveSession)
                return;

            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid() &&
                string.Equals(activeScene.name, DreamGauntletSession.BackingSceneName, StringComparison.OrdinalIgnoreCase))
            {
                __instance.sceneName = DreamGauntletSession.ArenaSceneName;
                __instance.sceneNameHash = DreamGauntletSession.ArenaSceneName.GetHashCode();
            }
        }

        [HarmonyPatch(typeof(GameManager), nameof(GameManager.RefreshTilemapInfo))]
        [HarmonyPrefix]
        private static void OnRefreshTilemapInfoPrefix(ref string targetScene)
        {
            if (string.Equals(targetScene, DreamGauntletSession.ArenaSceneName, StringComparison.OrdinalIgnoreCase))
                targetScene = DreamGauntletSession.BackingSceneName;
        }

        [HarmonyPatch(typeof(GameManager), nameof(GameManager.BeginScene))]
        [HarmonyPostfix]
        private static void OnBeginScenePostfix()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid())
                return;

            if (string.Equals(activeScene.name, "Belltown", StringComparison.OrdinalIgnoreCase))
            {
                BellhartDreamShrine.SpawnInBelltown();
            }
        }

        [HarmonyPatch(typeof(GameManager), nameof(GameManager.FinishedEnteringScene))]
        [HarmonyPostfix]
        private static void OnFinishedEnteringScenePostfix()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid() &&
                string.Equals(activeScene.name, "Belltown", StringComparison.OrdinalIgnoreCase))
            {
                BellhartDreamShrine.SpawnInBelltown();
            }
        }

        [HarmonyPatch(typeof(GameManager), nameof(GameManager.BeginSceneTransition))]
        [HarmonyPrefix]
        private static void OnBeginSceneTransitionPrefix(GameManager.SceneLoadInfo info)
        {
            if (info == null)
                return;

            if (DreamGauntletSession.IsActiveSession &&
                !string.Equals(info.SceneName, DreamGauntletSession.ArenaSceneName, StringComparison.OrdinalIgnoreCase))
            {
                // Unload source scenes cleanly when exiting arena (unless victory was already queued by ExitToBellhartRoutine)
                DreamGauntletSession.SceneCache.UnloadAll();
                DreamGauntletSession.ClearStashedTemplates();
            }
        }

        private static bool IsGauntletReturnMarker(string marker)
        {
            return string.Equals(marker, DreamGauntletSession.ReturnRespawnMarker, StringComparison.Ordinal) ||
                   string.Equals(marker, DreamGauntletSession.VoidReturnRespawnMarker, StringComparison.Ordinal);
        }

        [HarmonyPatch(typeof(GameManager), "GetRespawnInfo")]
        [HarmonyPrefix]
        private static void OnGetRespawnInfoPrefix()
        {
            // HeroController.Die moves nonLethalRespawn* into tempRespawn* (and clears nonLethalRespawn*) before
            // GetRespawnInfo runs. Make sure the teleport map knows our gauntlet marker so the lookup never falls
            // back to the Tut_01 fallback scene/marker.
            PlayerData pd = PlayerData.instance;
            if (pd == null)
                return;

            string marker = !string.IsNullOrEmpty(pd.tempRespawnMarker)
                ? pd.tempRespawnMarker
                : pd.nonLethalRespawnMarker;

            if (!IsGauntletReturnMarker(marker))
                return;

            string scene = !string.IsNullOrEmpty(pd.tempRespawnScene)
                ? pd.tempRespawnScene
                : pd.nonLethalRespawnScene;

            if (string.IsNullOrEmpty(scene) ||
                string.Equals(scene, "Belltown", StringComparison.OrdinalIgnoreCase))
            {
                try { SceneTeleportMap.AddRespawnPoint("Belltown", marker); }
                catch { }
            }
        }

        [HarmonyPatch(typeof(GameManager), "GetRespawnInfo")]
        [HarmonyPostfix]
        private static void OnGetRespawnInfoPostfix(ref string scene, ref string marker)
        {
            PlayerData pd = PlayerData.instance;
            if (pd == null)
                return;

            bool isNormalReturn =
                string.Equals(marker, DreamGauntletSession.ReturnRespawnMarker, StringComparison.Ordinal) ||
                string.Equals(pd.nonLethalRespawnMarker, DreamGauntletSession.ReturnRespawnMarker, StringComparison.Ordinal) ||
                string.Equals(pd.tempRespawnMarker, DreamGauntletSession.ReturnRespawnMarker, StringComparison.Ordinal);

            bool isVoidReturn =
                string.Equals(marker, DreamGauntletSession.VoidReturnRespawnMarker, StringComparison.Ordinal) ||
                string.Equals(pd.nonLethalRespawnMarker, DreamGauntletSession.VoidReturnRespawnMarker, StringComparison.Ordinal) ||
                string.Equals(pd.tempRespawnMarker, DreamGauntletSession.VoidReturnRespawnMarker, StringComparison.Ordinal);

            if ((isNormalReturn || isVoidReturn) &&
                string.Equals(scene, "Tut_01", StringComparison.OrdinalIgnoreCase))
            {
                scene = "Belltown";
                marker = isVoidReturn
                    ? DreamGauntletSession.VoidReturnRespawnMarker
                    : DreamGauntletSession.ReturnRespawnMarker;
            }
        }

        [HarmonyPatch(typeof(CustomSceneManager), "Awake")]
        [HarmonyPrefix]
        private static bool OnCustomSceneManagerAwake(CustomSceneManager __instance)
        {
            if (__instance != null &&
                SceneLoaderCache.SuppressedScenes.Contains(__instance.gameObject.scene.name))
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(CustomSceneManager), "OnEnable")]
        [HarmonyPrefix]
        private static bool OnCustomSceneManagerOnEnable(CustomSceneManager __instance)
        {
            if (__instance != null &&
                SceneLoaderCache.SuppressedScenes.Contains(__instance.gameObject.scene.name))
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(CustomSceneManager), "Start")]
        [HarmonyPrefix]
        private static bool OnCustomSceneManagerStart(CustomSceneManager __instance)
        {
            if (__instance != null &&
                SceneLoaderCache.SuppressedScenes.Contains(__instance.gameObject.scene.name))
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(CameraLockArea), "Awake")]
        [HarmonyPrefix]
        private static bool OnCameraLockAreaAwake(CameraLockArea __instance)
        {
            if (__instance != null &&
                SceneLoaderCache.SuppressedScenes.Contains(__instance.gameObject.scene.name))
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(CameraLockArea), "OnEnable")]
        [HarmonyPrefix]
        private static bool OnCameraLockAreaOnEnable(CameraLockArea __instance)
        {
            if (__instance != null &&
                SceneLoaderCache.SuppressedScenes.Contains(__instance.gameObject.scene.name))
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(CameraLockArea), "OnInsideStateChanged")]
        [HarmonyPrefix]
        private static bool OnCameraLockAreaInsideChanged(CameraLockArea __instance)
        {
            if (__instance != null &&
                SceneLoaderCache.SuppressedScenes.Contains(__instance.gameObject.scene.name))
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(TestGameObjectActivator), "Start")]
        [HarmonyPrefix]
        private static bool OnTestGameObjectActivatorStart(TestGameObjectActivator __instance)
        {
            if (__instance != null &&
                SceneLoaderCache.SuppressedScenes.Contains(__instance.gameObject.scene.name))
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(
            typeof(HealthManager),
            nameof(HealthManager.Die),
            typeof(float?),
            typeof(AttackTypes),
            typeof(NailElements),
            typeof(GameObject),
            typeof(bool),
            typeof(float),
            typeof(bool),
            typeof(bool))]
        [HarmonyPrefix]
        private static void OnHealthManagerDiePrefix(HealthManager __instance, bool overrideSpecialDeath)
        {
            if (!DreamGauntletSession.IsActiveSession || __instance == null || __instance.isDead)
                return;

            // HealthManager.Die sends "ZERO HP", then for enemies with hasSpecialDeath (unless overrideSpecialDeath)
            // calls NonFatalHit and returns WITHOUT setting isDead. Do not count that as a wave defeat.
            if (__instance.hasSpecialDeath && !overrideSpecialDeath)
                return;

            // Die also returns early when the hero is already dead and preventDeathAfterHero is set.
            if (PreventDeathAfterHeroField != null &&
                PreventDeathAfterHeroField.GetValue(__instance) is bool preventDeath && preventDeath &&
                HeroController.instance != null && HeroController.instance.cState.dead)
            {
                return;
            }

            DreamGauntletArena.NotifyEnemyFatalDamage(__instance);
        }

        private static readonly FieldInfo PreventDeathAfterHeroField =
            AccessTools.Field(typeof(HealthManager), "preventDeathAfterHero");
    }
}
