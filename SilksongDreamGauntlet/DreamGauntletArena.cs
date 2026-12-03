using System;
using System.Collections;
using System.Collections.Generic;
using GlobalEnums;
using TMProOld;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace SilksongDreamGauntlet
{
    internal sealed class DreamGauntletArena : MonoBehaviour
    {
        private static DreamGauntletArena _instance;

        private readonly Queue<GameObject> _recentCorpses = new Queue<GameObject>();
        private const int MaxActiveCorpses = 3;

        private HealthManager _currentPrimaryHm;
        private bool _currentFatalNotified;

        private bool _exiting;
        private bool _showingExitPrompt;
        private float _exitHoldTimer;
        private float _heroRelinquishedTimer;
        private PlayMakerFSM _cachedSilkFsm;
        private const float ExitHoldDuration = 1.2f;

        private Canvas _hudCanvas;
        private TMP_Text _hudTmpText;
        private Text _hudFallbackText;
        private Image _progressFill;

        public static void NotifyEnemyFatalDamage(HealthManager hm)
        {
            if (_instance == null || hm == null)
                return;

            if (hm == _instance._currentPrimaryHm ||
                hm.gameObject.name.StartsWith("[DG]", StringComparison.Ordinal))
            {
                _instance._currentFatalNotified = true;
            }
        }

        private void Awake()
        {
            _instance = this;
        }

        public static void PrepareArenaScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
                return;

            if (GameObject.Find("DreamGauntlet_ArenaController") != null)
                return;

            DreamGauntletPlugin.Log.LogInfo($"[DreamGauntletArena] Preparing arena scene '{scene.name}'...");

            GameObject[] initialRoots = scene.GetRootGameObjects();

            // 1. Stash Bone Hunter Fly Chief before tearing down Boss Scene
            Transform chief = FindByPath(initialRoots, "Boss Scene/Battle Scene/Wave 4/Bone Hunter Fly Chief");
            if (chief != null)
            {
                DreamGauntletSession.StashArenaTemplate(
                    "Boss Scene/Battle Scene/Wave 4/Bone Hunter Fly Chief",
                    chief.gameObject);
                DreamGauntletPlugin.Log.LogInfo("[DreamGauntletArena] Stashed Bone Hunter Fly Chief template.");
            }
            else
            {
                DreamGauntletPlugin.Log.LogWarning("[DreamGauntletArena] Could not find Bone Hunter Fly Chief to stash.");
            }

            // 2. Preserve CamLock Boss + Glow out of Boss Scene before cleanup
            HashSet<GameObject> protectedObjects = new HashSet<GameObject>();
            PreserveChildFromBossScene(initialRoots, "Boss Scene/CamLock Boss", scene, protectedObjects);
            PreserveChildFromBossScene(initialRoots, "Boss Scene/Glow", scene, protectedObjects);

            // 3. Collect all objects/components to strip BEFORE destroying anything
            List<GameObject> objectsToDestroy = new List<GameObject>();
            List<Component> componentsToDestroy = new List<Component>();

            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                GameObject root = roots[i];
                if (root == null || protectedObjects.Contains(root))
                    continue;

                if (ShouldRemoveObject(root.name, root.transform.position))
                {
                    objectsToDestroy.Add(root);
                    continue;
                }

                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t == null || t.gameObject == root || protectedObjects.Contains(t.gameObject))
                        continue;

                    if (ShouldRemoveObject(t.gameObject.name, t.position))
                        objectsToDestroy.Add(t.gameObject);
                }

                foreach (PersistentBoolItem pbi in root.GetComponentsInChildren<PersistentBoolItem>(true))
                {
                    if (pbi != null)
                        componentsToDestroy.Add(pbi);
                }

                foreach (PersistentIntItem pii in root.GetComponentsInChildren<PersistentIntItem>(true))
                {
                    if (pii != null)
                        componentsToDestroy.Add(pii);
                }

                foreach (TransitionPoint tp in root.GetComponentsInChildren<TransitionPoint>(true))
                {
                    if (tp != null)
                    {
                        tp.isInactive = true;
                        foreach (Collider2D c in tp.GetComponents<Collider2D>())
                        {
                            if (c != null && c.isTrigger)
                                c.enabled = false;
                        }
                        componentsToDestroy.Add(tp);
                    }
                }

                foreach (CameraLockArea cla in root.GetComponentsInChildren<CameraLockArea>(true))
                {
                    if (cla == null || IsDescendantOfAny(cla.gameObject, protectedObjects))
                        continue;

                    cla.enabled = false;
                    foreach (Collider2D c in cla.GetComponents<Collider2D>())
                    {
                        if (c != null && c.isTrigger)
                            c.enabled = false;
                    }
                    componentsToDestroy.Add(cla);
                }
            }

            for (int i = 0; i < componentsToDestroy.Count; i++)
            {
                if (componentsToDestroy[i] != null)
                    DestroyImmediate(componentsToDestroy[i]);
            }

            for (int i = 0; i < objectsToDestroy.Count; i++)
            {
                GameObject go = objectsToDestroy[i];
                if (go != null)
                {
                    go.SetActive(false);
                    DestroyImmediate(go);
                }
            }

            // 4. Configure CustomSceneManager strictly as Memory zone
            GameObject[] cleanRoots = scene.GetRootGameObjects();
            for (int i = 0; i < cleanRoots.Length; i++)
            {
                GameObject root = cleanRoots[i];
                if (root == null)
                    continue;

                CustomSceneManager csm = root.GetComponentInChildren<CustomSceneManager>(true);
                if (csm != null)
                    csm.mapZone = MapZone.MEMORY;
            }

            if (GameManager.instance != null)
                GameManager.instance.ForceCurrentSceneIsMemory(true);

            // 5. Build clean flat floor surface (y = 18.65), Dream Barriers, ceiling, sync physics, and add entry gate
            BuildArenaBarriers(scene);
            Physics2D.SyncTransforms();

            float floorY = ArenaGeometry.SampleFloorY(ArenaGeometry.PlayerSpawnX, ArenaGeometry.DefaultFloorY);
            CreateEntryTransitionGate(scene, floorY);

            GameObject controllerObj = new GameObject("DreamGauntlet_ArenaController");
            SceneManager.MoveGameObjectToScene(controllerObj, scene);
            controllerObj.AddComponent<DreamGauntletArena>();

            DreamGauntletPlugin.Log.LogInfo(
                $"[DreamGauntletArena] Arena ready cleanly (entry gate at x={ArenaGeometry.PlayerSpawnX}, floorY={floorY:F2}).");
        }

        private static void PreserveChildFromBossScene(
            GameObject[] roots,
            string hierarchyPath,
            Scene scene,
            HashSet<GameObject> protectedObjects)
        {
            Transform target = FindByPath(roots, hierarchyPath);
            if (target == null)
                return;

            target.SetParent(null, worldPositionStays: true);
            SceneManager.MoveGameObjectToScene(target.gameObject, scene);
            target.gameObject.SetActive(true);
            protectedObjects.Add(target.gameObject);

            foreach (Transform t in target.GetComponentsInChildren<Transform>(true))
            {
                if (t != null)
                {
                    t.gameObject.SetActive(true);
                    protectedObjects.Add(t.gameObject);
                }
            }
        }

        private static bool IsDescendantOfAny(GameObject go, HashSet<GameObject> protectedObjects)
        {
            if (go == null)
                return false;
            Transform cur = go.transform;
            while (cur != null)
            {
                if (protectedObjects.Contains(cur.gameObject))
                    return true;
                cur = cur.parent;
            }
            return false;
        }

        private static bool ShouldRemoveObject(string objName, Vector3 worldPos)
        {
            if (string.IsNullOrEmpty(objName))
                return false;

            if (objName == "Boss Scene" ||
                objName.IndexOf("Hunter Queen", StringComparison.OrdinalIgnoreCase) >= 0 ||
                objName.IndexOf("door_wakeInMemory", StringComparison.OrdinalIgnoreCase) >= 0 ||
                objName.IndexOf("Exit Edge Trigger", StringComparison.OrdinalIgnoreCase) >= 0 ||
                objName.IndexOf("Grind Spikes", StringComparison.OrdinalIgnoreCase) >= 0 ||
                objName.IndexOf("Challenge Region", StringComparison.OrdinalIgnoreCase) >= 0 ||
                objName.IndexOf("Taunt Region", StringComparison.OrdinalIgnoreCase) >= 0 ||
                objName.IndexOf("RestBench", StringComparison.OrdinalIgnoreCase) >= 0 ||
                objName.IndexOf("MemoryMsg", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            // Remove heavy foreground silhouette overlays covering the stage floor/Hornet's feet
            if (worldPos.x >= 130f && worldPos.x <= 168f && worldPos.z < -1.0f && worldPos.y <= 24f)
            {
                if (objName.IndexOf("black_fader", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    objName.IndexOf("fg_ant_theatre_bone", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    objName.IndexOf("ant__0010_fg1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    objName.IndexOf("ant_theatre_additions_0004_1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    objName.IndexOf("haze3", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static Transform FindByPath(GameObject[] roots, string path)
        {
            if (roots == null || string.IsNullOrEmpty(path))
                return null;

            string[] parts = path.Split('/');
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i] == null || roots[i].name != parts[0])
                    continue;

                Transform cur = roots[i].transform;
                for (int p = 1; p < parts.Length && cur != null; p++)
                    cur = cur.Find(parts[p]);

                if (cur != null)
                    return cur;
            }
            return null;
        }

        private static void BuildArenaBarriers(Scene scene)
        {
            GameObject boundsRoot = new GameObject("DreamGauntlet_Bounds");
            SceneManager.MoveGameObjectToScene(boundsRoot, scene);

            CreateWallCollider(boundsRoot.transform, "DreamBarrier_Left",
                new Vector2(ArenaGeometry.LeftGateX - 1.0f, 22.0f), new Vector2(2.0f, 36.0f), addCurtainVisual: true);

            CreateWallCollider(boundsRoot.transform, "DreamBarrier_Right",
                new Vector2(ArenaGeometry.RightGateX + 1.0f, 22.0f), new Vector2(2.0f, 36.0f), addCurtainVisual: true);

            CreateWallCollider(boundsRoot.transform, "DreamBarrier_Ceiling",
                new Vector2(ArenaGeometry.ArenaCenterX, ArenaGeometry.CeilingY + 3.1f), new Vector2(44.0f, 6.0f), addCurtainVisual: false);

            CreateWallCollider(boundsRoot.transform, "DreamBarrier_FloorSafety",
                new Vector2(ArenaGeometry.ArenaCenterX, 8.0f), new Vector2(44.0f, 20.0f), addCurtainVisual: false);
        }

        private static void CreateWallCollider(Transform parent, string name, Vector2 center, Vector2 size, bool addCurtainVisual)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, worldPositionStays: false);
            go.transform.position = new Vector3(center.x, center.y, 0f);
            go.layer = ArenaGeometry.TerrainLayer;

            BoxCollider2D col = go.AddComponent<BoxCollider2D>();
            col.size = size;
            col.isTrigger = false;

            if (addCurtainVisual)
            {
                SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = CreateCurtainSprite(16, 128);
                sr.transform.localScale = new Vector3(Mathf.Min(size.x, 1.2f) * 0.55f, size.y / 3.2f, 1f);
                sr.color = new Color(0.85f, 0.93f, 1f, 0.35f);
                sr.sortingOrder = 5;
            }
        }

        private static void CreateEntryTransitionGate(Scene scene, float floorY)
        {
            GameObject gateObj = new GameObject(DreamGauntletSession.ArenaEntryGate);
            SceneManager.MoveGameObjectToScene(gateObj, scene);
            gateObj.transform.position = new Vector3(ArenaGeometry.PlayerSpawnX, floorY + 0.9f, 0f);

            TransitionPoint tp = gateObj.AddComponent<TransitionPoint>();
            tp.isInactive = true;
            tp.isADoor = true;
            tp.dontWalkOutOfDoor = true;
            tp.nonHazardGate = true;
            tp.alwaysEnterRight = true;
            tp.entryOffset = Vector2.zero;
        }

        private void Start()
        {
            BuildHud();
            StartCoroutine(RunGauntletRoutine());
        }

        private void Update()
        {
            if (_exiting)
                return;

            GameManager gm = GameManager.instance;
            HeroController hc = HeroController.instance;
            if (gm == null || hc == null || gm.IsGamePaused() || hc.cState.dead)
            {
                SetExitPromptVisible(false);
                _exitHoldTimer = 0f;
                return;
            }

            bool nearLeftBarrier = hc.transform.position.x <= ArenaGeometry.ArenaMinX + 2.2f &&
                                   hc.cState.onGround;
            SetExitPromptVisible(nearLeftBarrier);

            if (!nearLeftBarrier)
            {
                _exitHoldTimer = Mathf.Max(0f, _exitHoldTimer - Time.deltaTime * 2f);
                return;
            }

            HeroActions actions = gm.inputHandler != null ? gm.inputHandler.inputActions : null;
            bool holdingDown = actions != null && (actions.Down.IsPressed || hc.cState.lookingDown || hc.cState.lookingDownAnim);
            bool needolinActive = hc.cState.needolinPlayingMemory ||
                                  (actions != null && actions.DreamNail.IsPressed && HeroPerformanceRegion.IsPerforming) ||
                                  (actions != null && actions.DreamNail.IsPressed && hc.CanPlayNeedolin());

            if (holdingDown && needolinActive)
            {
                _exitHoldTimer += Time.deltaTime;
                if (_exitHoldTimer >= ExitHoldDuration)
                {
                    StartCoroutine(ExitToBellhartRoutine(victory: false));
                }
            }
            else
            {
                _exitHoldTimer = Mathf.Max(0f, _exitHoldTimer - Time.deltaTime * 1.5f);
            }

            // Watchdog: if Hornet stays relinquished, weightless mid-air, or stuck in Silk Specials for > 2.4s, recover cleanly
            if (_cachedSilkFsm == null)
            {
                _cachedSilkFsm = PlayMakerFSM.FindFsmOnGameObject(hc.gameObject, "Silk Specials");
                if (_cachedSilkFsm == null)
                {
                    foreach (PlayMakerFSM f in hc.GetComponentsInChildren<PlayMakerFSM>(true))
                    {
                        if (f != null && string.Equals(f.FsmName, "Silk Specials", StringComparison.Ordinal))
                        {
                            _cachedSilkFsm = f;
                            break;
                        }
                    }
                }
            }

            string silkState = _cachedSilkFsm != null ? (_cachedSilkFsm.ActiveStateName ?? string.Empty) : string.Empty;
            bool silkSkillStuck = !string.IsNullOrEmpty(silkState) &&
                                  !string.Equals(silkState, "Idle", StringComparison.OrdinalIgnoreCase) &&
                                  !string.Equals(silkState, "Init", StringComparison.OrdinalIgnoreCase) &&
                                  !string.Equals(silkState, "Inactive", StringComparison.OrdinalIgnoreCase);

            bool airGravityLocked = !hc.IsGravityApplied && !hc.cState.onGround && !hc.cState.wallSliding && !hc.cState.swimming;
            if ((silkSkillStuck || hc.controlReqlinquished || airGravityLocked) &&
                !hc.cState.dead &&
                !hc.cState.needolinPlayingMemory)
            {
                _heroRelinquishedTimer += Time.deltaTime;
                if (_heroRelinquishedTimer >= 2.4f)
                {
                    _heroRelinquishedTimer = 0f;
                    DreamGauntletPlugin.Log.LogWarning(
                        $"[DreamGauntletArena] Hero lock watchdog triggered: ctrl={hc.controlReqlinquished}, grav={hc.IsGravityApplied}, silk='{silkState}'.");

                    if (_cachedSilkFsm != null && silkSkillStuck)
                    {
                        if (!EnemySanitizer.TryJumpToAnyState(_cachedSilkFsm, "Cancel All", "Special End", "Cancel Frame", "Idle"))
                        {
                            _cachedSilkFsm.SendEvent("CANCEL");
                            _cachedSilkFsm.SendEvent("FINISHED");
                        }
                    }
                    EnemySanitizer.ReleaseHeroWoundLock(hc);
                }
            }
            else
            {
                _heroRelinquishedTimer = 0f;
            }
        }

        private void FixedUpdate()
        {
            if (_exiting || HeroController.instance == null)
                return;

            ClampHeroInsideArena(HeroController.instance);
        }

        private static void ClampHeroInsideArena(HeroController hc)
        {
            if (hc == null || hc.cState.dead)
                return;

            if (!string.Equals(SceneManager.GetActiveScene().name, "Memory_Ant_Queen", StringComparison.OrdinalIgnoreCase))
                return;

            Vector3 p = hc.transform.position;
            float clampedX = Mathf.Clamp(p.x, ArenaGeometry.LeftGateX, ArenaGeometry.RightGateX);
            float floorY = ArenaGeometry.SampleFloorY(clampedX);
            bool changed = false;

            // Only rescue horizontally if Hornet somehow clips strictly past the outer barrier walls
            if (p.x < ArenaGeometry.LeftGateX - 0.5f)
            {
                p.x = ArenaGeometry.LeftGateX + 0.6f;
                changed = true;
            }
            else if (p.x > ArenaGeometry.RightGateX + 0.5f)
            {
                p.x = ArenaGeometry.RightGateX - 0.6f;
                changed = true;
            }

            if (p.y < floorY - 1.2f)
            {
                p.y = floorY + 1.25f;
                changed = true;
                Rigidbody2D rb = hc.GetComponent<Rigidbody2D>();
                if (rb != null && rb.linearVelocity.y < 0f)
                    rb.linearVelocity = new Vector2(rb.linearVelocity.x, 0f);
            }
            else if (p.y > ArenaGeometry.CeilingY + 1.2f)
            {
                p.y = ArenaGeometry.CeilingY - 0.5f;
                changed = true;
            }

            if (changed)
                hc.transform.position = p;
        }

        private void SetExitPromptVisible(bool visible)
        {
            if (visible == _showingExitPrompt)
                return;

            _showingExitPrompt = visible;
            if (visible)
                MemoryMsgBox.AddText(this, LocalizationText.ExitGatePrompt());
            else
                MemoryMsgBox.RemoveText(this, 0.2f);
        }

        private IEnumerator RunGauntletRoutine()
        {
            GameManager gm = GameManager.instance;
            while (gm != null && gm.IsInSceneTransition)
                yield return null;

            yield return new WaitForSeconds(0.75f);

            int total = EnemyManifest.Entries.Length;
            int startWave = DreamGauntletPlugin.GetConfiguredStartWave();
            int startIndex = Mathf.Clamp(startWave - 1, 0, Math.Max(0, total - 1));
            bool isVoidMode = DreamGauntletSession.IsVoidMode;

            MemoryMsgBox.AddText(this, LocalizationText.ArenaIntro(total, isVoidMode));
            StartCoroutine(RemoveBannerAfterDelay(this, 3.0f));

            // Preload initial target scene cleanly before the starting wave spawns
            if (total > 0 && !string.Equals(EnemyManifest.Entries[startIndex].SourceScene, "memory_ant_queen", StringComparison.OrdinalIgnoreCase))
            {
                DreamGauntletSession.SceneCache.SetPins(EnemyManifest.Entries[startIndex].SourceScene, FindNextDistinctScene(startIndex));
                yield return DreamGauntletSession.SceneCache.EnsureSceneLoaded(EnemyManifest.Entries[startIndex].SourceScene);
            }

            for (int i = startIndex; i < total; i++)
            {
                if (_exiting)
                    yield break;

                HeroController hc = HeroController.instance;
                if (hc == null || hc.cState.dead)
                    yield break;

                EnemyManifestEntry entry = EnemyManifest.Entries[i];
                string displayName = LocalizationText.GetLocalizedEnemyName(entry);
                UpdateHud(i + 1, total, displayName);
                GauntletMusicDirector.EnsureTrackForWave(this, i + 1, isVoidMode);

                string nextDistinctScene = FindNextDistinctScene(i);
                bool isStashedScene = string.Equals(entry.SourceScene, "memory_ant_queen", StringComparison.OrdinalIgnoreCase);

                DreamGauntletSession.SceneCache.SetPins(
                    isStashedScene ? null : entry.SourceScene,
                    nextDistinctScene);

                if (!isStashedScene)
                    yield return DreamGauntletSession.SceneCache.EnsureSceneLoaded(entry.SourceScene);

                if (!string.IsNullOrEmpty(nextDistinctScene) &&
                    !DreamGauntletSession.SceneCache.IsLoaded(nextDistinctScene))
                {
                    StartCoroutine(DreamGauntletSession.SceneCache.EnsureSceneLoaded(nextDistinctScene));
                }

                if (i == total - 1)
                {
                    MemoryMsgBox.AddText(this, LocalizationText.ArenaFinalWave(isVoidMode));
                    StartCoroutine(RemoveBannerAfterDelay(this, 2.8f));
                    yield return new WaitForSeconds(1.0f);
                }

                GameObject template = isStashedScene
                    ? DreamGauntletSession.TryGetStashedTemplate(entry.ObjectPath, entry.JournalName)
                    : DreamGauntletSession.SceneCache.FindEnemyTemplate(
                        entry.SourceScene,
                        entry.ObjectPath,
                        entry.FromPool,
                        entry.JournalName);

                if (template == null)
                {
                    DreamGauntletPlugin.Log.LogWarning(
                        $"[DreamGauntletArena] Wave {i + 1}/{total} skipped missing template: {entry.JournalName} ({entry.SourceScene} :: {entry.ObjectPath})");
                    yield return new WaitForSeconds(0.25f);
                    continue;
                }

                hc = HeroController.instance;
                float heroX = hc != null ? hc.transform.position.x : ArenaGeometry.PlayerSpawnX;

                Vector2 spawnAnchor = EnemySanitizer.ChooseArenaAnchorPosition(heroX, entry.Movement);
                DreamSummonPortal portal = DreamSummonPortal.Create(spawnAnchor);
                yield return new WaitForSeconds(0.42f);

                if (_exiting)
                {
                    if (portal != null)
                        Destroy(portal.gameObject);
                    yield break;
                }

                HashSet<int> preWaveHms = SnapshotSceneHmIds();
                HashSet<int> preWaveRoots = SnapshotActiveSceneRootIds();

                GameObject activeEnemy = EnemySanitizer.SpawnWaveEnemy(
                    template,
                    entry,
                    heroX,
                    TrackCorpse,
                    out HealthManager hm,
                    spawnAnchor.x);

                if (portal != null)
                    portal.TriggerBurstAndFade();

                if (activeEnemy == null)
                {
                    DreamGauntletPlugin.Log.LogWarning(
                        $"[DreamGauntletArena] Wave {i + 1}/{total} failed instantiate: {entry.JournalName}");
                    yield return new WaitForSeconds(0.25f);
                    continue;
                }

                DreamGauntletPlugin.Log.LogInfo(
                    $"[DreamGauntletArena] Wave {i + 1}/{total} spawned: {entry.JournalName} ({entry.SourceScene})");

                _currentPrimaryHm = hm;
                _currentFatalNotified = false;

                bool defeated = false;
                HealthManager.DeathEvent onDeathHandler = () => { defeated = true; };
                if (hm != null)
                    hm.OnDeath += onDeathHandler;

                // Wait until enemy dies or Hornet dies/exits
                float zeroHpTimer = 0f;
                while (!defeated && !_exiting)
                {
                    hc = HeroController.instance;
                    if (hc == null || hc.cState.dead)
                        break;

                    if (_currentFatalNotified || activeEnemy == null || hm == null || hm.isDead)
                    {
                        defeated = true;
                        break;
                    }

                    if (hm.hp <= 0)
                    {
                        zeroHpTimer += Time.deltaTime;
                        if (zeroHpTimer >= 0.6f || !activeEnemy.activeInHierarchy)
                        {
                            defeated = true;
                            break;
                        }
                    }
                    else
                    {
                        zeroHpTimer = 0f;
                    }

                    yield return null;
                }

                if (hm != null)
                    hm.OnDeath -= onDeathHandler;
                _currentPrimaryHm = null;

                if (HeroController.instance != null && !HeroController.instance.cState.dead)
                    EnemySanitizer.ReleaseHeroWoundLock(HeroController.instance);

                if (defeated)
                {
                    int waveNum = i + 1;
                    DreamGauntletSession.RecordWaveDefeated(waveNum);
                    DreamGauntletPlugin.Log.LogInfo(
                        $"[DreamGauntletArena] Wave {waveNum}/{total} defeated: {entry.JournalName}");

                    if (waveNum % 25 == 0 && waveNum < total)
                    {
                        HeroController hero = HeroController.instance;
                        if (hero != null)
                        {
                            hero.AddHealth(2);
                            hero.AddSilk(3, true);
                        }
                        MemoryMsgBox.AddText(this, LocalizationText.MilestoneCleared(waveNum));
                        StartCoroutine(RemoveBannerAfterDelay(this, 2.6f));
                    }
                }

                if (_exiting || (HeroController.instance != null && HeroController.instance.cState.dead))
                    yield break;

                // Schedule cleanup of lingering empty enemy shell / respawning summon loop
                if (activeEnemy != null)
                {
                    bool specialDeath = hm != null && hm.hasSpecialDeath;
                    if (specialDeath)
                    {
                        foreach (Collider2D c in activeEnemy.GetComponentsInChildren<Collider2D>(true))
                            if (c != null) c.enabled = false;
                        foreach (DamageHero dh in activeEnemy.GetComponentsInChildren<DamageHero>(true))
                            if (dh != null) dh.damageDealt = 0;
                    }
                    StartCoroutine(CleanupDeadEnemyAfterDelay(activeEnemy, specialDeath ? 0.5f : 1.2f));
                }

                CleanupWaveMinions(preWaveHms, activeEnemy);
                StartCoroutine(CleanupWaveSceneDebrisAfterDelay(preWaveRoots, activeEnemy, 1.5f));

                float breather = (i == total - 2) ? 1.4f : 0.55f;
                if (i < total - 1)
                    yield return new WaitForSeconds(breather);
            }

            if (_exiting)
                yield break;

            // All foes defeated!
            DreamGauntletSession.RecordVictory(total);
            UpdateHud(total, total, LocalizationText.ArenaVictory(isVoidMode));
            MemoryMsgBox.AddText(this, LocalizationText.ArenaVictory(isVoidMode));
            DreamGauntletSession.QueueVictoryReward(DreamGauntletSession.ActiveCompletionReward);

            yield return new WaitForSeconds(2.8f);
            StartCoroutine(ExitToBellhartRoutine(victory: true));
        }

        private static string FindNextDistinctScene(int currentIndex)
        {
            string cur = EnemyManifest.Entries[currentIndex].SourceScene;
            for (int j = currentIndex + 1; j < EnemyManifest.Entries.Length; j++)
            {
                string next = EnemyManifest.Entries[j].SourceScene;
                if (!string.Equals(next, cur, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(next, "memory_ant_queen", StringComparison.OrdinalIgnoreCase))
                {
                    return next;
                }
            }
            return null;
        }

        private IEnumerator RemoveBannerAfterDelay(UnityEngine.Object source, float delay)
        {
            yield return new WaitForSeconds(delay);
            if (!_showingExitPrompt)
                MemoryMsgBox.RemoveText(source, 0.35f);
        }

        private void TrackCorpse(GameObject corpse)
        {
            if (corpse == null)
                return;

            _recentCorpses.Enqueue(corpse);
            while (_recentCorpses.Count > MaxActiveCorpses)
            {
                GameObject oldest = _recentCorpses.Dequeue();
                if (oldest != null)
                    Destroy(oldest);
            }

            // Destroy corpse cleanly before its source scene bundle unloads (prevents pink missing-material sprites)
            StartCoroutine(CleanupDeadEnemyAfterDelay(corpse, 1.2f));
        }

        private static HashSet<int> SnapshotSceneHmIds()
        {
            var ids = new HashSet<int>();
            foreach (HealthManager existing in FindObjectsByType<HealthManager>(FindObjectsSortMode.None))
            {
                if (existing != null)
                    ids.Add(existing.GetInstanceID());
            }
            return ids;
        }

        private static void CleanupWaveMinions(HashSet<int> preWaveHmIds, GameObject primaryEnemy)
        {
            if (preWaveHmIds == null)
                return;

            foreach (HealthManager hm in FindObjectsByType<HealthManager>(FindObjectsSortMode.None))
            {
                if (hm == null || hm.gameObject == null)
                    continue;

                if (preWaveHmIds.Contains(hm.GetInstanceID()))
                    continue;

                if (primaryEnemy != null &&
                    (hm.gameObject == primaryEnemy || hm.transform.IsChildOf(primaryEnemy.transform)))
                {
                    continue;
                }

                if (hm.GetComponentInParent<HeroController>() != null)
                    continue;

                Destroy(hm.gameObject);
            }
        }

        private static IEnumerator CleanupDeadEnemyAfterDelay(GameObject enemyGo, float delay)
        {
            yield return new WaitForSeconds(delay);
            if (enemyGo != null)
                Destroy(enemyGo);
        }

        private static HashSet<int> SnapshotActiveSceneRootIds()
        {
            var ids = new HashSet<int>();
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid())
                return ids;

            foreach (GameObject root in activeScene.GetRootGameObjects())
            {
                if (root != null)
                    ids.Add(root.GetInstanceID());
            }
            return ids;
        }

        private static IEnumerator CleanupWaveSceneDebrisAfterDelay(
            HashSet<int> preWaveRootIds,
            GameObject primaryEnemy,
            float delay)
        {
            yield return new WaitForSeconds(delay);
            if (preWaveRootIds == null)
                yield break;

            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() ||
                !string.Equals(activeScene.name, "Memory_Ant_Queen", StringComparison.OrdinalIgnoreCase))
            {
                yield break;
            }

            foreach (GameObject root in activeScene.GetRootGameObjects())
            {
                if (root == null || root == primaryEnemy)
                    continue;

                if (preWaveRootIds.Contains(root.GetInstanceID()))
                    continue;

                string n = root.name;
                if (n.StartsWith("DreamGauntlet", StringComparison.Ordinal) ||
                    n.StartsWith("DreamSummonPortal", StringComparison.Ordinal) ||
                    n.StartsWith("[DG]", StringComparison.Ordinal) ||
                    n.StartsWith("Audio Player", StringComparison.Ordinal))
                {
                    continue;
                }

                int layer = root.layer;
                if (layer == 5 || layer == 9 || layer == 16 || layer == 17 || layer == 20)
                    continue;

                if (root.GetComponentInParent<HeroController>() != null ||
                    root.GetComponentInChildren<DamageEnemies>(true) != null ||
                    root.GetComponentInChildren<RecoilEnemiesToRadius>(true) != null)
                {
                    continue;
                }

                if (n.IndexOf("Hero", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Hornet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Silk", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Spear", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Thread", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Rune", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Dart", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Nail", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Tool", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                if (ObjectPool.IsSpawned(root))
                    ObjectPool.Recycle(root);
                else
                    Destroy(root);
            }
        }

        private IEnumerator ExitToBellhartRoutine(bool victory)
        {
            if (_exiting)
                yield break;

            _exiting = true;
            SetExitPromptVisible(false);

            HeroController hc = HeroController.instance;
            if (hc != null)
            {
                hc.IgnoreInputWithoutReset();
                hc.RelinquishControl();
            }

            string returnGate = DreamGauntletSession.ActiveReturnGateName;
            Color fadeCol = DreamGauntletSession.IsVoidMode ? new Color(0.04f, 0.01f, 0.07f, 1f) : Color.white;
            ScreenFaderUtils.Fade(Color.clear, fadeCol, 0.85f);
            yield return new WaitForSeconds(0.9f);

            DreamGauntletSession.EndSession(victory);

            GameManager gm = GameManager.instance;
            if (gm != null)
            {
                gm.BeginSceneTransition(new GameManager.SceneLoadInfo
                {
                    SceneName = "Belltown",
                    EntryGateName = returnGate,
                    EntryDelay = 0f,
                    EntrySkip = false,
                    WaitForSceneTransitionCameraFade = true,
                    Visualization = GameManager.SceneLoadVisualizations.ThreadMemory,
                    PreventCameraFadeOut = false,
                    AlwaysUnloadUnusedAssets = true
                });
            }
        }

        private void OnDestroy()
        {
            GauntletMusicDirector.ReleaseAll();
            if (_instance == this)
                _instance = null;
            if (_hudCanvas != null)
                Destroy(_hudCanvas.gameObject);
        }

        private void BuildHud()
        {
            GameObject canvasGo = new GameObject("DreamGauntlet_HUD");
            _hudCanvas = canvasGo.AddComponent<Canvas>();
            _hudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _hudCanvas.sortingOrder = 100;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // Panel top-right
            GameObject panelGo = new GameObject("Panel");
            panelGo.transform.SetParent(canvasGo.transform, worldPositionStays: false);
            Image bg = panelGo.AddComponent<Image>();
            bg.color = new Color(0.06f, 0.06f, 0.09f, 0.72f);
            RectTransform panelRect = panelGo.GetComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(1f, 1f);
            panelRect.anchorMax = new Vector2(1f, 1f);
            panelRect.pivot = new Vector2(1f, 1f);
            panelRect.anchoredPosition = new Vector2(-34f, -30f);
            panelRect.sizeDelta = new Vector2(580f, 80f);

            // Thin silk / void top border line
            GameObject lineGo = new GameObject("TopAccent");
            lineGo.transform.SetParent(panelGo.transform, worldPositionStays: false);
            Image lineImg = lineGo.AddComponent<Image>();
            bool voidHud = DreamGauntletSession.IsVoidMode;
            lineImg.color = voidHud
                ? new Color(0.72f, 0.24f, 0.92f, 0.85f)
                : new Color(0.88f, 0.94f, 1f, 0.75f);
            RectTransform lineRect = lineGo.GetComponent<RectTransform>();
            lineRect.anchorMin = new Vector2(0f, 1f);
            lineRect.anchorMax = new Vector2(1f, 1f);
            lineRect.pivot = new Vector2(0.5f, 1f);
            lineRect.anchoredPosition = Vector2.zero;
            lineRect.sizeDelta = new Vector2(0f, 2f);

            // Progress bar track
            GameObject barBgGo = new GameObject("ProgressTrack");
            barBgGo.transform.SetParent(panelGo.transform, worldPositionStays: false);
            Image barBgImg = barBgGo.AddComponent<Image>();
            barBgImg.color = new Color(1f, 1f, 1f, 0.16f);
            RectTransform barBgRect = barBgGo.GetComponent<RectTransform>();
            barBgRect.anchorMin = new Vector2(0f, 0f);
            barBgRect.anchorMax = new Vector2(1f, 0f);
            barBgRect.pivot = new Vector2(0.5f, 0f);
            barBgRect.anchoredPosition = new Vector2(0f, 10f);
            barBgRect.sizeDelta = new Vector2(-32f, 7f);

            GameObject barFillGo = new GameObject("ProgressFill");
            barFillGo.transform.SetParent(barBgGo.transform, worldPositionStays: false);
            _progressFill = barFillGo.AddComponent<Image>();
            _progressFill.color = voidHud
                ? new Color(0.76f, 0.24f, 0.90f, 0.95f)
                : new Color(0.95f, 0.96f, 0.78f, 0.95f);
            RectTransform fillRect = barFillGo.GetComponent<RectTransform>();
            fillRect.anchorMin = new Vector2(0f, 0f);
            fillRect.anchorMax = new Vector2(0f, 1f);
            fillRect.pivot = new Vector2(0f, 0.5f);
            fillRect.anchoredPosition = Vector2.zero;
            fillRect.sizeDelta = Vector2.zero;

            // Text using Silksong's TMProOld font (auto-works with Persian mod!)
            TMP_FontAsset gameFont = FindGameTmpFont();
            GameObject textGo = new GameObject("WaveLabel");
            textGo.transform.SetParent(panelGo.transform, worldPositionStays: false);
            RectTransform textRect = textGo.AddComponent<RectTransform>();
            textRect.anchorMin = new Vector2(0f, 0.25f);
            textRect.anchorMax = new Vector2(1f, 1f);
            textRect.offsetMin = new Vector2(16f, 4f);
            textRect.offsetMax = new Vector2(-16f, -6f);

            if (gameFont != null)
            {
                _hudTmpText = textGo.AddComponent<TextMeshProUGUI>();
                _hudTmpText.font = gameFont;
                _hudTmpText.fontSize = 24f;
                _hudTmpText.alignment = TextAlignmentOptions.MidlineRight;
                _hudTmpText.color = new Color(0.95f, 0.96f, 0.98f, 1f);
                _hudTmpText.text = string.Empty;
            }
            else
            {
                _hudFallbackText = textGo.AddComponent<Text>();
                _hudFallbackText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                _hudFallbackText.fontSize = 21;
                _hudFallbackText.alignment = TextAnchor.MiddleRight;
                _hudFallbackText.color = new Color(0.95f, 0.96f, 0.98f, 1f);
                _hudFallbackText.text = string.Empty;
            }
        }

        private static TMP_FontAsset FindGameTmpFont()
        {
            TMP_Text[] allTexts = Resources.FindObjectsOfTypeAll<TMP_Text>();
            for (int i = 0; i < allTexts.Length; i++)
            {
                if (allTexts[i] != null && allTexts[i].font != null)
                    return allTexts[i].font;
            }
            return null;
        }

        private void UpdateHud(int currentOneBased, int total, string enemyName)
        {
            string label = LocalizationText.FormatHudLine(currentOneBased, total, enemyName, DreamGauntletSession.IsVoidMode);
            if (_hudTmpText != null)
                _hudTmpText.text = label;
            else if (_hudFallbackText != null)
                _hudFallbackText.text = label;

            if (_progressFill != null && total > 0)
            {
                float ratio = Mathf.Clamp01(currentOneBased / (float)total);
                RectTransform rt = _progressFill.rectTransform;
                rt.anchorMax = new Vector2(ratio, 1f);
            }
        }

        private static Sprite CreateCurtainSprite(int w, int h)
        {
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < h; y++)
            {
                float edgeY = 1f - Mathf.Pow(Mathf.Abs((y / (float)(h - 1)) * 2f - 1f), 3f);
                for (int x = 0; x < w; x++)
                {
                    float edgeX = 1f - Mathf.Abs((x / (float)(w - 1)) * 2f - 1f);
                    float a = Mathf.Clamp01(edgeX * edgeY);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 32f);
        }
    }

    internal sealed class DreamSummonPortal : MonoBehaviour
    {
        private static Sprite _cachedSigilSprite;
        private static Sprite _cachedGlowSprite;
        private static Sprite _cachedBeamSprite;

        private Transform _sigilTransform;
        private SpriteRenderer _sigilRenderer;
        private SpriteRenderer _glowRenderer;
        private SpriteRenderer _beamRenderer;
        private ParticleSystem _particles;

        private bool _bursting;
        private float _timer;

        public static DreamSummonPortal Create(Vector2 worldPos)
        {
            GameObject root = new GameObject("DreamGauntlet_SummonPortal");
            root.transform.position = new Vector3(worldPos.x, worldPos.y, -0.05f);
            SceneManager.MoveGameObjectToScene(root, SceneManager.GetActiveScene());

            DreamSummonPortal portal = root.AddComponent<DreamSummonPortal>();
            portal.BuildVisuals();
            return portal;
        }

        private void BuildVisuals()
        {
            EnsureSprites();

            GameObject beamGo = new GameObject("Beam");
            beamGo.transform.SetParent(transform, worldPositionStays: false);
            beamGo.transform.localPosition = new Vector3(0f, 1.2f, 0.02f);
            beamGo.transform.localScale = new Vector3(1.1f, 3.8f, 1f);
            _beamRenderer = beamGo.AddComponent<SpriteRenderer>();
            _beamRenderer.sprite = _cachedBeamSprite;
            _beamRenderer.color = new Color(0.86f, 0.94f, 1f, 0f);
            _beamRenderer.sortingOrder = 18;

            GameObject glowGo = new GameObject("Glow");
            glowGo.transform.SetParent(transform, worldPositionStays: false);
            glowGo.transform.localScale = new Vector3(0.4f, 0.4f, 1f);
            _glowRenderer = glowGo.AddComponent<SpriteRenderer>();
            _glowRenderer.sprite = _cachedGlowSprite;
            _glowRenderer.color = new Color(0.95f, 0.98f, 1f, 0f);
            _glowRenderer.sortingOrder = 19;

            GameObject sigilGo = new GameObject("Sigil");
            sigilGo.transform.SetParent(transform, worldPositionStays: false);
            sigilGo.transform.localScale = new Vector3(0.2f, 0.2f, 1f);
            _sigilTransform = sigilGo.transform;
            _sigilRenderer = sigilGo.AddComponent<SpriteRenderer>();
            _sigilRenderer.sprite = _cachedSigilSprite;
            _sigilRenderer.color = new Color(0.92f, 0.96f, 1f, 0f);
            _sigilRenderer.sortingOrder = 20;

            GameObject psGo = new GameObject("Motes");
            psGo.transform.SetParent(transform, worldPositionStays: false);
            _particles = psGo.AddComponent<ParticleSystem>();
            var main = _particles.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.24f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.85f, 0.95f, 1f, 0.9f),
                new Color(1f, 0.95f, 0.72f, 0.95f));
            main.maxParticles = 40;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = _particles.emission;
            emission.rateOverTime = 26f;

            var shape = _particles.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.9f;

            var pr = _particles.GetComponent<ParticleSystemRenderer>();
            if (pr != null)
            {
                Shader shader = Shader.Find("Sprites/Default");
                if (shader != null)
                {
                    Material mat = new Material(shader);
                    mat.mainTexture = _cachedGlowSprite.texture;
                    pr.material = mat;
                }
                pr.sortingOrder = 21;
            }
        }

        public void TriggerBurstAndFade()
        {
            if (_bursting)
                return;

            _bursting = true;
            _timer = 0f;

            if (_particles != null)
            {
                var emission = _particles.emission;
                emission.rateOverTime = 0f;
                _particles.Emit(22);
            }
        }

        private void Update()
        {
            _timer += Time.deltaTime;

            if (!_bursting)
            {
                float t = Mathf.Clamp01(_timer / 0.42f);
                float ease = 1f - Mathf.Pow(1f - t, 3f);

                if (_sigilTransform != null)
                {
                    float s = Mathf.Lerp(0.2f, 1.15f, ease);
                    _sigilTransform.localScale = new Vector3(s, s, 1f);
                    _sigilTransform.localRotation = Quaternion.Euler(0f, 0f, _timer * 140f);
                }

                if (_sigilRenderer != null)
                    _sigilRenderer.color = new Color(0.92f, 0.97f, 1f, ease * 0.95f);

                if (_glowRenderer != null)
                {
                    float gs = Mathf.Lerp(0.4f, 2.3f, ease);
                    _glowRenderer.transform.localScale = new Vector3(gs, gs, 1f);
                    _glowRenderer.color = new Color(1f, 0.98f, 0.86f, ease * 0.65f);
                }

                if (_beamRenderer != null)
                    _beamRenderer.color = new Color(0.88f, 0.95f, 1f, ease * 0.35f);
            }
            else
            {
                float t = Mathf.Clamp01(_timer / 0.30f);
                float alpha = 1f - t;

                if (_sigilTransform != null)
                {
                    float s = Mathf.Lerp(1.15f, 2.25f, t);
                    _sigilTransform.localScale = new Vector3(s, s, 1f);
                    _sigilTransform.localRotation = Quaternion.Euler(0f, 0f, _timer * 220f);
                }

                if (_sigilRenderer != null)
                    _sigilRenderer.color = new Color(1f, 1f, 0.92f, alpha * 0.9f);

                if (_glowRenderer != null)
                {
                    float gs = Mathf.Lerp(2.3f, 3.6f, t);
                    _glowRenderer.transform.localScale = new Vector3(gs, gs, 1f);
                    _glowRenderer.color = new Color(1f, 0.98f, 0.88f, alpha * 0.7f);
                }

                if (_beamRenderer != null)
                    _beamRenderer.color = new Color(1f, 0.98f, 0.92f, alpha * 0.3f);

                if (_timer >= 0.75f)
                    Destroy(gameObject);
            }
        }

        private static void EnsureSprites()
        {
            if (_cachedGlowSprite == null)
            {
                int size = 64;
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Bilinear;
                float half = (size - 1) * 0.5f;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float dx = (x - half) / half;
                        float dy = (y - half) / half;
                        float r = Mathf.Sqrt(dx * dx + dy * dy);
                        float a = Mathf.Clamp01(1f - r);
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a * a));
                    }
                }
                tex.Apply();
                _cachedGlowSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 48f);
            }

            if (_cachedSigilSprite == null)
            {
                int size = 128;
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Bilinear;
                float half = (size - 1) * 0.5f;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float nx = (x - half) / half;
                        float ny = (y - half) / half;
                        float r = Mathf.Sqrt(nx * nx + ny * ny);
                        float diamond = Mathf.Abs(nx) + Mathf.Abs(ny);

                        bool outerRing = Mathf.Abs(r - 0.85f) < 0.045f;
                        bool innerRing = Mathf.Abs(r - 0.50f) < 0.035f;
                        bool diamondRing = Mathf.Abs(diamond - 0.72f) < 0.045f;
                        float a = (outerRing || diamondRing) ? 0.95f : (innerRing ? 0.65f : 0f);
                        tex.SetPixel(x, y, a > 0f ? new Color(1f, 1f, 1f, a) : Color.clear);
                    }
                }
                tex.Apply();
                _cachedSigilSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 64f);
            }

            if (_cachedBeamSprite == null)
            {
                int w = 32, h = 64;
                Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Bilinear;
                for (int y = 0; y < h; y++)
                {
                    float ey = 1f - Mathf.Pow(Mathf.Abs((y / (float)(h - 1)) * 2f - 1f), 2.5f);
                    for (int x = 0; x < w; x++)
                    {
                        float ex = 1f - Mathf.Abs((x / (float)(w - 1)) * 2f - 1f);
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(ex * ex * ey)));
                    }
                }
                tex.Apply();
                _cachedBeamSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 32f);
            }
        }
    }
}
