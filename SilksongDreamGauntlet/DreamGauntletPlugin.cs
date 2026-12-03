using System;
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
        public const string PluginVersion = "2.0.0";

        internal static ManualLogSource Log { get; private set; }
        private static ConfigEntry<int> _startWaveConfig;
        private static DreamGauntletPlugin _instance;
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

            _harmony = new Harmony(PluginGuid);
            _harmony.PatchAll(typeof(DreamGauntletHooks));
            _harmony.PatchAll(typeof(VoidBlackThreadHooks));

            Log.LogInfo($"{PluginName} v{PluginVersion} initialized ({EnemyManifest.Entries.Length} Dream Gauntlet foes registered).");
        }

        internal static int GetConfiguredStartWave()
        {
            if (_instance != null)
            {
                try { _instance.Config.Reload(); } catch { }
            }

            int raw = _startWaveConfig != null ? _startWaveConfig.Value : 1;
            return Mathf.Clamp(raw, 1, EnemyManifest.Entries.Length);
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

        [HarmonyPatch(typeof(GameManager), "GetRespawnInfo")]
        [HarmonyPostfix]
        private static void OnGetRespawnInfoPostfix(ref string scene, ref string marker)
        {
            PlayerData pd = PlayerData.instance;
            if (pd == null)
                return;

            bool isNormalReturn =
                string.Equals(pd.nonLethalRespawnMarker, DreamGauntletSession.ReturnRespawnMarker, StringComparison.Ordinal) ||
                string.Equals(marker, DreamGauntletSession.ReturnRespawnMarker, StringComparison.Ordinal);

            bool isVoidReturn =
                string.Equals(pd.nonLethalRespawnMarker, DreamGauntletSession.VoidReturnRespawnMarker, StringComparison.Ordinal) ||
                string.Equals(marker, DreamGauntletSession.VoidReturnRespawnMarker, StringComparison.Ordinal);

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
        private static void OnHealthManagerDiePrefix(HealthManager __instance)
        {
            if (DreamGauntletSession.IsActiveSession && __instance != null && !__instance.isDead)
                DreamGauntletArena.NotifyEnemyFatalDamage(__instance);
        }
    }
}
