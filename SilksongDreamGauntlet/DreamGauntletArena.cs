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

        private readonly HashSet<HealthManager> _activeWaveHms = new HashSet<HealthManager>();
        private readonly HashSet<int> _fatalNotifiedHmIds = new HashSet<int>();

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

        private GameObject _countSelectorRoot;
        private TMP_Text _countValueTmp;
        private Text _countValueFallback;
        private int _selectedEnemyCount = 1;

        public static void NotifyEnemyFatalDamage(HealthManager hm)
        {
            if (_instance == null || hm == null)
                return;

            if (_instance._activeWaveHms.Contains(hm) ||
                hm.gameObject.name.StartsWith("[DG]", StringComparison.Ordinal))
            {
                _instance._fatalNotifiedHmIds.Add(hm.GetInstanceID());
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

            // Pre-run selector: how many clones of each enemy should spawn (default 1, up to MaxEnemiesPerWave).
            yield return SelectEnemyCountRoutine();
            if (_exiting)
                yield break;

            int enemiesPerWave = Mathf.Clamp(_selectedEnemyCount, 1, DreamGauntletPlugin.MaxEnemiesPerWave);

            int total = EnemyManifest.Entries.Length;
            int startWave = DreamGauntletPlugin.GetConfiguredStartWave();
            int startIndex = Mathf.Clamp(startWave - 1, 0, Math.Max(0, total - 1));
            bool fullRun = startIndex == 0;
            bool isVoidMode = DreamGauntletSession.IsVoidMode;

            MemoryMsgBox.AddText(this, LocalizationText.ArenaIntro(total, isVoidMode, enemiesPerWave));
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
                UpdateHud(i + 1, total, displayName, enemiesPerWave);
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
                List<float> spawnXs = ChooseWaveSpawnXs(heroX, spawnAnchor.x, enemiesPerWave);
                DreamSummonPortal portal = DreamSummonPortal.Create(new Vector2(spawnXs[0], spawnAnchor.y));
                yield return new WaitForSeconds(0.42f);

                if (_exiting)
                {
                    if (portal != null)
                        Destroy(portal.gameObject);
                    yield break;
                }

                HashSet<int> preWaveHms = SnapshotSceneHmIds();
                HashSet<int> preWaveRoots = SnapshotActiveSceneRootIds();

                _activeWaveHms.Clear();
                _fatalNotifiedHmIds.Clear();

                List<GameObject> waveEnemies = new List<GameObject>(spawnXs.Count);
                List<HealthManager> waveHms = new List<HealthManager>(spawnXs.Count);
                for (int k = 0; k < spawnXs.Count; k++)
                {
                    GameObject clone = EnemySanitizer.SpawnWaveEnemy(
                        template,
                        entry,
                        heroX,
                        TrackCorpse,
                        out HealthManager cloneHm,
                        spawnXs[k]);

                    if (clone == null)
                        continue;

                    if (cloneHm == null)
                    {
                        // Without a HealthManager the enemy can never be defeated; skip the clone instead of
                        // auto-counting it as defeated on the very first frame.
                        DreamGauntletPlugin.Log.LogError(
                            $"[DreamGauntletArena] Wave {i + 1}/{total} template has no HealthManager: {entry.JournalName} ({entry.SourceScene} :: {entry.ObjectPath}) — skipping clone.");
                        Destroy(clone);
                        continue;
                    }

                    waveEnemies.Add(clone);
                    waveHms.Add(cloneHm);
                    _activeWaveHms.Add(cloneHm);
                }

                if (portal != null)
                    portal.TriggerBurstAndFade();

                if (waveEnemies.Count == 0)
                {
                    DreamGauntletPlugin.Log.LogWarning(
                        $"[DreamGauntletArena] Wave {i + 1}/{total} failed instantiate: {entry.JournalName}");
                    _activeWaveHms.Clear();
                    yield return new WaitForSeconds(0.25f);
                    continue;
                }

                DreamGauntletPlugin.Log.LogInfo(
                    $"[DreamGauntletArena] Wave {i + 1}/{total} spawned: {entry.JournalName} x{waveEnemies.Count} ({entry.SourceScene})");

                int enemyTotal = waveEnemies.Count;
                bool[] enemyDeathEvent = new bool[enemyTotal];
                bool[] enemyCounted = new bool[enemyTotal];
                float[] zeroHpTimers = new float[enemyTotal];
                float[] specialDeathTimers = new float[enemyTotal];
                List<HealthManager.DeathEvent> deathHandlers = new List<HealthManager.DeathEvent>(enemyTotal);
                for (int k = 0; k < enemyTotal; k++)
                {
                    int idx = k;
                    HealthManager.DeathEvent handler = () => { enemyDeathEvent[idx] = true; };
                    deathHandlers.Add(handler);
                    waveHms[k].OnDeath += handler;
                }

                int remaining = enemyTotal;

                // Wait until every clone of this wave is defeated, or Hornet dies/exits
                while (remaining > 0 && !_exiting)
                {
                    hc = HeroController.instance;
                    if (hc == null || hc.cState.dead)
                        break;

                    float dt = Time.deltaTime;
                    for (int k = 0; k < enemyTotal; k++)
                    {
                        if (enemyCounted[k])
                            continue;

                        HealthManager ehm = waveHms[k];
                        GameObject ego = waveEnemies[k];
                        bool dead = enemyDeathEvent[k] || ehm == null || ego == null || ehm.isDead ||
                                    _fatalNotifiedHmIds.Contains(ehm.GetInstanceID());

                        if (!dead && ehm.hp <= 0)
                        {
                            if (ehm.hasSpecialDeath && !ehm.isDead)
                            {
                                // Scripted death sequence: wait for isDead, but never hang forever if the
                                // boss script cannot finish inside the arena.
                                specialDeathTimers[k] += dt;
                                if (specialDeathTimers[k] >= 12f)
                                {
                                    DreamGauntletPlugin.Log.LogWarning(
                                        $"[DreamGauntletArena] Wave {i + 1}/{total} special-death enemy stayed at 0 HP for 12s; counting as defeated: {entry.JournalName}");
                                    dead = true;
                                }
                            }
                            else
                            {
                                zeroHpTimers[k] += dt;
                                if (zeroHpTimers[k] >= 0.6f || (ego != null && !ego.activeInHierarchy))
                                    dead = true;
                            }
                        }
                        else
                        {
                            zeroHpTimers[k] = 0f;
                            specialDeathTimers[k] = 0f;
                        }

                        if (dead)
                        {
                            enemyCounted[k] = true;
                            remaining--;
                        }
                    }

                    yield return null;
                }

                for (int k = 0; k < enemyTotal; k++)
                {
                    if (waveHms[k] != null && deathHandlers[k] != null)
                    {
                        try { waveHms[k].OnDeath -= deathHandlers[k]; } catch { }
                    }
                }
                _activeWaveHms.Clear();
                _fatalNotifiedHmIds.Clear();

                bool defeated = remaining == 0 && !_exiting &&
                                (HeroController.instance == null || !HeroController.instance.cState.dead);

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

                // Schedule cleanup of lingering empty enemy shells / respawning summon loops
                for (int k = 0; k < enemyTotal; k++)
                {
                    GameObject enemyGo = waveEnemies[k];
                    if (enemyGo == null)
                        continue;

                    HealthManager ehm = waveHms[k];
                    bool specialDeath = ehm != null && ehm.hasSpecialDeath;
                    if (specialDeath)
                    {
                        foreach (Collider2D c in enemyGo.GetComponentsInChildren<Collider2D>(true))
                            if (c != null) c.enabled = false;
                        foreach (DamageHero dh in enemyGo.GetComponentsInChildren<DamageHero>(true))
                            if (dh != null) dh.damageDealt = 0;
                    }
                    StartCoroutine(CleanupDeadEnemyAfterDelay(enemyGo, specialDeath ? 0.5f : 1.2f));
                }

                CleanupWaveMinions(preWaveHms, waveEnemies);
                StartCoroutine(CleanupWaveSceneDebrisAfterDelay(preWaveRoots, waveEnemies, 1.5f));

                float breather = (i == total - 2) ? 1.4f : 0.55f;
                if (i < total - 1)
                    yield return new WaitForSeconds(breather);
            }

            if (_exiting)
                yield break;

            // All foes defeated!
            if (fullRun)
            {
                DreamGauntletSession.RecordVictory(total);
                DreamGauntletSession.QueueVictoryReward(DreamGauntletSession.ActiveCompletionReward);
            }
            else
            {
                DreamGauntletPlugin.Log.LogInfo(
                    $"[DreamGauntletArena] Test run started at wave {startWave}; clear count and reward are not granted.");
            }
            UpdateHud(total, total, LocalizationText.ArenaVictory(isVoidMode));
            MemoryMsgBox.AddText(this, LocalizationText.ArenaVictory(isVoidMode));

            yield return new WaitForSeconds(2.8f);
            StartCoroutine(ExitToBellhartRoutine(victory: true, grantReward: fullRun));
        }

        private static readonly float[] _multiSpawnXs = { 138.2f, 143.4f, 148.5f, 153.6f, 158.8f };

        private static List<float> ChooseWaveSpawnXs(float heroX, float fallbackX, int count)
        {
            var result = new List<float>(count);
            if (count <= 1)
            {
                result.Add(fallbackX);
                return result;
            }

            // Pick the slots farthest from Hornet so clones never materialise on top of the player.
            var candidates = new List<float>(_multiSpawnXs);
            var picked = new List<float>(count);
            while (picked.Count < count && candidates.Count > 0)
            {
                int bestIdx = 0;
                float bestDist = -1f;
                for (int i = 0; i < candidates.Count; i++)
                {
                    float dist = Mathf.Abs(candidates[i] - heroX);
                    if (dist > bestDist)
                    {
                        bestDist = dist;
                        bestIdx = i;
                    }
                }
                picked.Add(candidates[bestIdx]);
                candidates.RemoveAt(bestIdx);
            }

            picked.Sort();
            result.AddRange(picked);
            return result;
        }

        private IEnumerator SelectEnemyCountRoutine()
        {
            _selectedEnemyCount = DreamGauntletPlugin.GetConfiguredEnemyCount();
            UpdateEnemyCountValueText();
            if (_countSelectorRoot != null)
                _countSelectorRoot.SetActive(true);

            float armTimer = 0.35f;
            while (!_exiting)
            {
                GameManager gm = GameManager.instance;
                HeroController hc = HeroController.instance;
                if (gm == null || hc == null || hc.cState.dead)
                    break;

                if (armTimer > 0f)
                {
                    armTimer -= Time.unscaledDeltaTime;
                }
                else if (!gm.IsGamePaused())
                {
                    HeroActions actions = gm.inputHandler != null ? gm.inputHandler.inputActions : null;
                    if (actions != null)
                    {
                        bool changed = false;
                        if (actions.Left.WasPressed)
                        {
                            _selectedEnemyCount = _selectedEnemyCount <= 1
                                ? DreamGauntletPlugin.MaxEnemiesPerWave
                                : _selectedEnemyCount - 1;
                            changed = true;
                        }
                        else if (actions.Right.WasPressed)
                        {
                            _selectedEnemyCount = _selectedEnemyCount >= DreamGauntletPlugin.MaxEnemiesPerWave
                                ? 1
                                : _selectedEnemyCount + 1;
                            changed = true;
                        }

                        if (changed)
                        {
                            UpdateEnemyCountValueText();
                            armTimer = 0.1f;
                        }

                        if (actions.Jump.WasPressed || actions.Attack.WasPressed || actions.MenuSubmit.WasPressed)
                            break;
                    }
                }

                yield return null;
            }

            if (_countSelectorRoot != null)
                _countSelectorRoot.SetActive(false);
            DreamGauntletPlugin.SetConfiguredEnemyCount(_selectedEnemyCount);
        }

        private void BuildEnemyCountSelector()
        {
            if (_hudCanvas == null)
                return;

            GameObject root = new GameObject("EnemyCountSelector");
            root.transform.SetParent(_hudCanvas.transform, worldPositionStays: false);
            RectTransform rootRect = root.AddComponent<RectTransform>();
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            _countSelectorRoot = root;

            // Dim backdrop
            GameObject dimGo = new GameObject("Dim");
            dimGo.transform.SetParent(root.transform, worldPositionStays: false);
            Image dim = dimGo.AddComponent<Image>();
            dim.color = new Color(0.02f, 0.02f, 0.04f, 0.55f);
            RectTransform dimRect = dimGo.GetComponent<RectTransform>();
            dimRect.anchorMin = Vector2.zero;
            dimRect.anchorMax = Vector2.one;
            dimRect.offsetMin = Vector2.zero;
            dimRect.offsetMax = Vector2.zero;

            // Centered card
            GameObject cardGo = new GameObject("Card");
            cardGo.transform.SetParent(root.transform, worldPositionStays: false);
            Image card = cardGo.AddComponent<Image>();
            card.color = new Color(0.07f, 0.07f, 0.11f, 0.94f);
            RectTransform cardRect = cardGo.GetComponent<RectTransform>();
            cardRect.anchorMin = new Vector2(0.5f, 0.5f);
            cardRect.anchorMax = new Vector2(0.5f, 0.5f);
            cardRect.pivot = new Vector2(0.5f, 0.5f);
            cardRect.sizeDelta = new Vector2(720f, 300f);
            cardRect.anchoredPosition = Vector2.zero;

            bool voidMode = DreamGauntletSession.IsVoidMode;
            GameObject accentGo = new GameObject("Accent");
            accentGo.transform.SetParent(cardGo.transform, worldPositionStays: false);
            Image accent = accentGo.AddComponent<Image>();
            accent.color = voidMode
                ? new Color(0.72f, 0.24f, 0.92f, 0.9f)
                : new Color(0.88f, 0.94f, 1f, 0.8f);
            RectTransform accentRect = accentGo.GetComponent<RectTransform>();
            accentRect.anchorMin = new Vector2(0f, 1f);
            accentRect.anchorMax = new Vector2(1f, 1f);
            accentRect.pivot = new Vector2(0.5f, 1f);
            accentRect.anchoredPosition = Vector2.zero;
            accentRect.sizeDelta = new Vector2(0f, 3f);

            CreateSelectorText(
                cardGo.transform,
                "Title",
                LocalizationText.EnemyCountTitle(),
                32f,
                TextAlignmentOptions.Center,
                TextAnchor.MiddleCenter,
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(24f, -66f),
                new Vector2(-24f, -26f),
                new Color(0.95f, 0.96f, 0.99f, 1f),
                out _,
                out _);

            CreateSelectorText(
                cardGo.transform,
                "Value",
                "x1",
                72f,
                TextAlignmentOptions.Center,
                TextAnchor.MiddleCenter,
                new Vector2(0f, 0.5f),
                new Vector2(1f, 0.5f),
                new Vector2(24f, -62f),
                new Vector2(-24f, 62f),
                voidMode ? new Color(0.88f, 0.62f, 1f, 1f) : new Color(1f, 0.95f, 0.78f, 1f),
                out _countValueTmp,
                out _countValueFallback);

            CreateSelectorText(
                cardGo.transform,
                "Hint",
                LocalizationText.EnemyCountHint(),
                22f,
                TextAlignmentOptions.Center,
                TextAnchor.MiddleCenter,
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(24f, 22f),
                new Vector2(-24f, 76f),
                new Color(0.80f, 0.84f, 0.92f, 1f),
                out _,
                out _);

            root.SetActive(false);
        }

        private void CreateSelectorText(
            Transform parent,
            string name,
            string text,
            float fontSize,
            TextAlignmentOptions tmpAlignment,
            TextAnchor legacyAlignment,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 offsetMin,
            Vector2 offsetMax,
            Color color,
            out TMP_Text tmpText,
            out Text legacyText)
        {
            tmpText = null;
            legacyText = null;

            GameObject textGo = new GameObject(name);
            textGo.transform.SetParent(parent, worldPositionStays: false);
            RectTransform rect = textGo.AddComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;

            if (_hudTmpText != null && _hudTmpText.font != null)
            {
                tmpText = textGo.AddComponent<TextMeshProUGUI>();
                tmpText.font = _hudTmpText.font;
                tmpText.fontSize = fontSize;
                tmpText.alignment = tmpAlignment;
                tmpText.color = color;
                tmpText.text = text;
            }
            else
            {
                legacyText = textGo.AddComponent<Text>();
                legacyText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                legacyText.fontSize = Mathf.RoundToInt(fontSize * 0.8f);
                legacyText.alignment = legacyAlignment;
                legacyText.color = color;
                legacyText.text = text;
            }
        }

        private void UpdateEnemyCountValueText()
        {
            string value = $"x{Mathf.Clamp(_selectedEnemyCount, 1, DreamGauntletPlugin.MaxEnemiesPerWave)}";
            if (_countValueTmp != null)
                _countValueTmp.text = value;
            else if (_countValueFallback != null)
                _countValueFallback.text = value;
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

        private static void CleanupWaveMinions(HashSet<int> preWaveHmIds, List<GameObject> primaryEnemies)
        {
            if (preWaveHmIds == null)
                return;

            foreach (HealthManager hm in FindObjectsByType<HealthManager>(FindObjectsSortMode.None))
            {
                if (hm == null || hm.gameObject == null)
                    continue;

                if (preWaveHmIds.Contains(hm.GetInstanceID()))
                    continue;

                bool isPrimary = false;
                if (primaryEnemies != null)
                {
                    for (int i = 0; i < primaryEnemies.Count; i++)
                    {
                        GameObject primary = primaryEnemies[i];
                        if (primary != null &&
                            (hm.gameObject == primary || hm.transform.IsChildOf(primary.transform)))
                        {
                            isPrimary = true;
                            break;
                        }
                    }
                }
                if (isPrimary)
                    continue;

                if (hm.GetComponentInParent<HeroController>() != null)
                    continue;

                string hmName = hm.gameObject.name ?? string.Empty;
                if (hmName.StartsWith("Hero", StringComparison.OrdinalIgnoreCase) ||
                    hmName.StartsWith("Hornet", StringComparison.OrdinalIgnoreCase) ||
                    hmName.IndexOf("Silk", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    hmName.IndexOf("Cogfly", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    hmName.IndexOf("Wingman", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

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
            List<GameObject> primaryEnemies,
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
                if (root == null)
                    continue;

                if (primaryEnemies != null && primaryEnemies.Contains(root))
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

        private IEnumerator ExitToBellhartRoutine(bool victory, bool grantReward = false)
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

            DreamGauntletSession.EndSession(victory && grantReward);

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

            BuildEnemyCountSelector();
        }

        private static TMP_FontAsset _cachedGameFont;

        private static TMP_FontAsset FindGameTmpFont()
        {
            if (_cachedGameFont != null)
                return _cachedGameFont;

            TMP_FontAsset fallback = null;
            TMP_Text[] allTexts = Resources.FindObjectsOfTypeAll<TMP_Text>();
            for (int i = 0; i < allTexts.Length; i++)
            {
                TMP_Text t = allTexts[i];
                if (t == null || t.font == null)
                    continue;

                // Prefer a font used by persistent (DontDestroyOnLoad) UI so it survives cached scene eviction.
                GameObject go = t.gameObject;
                if (go != null && go.scene.IsValid() &&
                    string.Equals(go.scene.name, "DontDestroyOnLoad", StringComparison.OrdinalIgnoreCase))
                {
                    _cachedGameFont = t.font;
                    return _cachedGameFont;
                }

                if (fallback == null)
                    fallback = t.font;
            }

            _cachedGameFont = fallback;
            return _cachedGameFont;
        }

        private void UpdateHud(int currentOneBased, int total, string enemyName, int enemiesPerWave = 1)
        {
            string label = LocalizationText.FormatHudLine(currentOneBased, total, enemyName, DreamGauntletSession.IsVoidMode, enemiesPerWave);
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

        private static Sprite _cachedCurtainSprite;

        private static Sprite CreateCurtainSprite(int w, int h)
        {
            if (_cachedCurtainSprite != null)
                return _cachedCurtainSprite;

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
            _cachedCurtainSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 32f);
            return _cachedCurtainSprite;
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
                if (_cachedParticleMaterial == null)
                {
                    Shader shader = Shader.Find("Sprites/Default");
                    if (shader != null)
                    {
                        _cachedParticleMaterial = new Material(shader);
                        _cachedParticleMaterial.mainTexture = _cachedGlowSprite.texture;
                    }
                }
                if (_cachedParticleMaterial != null)
                    pr.sharedMaterial = _cachedParticleMaterial;
                pr.sortingOrder = 21;
            }
        }

        private static Material _cachedParticleMaterial;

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
