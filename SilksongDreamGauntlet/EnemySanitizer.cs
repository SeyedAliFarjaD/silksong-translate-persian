using System;
using System.Collections;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using UnityEngine;

namespace SilksongDreamGauntlet
{
    internal static class ArenaGeometry
    {
        public const float LeftGateX = 134.2f;
        public const float RightGateX = 163.2f;
        public const float ArenaMinX = 135.2f;
        public const float ArenaMaxX = 162.2f;
        public const float ArenaCenterX = 148.5f;
        public const float DefaultFloorY = 18.0f;
        public const float CeilingY = 31.6f;
        public const float PlayerSpawnX = 145.0f;
        public const float ExitDoorX = 136.5f;
        public const float MinHeroDistance = 6.5f;
        public const int TerrainLayer = 8;
        public const int TerrainMask = 1 << TerrainLayer;

        public static float SampleFloorY(float x, float fallback = DefaultFloorY)
        {
            RaycastHit2D hit = Physics2D.Raycast(
                new Vector2(x, 26.0f),
                Vector2.down,
                14.0f,
                TerrainMask);

            if (hit.collider != null && hit.point.y > 14.0f && hit.point.y < 24.5f)
                return hit.point.y;

            return fallback;
        }
    }

    internal sealed class ArenaEnemyGuard : MonoBehaviour
    {
        private HealthManager _hm;
        private Rigidbody2D _rb;
        private EnemyMovementKind _movement;
        private float _spawnAge;
        private float _nextWakeCheck = 0.05f;
        private int _wakeAttempts;
        private bool _loggedDiagnostic;
        private float _floorY;
        private float _feetOffset = 0.75f;
        private float _recoverStuckTimer;
        private string _lastRecoverState;
        private PlayMakerFSM _cachedControlFsm;
        private PlayMakerFSM _cachedHeroWoundFsm;
        private float _heroWoundTimer;
        private float _heroWoundEnemyFreeTimer;

        public Action<GameObject> OnCorpseTracked;

        public float FeetOffset => _feetOffset;

        public void Configure(HealthManager hm, EnemyMovementKind movement, float floorY, Action<GameObject> onCorpseTracked)
        {
            _hm = hm;
            _rb = GetComponent<Rigidbody2D>();
            _movement = movement;
            _floorY = floorY;
            OnCorpseTracked = onCorpseTracked;
            _feetOffset = MeasureFeetOffset();

            foreach (EnemyDeathEffects ede in GetComponentsInChildren<EnemyDeathEffects>(true))
            {
                if (ede != null)
                    ede.CorpseEmitted += HandleCorpseEmitted;
            }
        }

        private void Start()
        {
            StartCoroutine(RevealAfterInitRoutine());
        }

        private IEnumerator RevealAfterInitRoutine()
        {
            yield return null;
            yield return null;
            yield return null;

            RefreshFeetOffsetFromBounds();

            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                if (r != null)
                    r.forceRenderingOff = false;
            }

            foreach (SpriteFlash sf in GetComponentsInChildren<SpriteFlash>(true))
            {
                if (sf != null)
                    sf.flashDreamImpact();
            }
        }

        public float MeasureFeetOffset()
        {
            float maxOffset = 0.75f;
            Collider2D col = GetComponent<Collider2D>();
            if (col is BoxCollider2D box)
                maxOffset = Mathf.Abs(box.size.y * 0.5f) - box.offset.y;
            else if (col is CircleCollider2D circle)
                maxOffset = circle.radius - circle.offset.y;
            else if (col is CapsuleCollider2D cap)
                maxOffset = Mathf.Abs(cap.size.y * 0.5f) - cap.offset.y;
            else if (col != null && col.enabled)
                maxOffset = Mathf.Max(0.25f, transform.position.y - col.bounds.min.y);
            else
            {
                tk2dBaseSprite spr = GetComponent<tk2dBaseSprite>();
                if (spr != null)
                {
                    Bounds b = spr.GetBounds();
                    if (b.size.y > 0.2f)
                        maxOffset = -(b.min.y * Mathf.Abs(transform.localScale.y));
                }
            }

            return Mathf.Clamp(maxOffset, 0.25f, 4.5f);
        }

        public void RefreshFeetOffsetFromBounds()
        {
            float minY = float.MaxValue;
            foreach (Collider2D c in GetComponentsInChildren<Collider2D>(false))
            {
                if (c != null && c.enabled && !c.isTrigger && c.bounds.min.y < minY)
                    minY = c.bounds.min.y;
            }
            if (minY < float.MaxValue)
                _feetOffset = Mathf.Clamp(transform.position.y - minY, 0.25f, 4.5f);
            else
                _feetOffset = MeasureFeetOffset();
        }

        private void HandleCorpseEmitted(GameObject corpse)
        {
            if (corpse != null)
                OnCorpseTracked?.Invoke(corpse);
        }

        private void OnDestroy()
        {
            foreach (EnemyDeathEffects ede in GetComponentsInChildren<EnemyDeathEffects>(true))
            {
                if (ede != null)
                    ede.CorpseEmitted -= HandleCorpseEmitted;
            }
        }

        private void Update()
        {
            _spawnAge += Time.deltaTime;
            if (_spawnAge >= _nextWakeCheck && _wakeAttempts < 10)
            {
                _wakeAttempts++;
                _nextWakeCheck = _spawnAge + (_wakeAttempts < 5 ? 0.30f : 0.75f);
                EnemySanitizer.WakeEnemyBehaviours(gameObject, _hm, _movement, _spawnAge >= 1.2f);
            }

            if (!_loggedDiagnostic && _spawnAge >= 2.0f)
            {
                _loggedDiagnostic = true;
                Renderer r = GetComponentInChildren<Renderer>(true);
                PlayMakerFSM controlFsm = FindPrimaryFsm();
                DreamGauntletPlugin.Log.LogInfo(
                    $"[ArenaEnemyGuard] '{name}' @2s: pos={transform.position}, rend={r != null && r.enabled}, inv={_hm != null && _hm.IsInvincible}, hp={_hm?.hp}, fsm={controlFsm?.ActiveStateName}");
            }

            UpdateStuckStateAndWoundWatchdogs();
        }

        private PlayMakerFSM FindPrimaryFsm()
        {
            if (_cachedControlFsm != null)
                return _cachedControlFsm;

            foreach (PlayMakerFSM f in GetComponents<PlayMakerFSM>())
            {
                if (f != null && (f.FsmName == "Control" || f.FsmName == "Behaviour" || f.FsmName == "Attack" || f.FsmName == "Bouncer Control" || f.FsmName == "pilgrim_behaviour"))
                {
                    _cachedControlFsm = f;
                    break;
                }
            }
            return _cachedControlFsm;
        }

        private void UpdateStuckStateAndWoundWatchdogs()
        {
            PlayMakerFSM primary = FindPrimaryFsm();
            string activeState = primary != null ? (primary.ActiveStateName ?? string.Empty) : string.Empty;

            if (string.Equals(activeState, "Multihit Recover", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(activeState, "Land 2", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(activeState, "Jump In End", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(_lastRecoverState, activeState, StringComparison.Ordinal))
                    _recoverStuckTimer += Time.deltaTime;
                else
                {
                    _lastRecoverState = activeState;
                    _recoverStuckTimer = 0f;
                }

                if (_recoverStuckTimer >= 0.85f)
                {
                    _recoverStuckTimer = 0f;
                    if (_hm != null && _hm.IsInvincible && _hm.InvincibleFromDirection == 0)
                        _hm.IsInvincible = false;

                    if (EnemySanitizer.TryJumpToAnyState(primary, "Chase", "Start Walker", "Walking", "Idle") &&
                        _rb != null && _movement != EnemyMovementKind.Flyer && _rb.bodyType == RigidbodyType2D.Kinematic)
                    {
                        _rb.bodyType = RigidbodyType2D.Dynamic;
                    }
                }
            }
            else if (string.Equals(activeState, "Dig Pause", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(activeState, "Dig In End", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(activeState, "Ambush Ready", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(_lastRecoverState, activeState, StringComparison.Ordinal))
                    _recoverStuckTimer += Time.deltaTime;
                else
                {
                    _lastRecoverState = activeState;
                    _recoverStuckTimer = 0f;
                }

                if (_recoverStuckTimer >= 2.0f)
                {
                    _recoverStuckTimer = 0f;
                    float floor = ArenaGeometry.SampleFloorY(transform.position.x, _floorY);
                    Vector3 p = transform.position;
                    p.x = Mathf.Clamp(p.x, ArenaGeometry.ArenaMinX + 1.5f, ArenaGeometry.ArenaMaxX - 1.5f);
                    p.y = Mathf.Max(p.y, floor + _feetOffset + 0.1f);
                    transform.position = p;

                    EnemySanitizer.TryJumpToAnyState(primary, "Dig Out Antic", "Dig Out 1", "Idle", "Move Choice");
                    EnemySanitizer.WakeEnemyBehaviours(gameObject, _hm, _movement, true);
                }
            }
            else if (string.Equals(activeState, "Get Teleplane", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(activeState, "Tele Type", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(activeState, "Choose TelePoint", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(activeState, "Retry", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(activeState, "Cancel Pause", StringComparison.OrdinalIgnoreCase))
            {
                // Accumulate across teleport-retry states instead of resetting per loop transition
                _lastRecoverState = activeState;
                _recoverStuckTimer += Time.deltaTime;

                if (_recoverStuckTimer >= 1.8f)
                {
                    _recoverStuckTimer = 0f;
                    float heroX = HeroController.instance != null ? HeroController.instance.transform.position.x : ArenaGeometry.PlayerSpawnX;
                    float targetX = heroX < 147.5f ? 155.5f : 139.5f;
                    float floor = ArenaGeometry.SampleFloorY(targetX, _floorY);
                    transform.position = new Vector3(targetX, floor + _feetOffset + 0.12f, 0f);
                    gameObject.layer = 11;

                    if (_rb != null && _movement != EnemyMovementKind.Flyer && _rb.bodyType == RigidbodyType2D.Kinematic)
                        _rb.bodyType = RigidbodyType2D.Dynamic;

                    foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
                    {
                        if (r != null && r.GetComponent<ParticleSystem>() == null)
                            r.enabled = true;
                    }

                    EnemySanitizer.TryJumpToAnyState(primary, "Tele In Antic", "Tele In 1", "Start Walker", "Choice");
                }
            }
            else
            {
                _lastRecoverState = null;
                _recoverStuckTimer = 0f;
            }

            HeroController hc = HeroController.instance;
            if (hc == null || hc.cState.dead)
                return;

            if (_cachedHeroWoundFsm == null)
                _cachedHeroWoundFsm = PlayMakerFSM.FindFsmOnGameObject(hc.gameObject, "Roar and Wound States");

            if (_cachedHeroWoundFsm == null)
                return;

            string ws = _cachedHeroWoundFsm.ActiveStateName ?? string.Empty;
            bool heroInWound = !string.IsNullOrEmpty(ws) &&
                               !string.Equals(ws, "Idle", StringComparison.OrdinalIgnoreCase) &&
                               !string.Equals(ws, "Inactive", StringComparison.OrdinalIgnoreCase);

            if (!heroInWound)
            {
                _heroWoundTimer = 0f;
                _heroWoundEnemyFreeTimer = 0f;
                return;
            }

            _heroWoundTimer += Time.deltaTime;

            // Only treat actual enemy-tethered grab states as eligible for early release when the enemy stops grabbing.
            // Self-timed normal hit animations (Double Strike, Lag Hit, Lock Grounded/Air, Void Strike, etc.) finish cleanly on their own.
            bool isTetheredGrabState =
                string.Equals(ws, "Wound Start", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ws, "Get Sender", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ws, "Hero Grab", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ws, "Hero Grab Invuln", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ws, "Multihit", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ws, "Multihit Weak", StringComparison.OrdinalIgnoreCase);

            bool enemyStillGrabbing = _hm != null && !_hm.isDead &&
                ((activeState.IndexOf("Multihit", StringComparison.OrdinalIgnoreCase) >= 0 &&
                  activeState.IndexOf("Recover", StringComparison.OrdinalIgnoreCase) < 0) ||
                 activeState.IndexOf("Hero Facing", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 activeState.IndexOf("Grab", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 activeState.IndexOf("Capture", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 activeState.IndexOf("Chomp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 activeState.IndexOf("Struggle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 activeState.IndexOf("Snap Hero", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 activeState.IndexOf("Suck", StringComparison.OrdinalIgnoreCase) >= 0);

            if (isTetheredGrabState && !enemyStillGrabbing)
                _heroWoundEnemyFreeTimer += Time.deltaTime;
            else
                _heroWoundEnemyFreeTimer = 0f;

            if (_heroWoundEnemyFreeTimer >= 0.70f || _heroWoundTimer >= 3.2f)
            {
                _heroWoundTimer = 0f;
                _heroWoundEnemyFreeTimer = 0f;
                EnemySanitizer.ReleaseHeroWoundLock(hc, _cachedHeroWoundFsm);
            }
        }

        private void FixedUpdate()
        {
            if (_hm != null && _hm.isDead)
                return;

            Vector3 pos = transform.position;
            bool clamped = false;

            if (pos.x < ArenaGeometry.ArenaMinX)
            {
                pos.x = ArenaGeometry.ArenaMinX + 0.25f;
                clamped = true;
                BounceHorizontal(1f);
            }
            else if (pos.x > ArenaGeometry.ArenaMaxX)
            {
                pos.x = ArenaGeometry.ArenaMaxX - 0.25f;
                clamped = true;
                BounceHorizontal(-1f);
            }

            float floorSample = ArenaGeometry.SampleFloorY(
                Mathf.Clamp(pos.x, ArenaGeometry.ArenaMinX, ArenaGeometry.ArenaMaxX),
                _floorY);
            float minY = floorSample + (_movement == EnemyMovementKind.Flyer ? 0.5f : _feetOffset - 0.15f);
            float maxY = ArenaGeometry.CeilingY - 0.5f;

            if (pos.y < minY)
            {
                pos.y = floorSample + (_movement == EnemyMovementKind.Flyer ? 1.5f : _feetOffset + 0.05f);
                clamped = true;
                if (_rb != null && _rb.linearVelocity.y < 0f)
                    _rb.linearVelocity = new Vector2(_rb.linearVelocity.x, 0f);
            }
            else if (pos.y > maxY)
            {
                pos.y = maxY - 0.3f;
                clamped = true;
                if (_rb != null && _rb.linearVelocity.y > 0f)
                    _rb.linearVelocity = new Vector2(_rb.linearVelocity.x, -1f);
            }

            if (clamped)
                transform.position = pos;
        }

        private void BounceHorizontal(float dir)
        {
            if (_rb != null)
                _rb.linearVelocity = new Vector2(Mathf.Abs(_rb.linearVelocity.x) * dir, _rb.linearVelocity.y);
        }
    }

    internal static class EnemySanitizer
    {
        private static GameObject _stagingRoot;

        private static Transform GetStagingParent()
        {
            if (_stagingRoot == null)
            {
                _stagingRoot = new GameObject("DreamGauntlet_Staging");
                _stagingRoot.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_stagingRoot);
            }

            if (_stagingRoot.activeSelf)
                _stagingRoot.SetActive(false);

            return _stagingRoot.transform;
        }

        public static GameObject SpawnWaveEnemy(
            GameObject template,
            EnemyManifestEntry entry,
            float heroX,
            Action<GameObject> onCorpseTracked,
            out HealthManager primaryHm,
            float? forcedSpawnX = null)
        {
            primaryHm = null;
            if (template == null)
                return null;

            Transform staging = GetStagingParent();
            GameObject clone = UnityEngine.Object.Instantiate(template, staging);
            // Keep activeSelf false: the staging root is inactive, so the clone starts inactive in the
            // hierarchy; detaching it later would otherwise flip it active in the DontDestroyOnLoad scene
            // and run Awake/OnEnable there before it is moved into the arena scene.
            if (clone.activeSelf)
                clone.SetActive(false);
            clone.name = string.IsNullOrEmpty(entry.JournalName)
                ? template.name
                : $"[DG] {entry.JournalName}";

            StripPersistenceAndSceneScripts(clone);
            SanitizeComponentsAndDrops(clone, entry);
            NormalizeOrientation(clone);

            float spawnX = forcedSpawnX ?? ChooseArenaAnchorPosition(heroX, entry.Movement).x;
            float floorY = ArenaGeometry.SampleFloorY(spawnX);
            NormalizeFsmRoomVariables(clone, spawnX, floorY, 0.75f);
            PatchDeadEndFsmTransitions(clone);

            // Detach into active arena scene at initial candidate position while still inactive
            clone.transform.SetParent(null, worldPositionStays: false);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(
                clone,
                UnityEngine.SceneManagement.SceneManager.GetActiveScene());

            float spawnY = ComputeSpawnY(clone, entry.Movement, floorY);
            clone.transform.position = new Vector3(spawnX, spawnY, 0f);

            primaryHm = FindPrimaryHealthManager(clone, entry);
            if (primaryHm != null)
            {
                primaryHm.ignorePersistence = true;
                primaryHm.isDead = false;
                if (primaryHm.hp <= 0)
                    primaryHm.hp = Mathf.Max(1, entry.ExpectedHp);
            }

            ArenaEnemyGuard guard = clone.GetComponent<ArenaEnemyGuard>();
            if (guard == null)
                guard = clone.AddComponent<ArenaEnemyGuard>();
            guard.Configure(primaryHm, entry.Movement, floorY, onCorpseTracked);

            // Suppress rendering for the first ~3 frames while PlayMaker Init/NextFrameEvent
            // enters any burrow/emerge/hide state so burrowing foes don't visibly pop in standing first.
            foreach (Renderer r in clone.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null)
                    r.forceRenderingOff = true;
            }

            VoidBlackThreadHelper.PrepareCloneForVoidMode(clone);

            clone.SetActive(true);
            EnsureChildHierarchyActive(clone);

            Physics2D.SyncTransforms();

            // Re-snap ground-based enemies using actual active collider bounds so feet sit cleanly above floor
            if (entry.Movement != EnemyMovementKind.Flyer)
                SnapBottomToFloor(clone, floorY, guard);

            Physics2D.SyncTransforms();
            guard.RefreshFeetOffsetFromBounds();
            NormalizeFsmRoomVariables(clone, spawnX, floorY, guard.FeetOffset);

            foreach (PersonalObjectPool pool in clone.GetComponentsInChildren<PersonalObjectPool>(true))
            {
                if (pool != null)
                {
                    pool.OnAwake();
                    pool.OnStart();
                }
            }

            foreach (Rigidbody2D rb in clone.GetComponentsInChildren<Rigidbody2D>(true))
            {
                if (rb != null && rb.bodyType == RigidbodyType2D.Dynamic)
                {
                    rb.linearVelocity = Vector2.zero;
                    rb.angularVelocity = 0f;
                }
            }

            return clone;
        }

        private static readonly float[] _spawnAnchorsX = { 139.5f, 148.5f, 157.5f };

        public static Vector2 ChooseArenaAnchorPosition(float heroX, EnemyMovementKind movement)
        {
            float bestX = _spawnAnchorsX[2];
            float bestDist = -1f;

            for (int i = 0; i < _spawnAnchorsX.Length; i++)
            {
                float dist = Mathf.Abs(_spawnAnchorsX[i] - heroX);
                if (dist > bestDist)
                {
                    bestDist = dist;
                    bestX = _spawnAnchorsX[i];
                }
            }

            float floorY = ArenaGeometry.SampleFloorY(bestX, ArenaGeometry.DefaultFloorY);
            float spawnY = movement == EnemyMovementKind.Flyer
                ? Mathf.Min(floorY + 3.2f, ArenaGeometry.CeilingY - 1.6f)
                : floorY + 0.9f;

            return new Vector2(bestX, spawnY);
        }

        private static void StripPersistenceAndSceneScripts(GameObject root)
        {
            DestroyAll<PersistentBoolItem>(root);
            DestroyAll<PersistentBoolItemResponder>(root);
            DestroyAll<PersistentIntItem>(root);
            DestroyAll<PersistentIntItemResponder>(root);
            DestroyAll<DeactivateIfPlayerdataTrue>(root);
            DestroyAll<DeactivateIfPlayerdataFalse>(root);
            DestroyAll<DeactivateIfPlayerdataFalseDelayed>(root);
            DestroyAll<TestGameObjectActivator>(root);
            DestroyAll<BattleSceneEnemy>(root);
            DestroyAll<KeepInScene>(root);
            DestroyAll<ConstrainPosition>(root);
            DestroyAll<PersistentEnemyItemDrop>(root);
        }

        private static void DestroyAll<T>(GameObject root) where T : Component
        {
            T[] items = root.GetComponentsInChildren<T>(true);
            for (int i = items.Length - 1; i >= 0; i--)
            {
                if (items[i] != null)
                    UnityEngine.Object.DestroyImmediate(items[i]);
            }
        }

        private static void SanitizeComponentsAndDrops(GameObject root, EnemyManifestEntry entry)
        {
            foreach (HealthManager hm in root.GetComponentsInChildren<HealthManager>(true))
            {
                if (hm == null)
                    continue;

                hm.ignorePersistence = true;
                hm.isDead = false;
                hm.SetGeoSmall(0);
                hm.SetGeoMedium(0);
                hm.SetGeoLarge(0);
                hm.SetShellShards(0);
                hm.ClearItemDropsBattleScene();

                if (hm.hp <= 0)
                    hm.hp = Mathf.Max(1, entry.ExpectedHp);
            }

            foreach (SpecialQuestItemVariant sq in root.GetComponentsInChildren<SpecialQuestItemVariant>(true))
            {
                if (sq != null)
                    sq.SetInactive();
            }

            foreach (EnemyDeathEffects ede in root.GetComponentsInChildren<EnemyDeathEffects>(true))
            {
                if (ede == null)
                    continue;

                // Updated game (rev 33339) removed DisableSpecialQuestDrops(); battle-scene setup marks the
                // drops as disabled and strips quest items from pre-instantiated corpses.
                ede.SetupBattleScene();
                ede.setPlayerDataBool = string.Empty;
            }
        }

        private static void NormalizeOrientation(GameObject clone)
        {
            clone.transform.rotation = Quaternion.identity;
            Vector3 scale = clone.transform.localScale;
            float sx = Mathf.Abs(scale.x) < 0.05f ? 1f : scale.x;
            float sy = Mathf.Abs(scale.y) < 0.05f ? 1f : Mathf.Abs(scale.y);
            float sz = Mathf.Abs(scale.z) < 0.05f ? 1f : scale.z;
            clone.transform.localScale = new Vector3(sx, sy, sz);
        }

        private static float ComputeSpawnY(GameObject clone, EnemyMovementKind movement, float floorY)
        {
            if (movement == EnemyMovementKind.Flyer)
                return Mathf.Min(floorY + 3.4f, ArenaGeometry.CeilingY - 1.6f);

            float halfHeight = 0.7f;
            Collider2D col = clone.GetComponent<Collider2D>();
            if (col is BoxCollider2D box)
                halfHeight = Mathf.Clamp(Mathf.Abs(box.size.y * 0.5f) - box.offset.y, 0.25f, 4.5f);
            else if (col is CircleCollider2D circle)
                halfHeight = Mathf.Clamp(circle.radius - circle.offset.y, 0.25f, 4.5f);

            return floorY + halfHeight + 0.12f;
        }

        private static void SnapBottomToFloor(GameObject clone, float floorY, ArenaEnemyGuard guard)
        {
            Collider2D[] cols = clone.GetComponentsInChildren<Collider2D>(false);
            float minY = float.MaxValue;
            for (int i = 0; i < cols.Length; i++)
            {
                Collider2D c = cols[i];
                if (c == null || !c.enabled || c.isTrigger)
                    continue;

                if (c.bounds.min.y < minY)
                    minY = c.bounds.min.y;
            }

            if (minY < float.MaxValue)
            {
                float desiredMinY = floorY + 0.06f;
                float deltaY = desiredMinY - minY;
                if (Mathf.Abs(deltaY) > 0.02f && Mathf.Abs(deltaY) < 6.0f)
                {
                    Vector3 p = clone.transform.position;
                    p.y = Mathf.Min(p.y + deltaY, ArenaGeometry.CeilingY - 1.2f);
                    clone.transform.position = p;
                }
            }
            else if (guard != null)
            {
                float fallbackOffset = guard.MeasureFeetOffset();
                Vector3 p = clone.transform.position;
                p.y = Mathf.Min(floorY + fallbackOffset + 0.06f, ArenaGeometry.CeilingY - 1.2f);
                clone.transform.position = p;
            }
        }

        private static void EnsureChildHierarchyActive(GameObject clone)
        {
            // Enable SpriteRenderers / MeshRenderers on root if disabled from room standby
            if (!clone.activeSelf)
                clone.SetActive(true);

            foreach (AlertRange ar in clone.GetComponentsInChildren<AlertRange>(true))
            {
                if (ar != null && !ar.gameObject.activeSelf)
                    ar.gameObject.SetActive(true);
            }
        }

        private static HealthManager FindPrimaryHealthManager(GameObject root, EnemyManifestEntry entry)
        {
            HealthManager direct = root.GetComponent<HealthManager>();
            if (direct != null)
                return direct;

            HealthManager[] all = root.GetComponentsInChildren<HealthManager>(true);
            if (all.Length == 0)
                return null;

            HealthManager best = all[0];
            int bestDiff = Mathf.Abs(best.hp - entry.ExpectedHp);
            for (int i = 1; i < all.Length; i++)
            {
                int diff = Mathf.Abs(all[i].hp - entry.ExpectedHp);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    best = all[i];
                }
            }

            return best;
        }

        private static void NormalizeFsmRoomVariables(GameObject clone, float spawnX, float floorY, float feetOffset)
        {
            float standingY = floorY + Mathf.Max(0.25f, feetOffset);
            foreach (PlayMakerFSM fsm in clone.GetComponentsInChildren<PlayMakerFSM>(true))
            {
                if (fsm == null || fsm.FsmVariables == null || fsm.FsmVariables.FloatVariables == null)
                    continue;

                foreach (FsmFloat v in fsm.FsmVariables.FloatVariables)
                {
                    if (v == null)
                        continue;

                    string n = v.Name;
                    bool isHorizontalRoomBound =
                        string.Equals(n, "Min X", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "X Min", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Dig Min X", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Death Min X", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Wall L X", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Range Min", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "X Left", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Start Pos L", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Max X", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "X Max", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Dig Max X", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Death Max X", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Wall R X", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Range Max", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "X Right", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Start Pos R", StringComparison.OrdinalIgnoreCase);

                    if (!isHorizontalRoomBound && Mathf.Abs(v.Value) < 0.01f)
                        continue;
                    if (string.Equals(n, "Min X", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "X Min", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Dig Min X", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Death Min X", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Wall L X", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Range Min", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "X Left", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Start Pos L", StringComparison.OrdinalIgnoreCase))
                    {
                        v.Value = ArenaGeometry.ArenaMinX + 1.5f;
                    }
                    else if (string.Equals(n, "Max X", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(n, "X Max", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(n, "Dig Max X", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(n, "Death Max X", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(n, "Wall R X", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(n, "Range Max", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(n, "X Right", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(n, "Start Pos R", StringComparison.OrdinalIgnoreCase))
                    {
                        v.Value = ArenaGeometry.ArenaMaxX - 1.5f;
                    }
                    else if (string.Equals(n, "Tele Height", StringComparison.OrdinalIgnoreCase))
                    {
                        v.Value = standingY;
                    }
                    else if (string.Equals(n, "Death Min Y", StringComparison.OrdinalIgnoreCase))
                    {
                        v.Value = floorY;
                    }
                    else if (string.Equals(n, "Floor Y", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(n, "Ground Y", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(n, "Bot Y", StringComparison.OrdinalIgnoreCase))
                    {
                        v.Value = standingY;
                    }
                    else if (string.Equals(n, "Death Max Y", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(n, "Roof Y", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(n, "Top Y", StringComparison.OrdinalIgnoreCase))
                    {
                        v.Value = ArenaGeometry.CeilingY - 0.5f;
                    }
                    else if (string.Equals(n, "Start X", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(n, "X Pos", StringComparison.OrdinalIgnoreCase))
                    {
                        v.Value = spawnX;
                    }
                    else if (string.Equals(n, "Spike Pit Min", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(n, "Spike Pit Max", StringComparison.OrdinalIgnoreCase))
                    {
                        v.Value = -999f;
                    }
                }

                if (fsm.FsmVariables.GameObjectVariables != null)
                {
                    foreach (FsmGameObject gv in fsm.FsmVariables.GameObjectVariables)
                    {
                        if (gv == null)
                            continue;

                        if (string.Equals(gv.Name, "Patrol Range Obj", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(gv.Name, "Teleplane", StringComparison.OrdinalIgnoreCase))
                        {
                            gv.Value = GetOrCreateArenaTeleplane(floorY);
                        }
                    }
                }
            }
        }

        private static GameObject GetOrCreateArenaTeleplane(float floorY)
        {
            const string teleName = "DreamGauntlet_Teleplane";
            GameObject existing = GameObject.Find(teleName);
            if (existing != null)
                return existing;

            GameObject go = new GameObject(teleName);
            go.layer = 2; // Ignore Raycast
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(
                go,
                UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            go.transform.position = new Vector3((ArenaGeometry.ArenaMinX + ArenaGeometry.ArenaMaxX) * 0.5f, floorY + 2.0f, 0f);
            BoxCollider2D box = go.AddComponent<BoxCollider2D>();
            box.isTrigger = true;
            box.size = new Vector2((ArenaGeometry.ArenaMaxX - ArenaGeometry.ArenaMinX) - 3.0f, 5.0f);
            return go;
        }

        public static void WakeEnemyBehaviours(
            GameObject clone,
            HealthManager hm = null,
            EnemyMovementKind movement = EnemyMovementKind.Ground,
            bool forceCombatIfStuck = false)
        {
            if (clone == null)
                return;

            string[] boolTrueNames = { "Alert", "Start Alert", "Started Alert", "Awake", "Active" };
            string[] boolFalseNames =
            {
                "Asleep", "Sleeping", "Sleep", "Hidden", "Hide",
                "Start Hidden", "Wait", "Dormant", "Has Custom Target",
                "Ambushing", "Ambush",
                "z RunAway", "Respawner", "Summon", "z_MotherHatcher",
                "z_Summon", "Spawner", "Crowd Sleeper", "Is Ceiling Dropper"
            };
            string[] wakeEvents =
            {
                "ACTIVATE", "BATTLE START", "DO BATTLE START", "WAKE", "AWAKE",
                "ALERT", "ALERT THIEVES", "AMBUSH", "EMERGE", "APPEAR",
                "SUMMON", "SPAWN", "CROWD IDLE", "CROWD ROAR", "KEY CHAIN BROKEN",
                "TARGET HERO", "FALL IN", "DRILL ROAR", "DRILL INTRO ROAR",
                "BROKEN", "RUN AWAY", "CALL BUZZER", "UNHIDE", "START",
                "POP UP", "TRIGGER", "EGG WAKE", "HATCH"
            };

            bool anyDormant = false;
            foreach (PlayMakerFSM fsm in clone.GetComponentsInChildren<PlayMakerFSM>(true))
            {
                if (fsm == null || fsm.Fsm == null)
                    continue;

                for (int i = 0; i < boolTrueNames.Length; i++)
                {
                    FsmBool b = fsm.FsmVariables.FindFsmBool(boolTrueNames[i]);
                    if (b != null)
                        b.Value = true;
                }

                for (int i = 0; i < boolFalseNames.Length; i++)
                {
                    FsmBool b = fsm.FsmVariables.FindFsmBool(boolFalseNames[i]);
                    if (b != null)
                        b.Value = false;
                }

                string state = fsm.ActiveStateName ?? string.Empty;
                bool isDormant = LooksDormant(state);
                if (isDormant)
                    anyDormant = true;

                if (forceCombatIfStuck &&
                    (isDormant || string.Equals(state, "Emerge Antic", StringComparison.OrdinalIgnoreCase)))
                {
                    if (hm != null && hm.IsInvincible && hm.InvincibleFromDirection == 0)
                        hm.IsInvincible = false;
                }

                if (state.IndexOf("Preacher Pray", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    tk2dBaseSprite rootSpr = clone.GetComponent<tk2dBaseSprite>();
                    if (rootSpr != null && rootSpr.color.r < 0.35f && rootSpr.color.g < 0.35f && rootSpr.color.b < 0.35f)
                        rootSpr.color = Color.white;
                }

                if (!isDormant)
                {
                    if (movement != EnemyMovementKind.Flyer &&
                        (string.Equals(state, "Walking", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(state, "Start Walker", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(state, "Startle", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(state, "Chase", StringComparison.OrdinalIgnoreCase)))
                    {
                        Rigidbody2D rb = clone.GetComponent<Rigidbody2D>();
                        if (rb != null && rb.bodyType == RigidbodyType2D.Kinematic)
                        {
                            rb.bodyType = RigidbodyType2D.Dynamic;
                            if (rb.gravityScale < 0.05f)
                                rb.gravityScale = 1f;
                        }
                    }
                    continue;
                }

                if (state.IndexOf("Fall In", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    FsmSupportsEvent(fsm, "ATTACK"))
                {
                    fsm.SendEvent("ATTACK");
                    continue;
                }

                if (string.Equals(state, "Rest Invuln", StringComparison.OrdinalIgnoreCase) &&
                    FsmSupportsEvent(fsm, "END"))
                {
                    fsm.SendEvent("END");
                    continue;
                }

                if (string.Equals(state, "Crowd Init", StringComparison.OrdinalIgnoreCase) ||
                    (forceCombatIfStuck && state.StartsWith("Crowd", StringComparison.OrdinalIgnoreCase)))
                {
                    if (FsmHasState(fsm, "Activate"))
                    {
                        fsm.SetState("Activate");
                        clone.layer = 11;
                        EnsureVisibilityAndColliders(clone, movement, true);
                        continue;
                    }
                    if (FsmHasState(fsm, "Emerge Activate"))
                    {
                        fsm.SetState("Emerge Activate");
                        clone.layer = 11;
                        EnsureVisibilityAndColliders(clone, movement, true);
                        continue;
                    }
                    if (FsmHasState(fsm, "Ground Idle"))
                    {
                        fsm.SetState("Ground Idle");
                        clone.layer = 11;
                        EnsureVisibilityAndColliders(clone, movement, true);
                        continue;
                    }
                }

                if (state.IndexOf("Start State", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (FsmSupportsEvent(fsm, "GROUND")) { fsm.SendEvent("GROUND"); continue; }
                    if (FsmSupportsEvent(fsm, "FLY IN")) { fsm.SendEvent("FLY IN"); continue; }
                }

                for (int i = 0; i < wakeEvents.Length; i++)
                {
                    if (FsmSupportsEvent(fsm, wakeEvents[i]))
                    {
                        fsm.SendEvent(wakeEvents[i]);
                        break;
                    }
                }
            }

            if (forceCombatIfStuck)
            {
                EnsureVisibilityAndColliders(clone, movement, anyDormant);
            }
            else
            {
                foreach (Renderer r in clone.GetComponentsInChildren<Renderer>(true))
                {
                    if (r != null && r.gameObject == clone && !r.enabled)
                        r.enabled = true;
                }
            }
        }

        private static void EnsureVisibilityAndColliders(GameObject clone, EnemyMovementKind movement, bool stillDormant)
        {
            Renderer[] renderers = clone.GetComponentsInChildren<Renderer>(true);
            bool anyRendEnabled = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                {
                    renderers[i].forceRenderingOff = false;
                    if (renderers[i].enabled)
                        anyRendEnabled = true;
                }
            }
            if (!anyRendEnabled)
            {
                Renderer rootR = clone.GetComponent<Renderer>();
                if (rootR != null)
                {
                    rootR.enabled = true;
                }
                else
                {
                    for (int i = 0; i < renderers.Length; i++)
                    {
                        if (renderers[i] != null && renderers[i].GetComponent<ParticleSystem>() == null)
                        {
                            renderers[i].enabled = true;
                            break;
                        }
                    }
                }
            }

            Collider2D[] cols = clone.GetComponents<Collider2D>();
            bool anyColEnabled = false;
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null && cols[i].enabled && !cols[i].isTrigger)
                {
                    anyColEnabled = true;
                    break;
                }
            }
            if (!anyColEnabled)
            {
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] != null && !cols[i].isTrigger)
                        cols[i].enabled = true;
                }
            }

            if (stillDormant && movement != EnemyMovementKind.Climber)
            {
                Rigidbody2D rb = clone.GetComponent<Rigidbody2D>();
                if (rb != null && rb.bodyType == RigidbodyType2D.Kinematic)
                    rb.bodyType = RigidbodyType2D.Dynamic;
            }

            foreach (tk2dBaseSprite spr in clone.GetComponentsInChildren<tk2dBaseSprite>(true))
            {
                if (spr != null && spr.color.a < 0.25f)
                {
                    Color c = spr.color;
                    c.a = 1f;
                    spr.color = c;
                }
            }
        }

        private static bool FsmHasState(PlayMakerFSM fsm, string stateName)
        {
            if (fsm == null || fsm.Fsm == null || fsm.Fsm.States == null)
                return false;

            for (int i = 0; i < fsm.Fsm.States.Length; i++)
            {
                if (string.Equals(fsm.Fsm.States[i].Name, stateName, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static bool LooksDormant(string stateName)
        {
            if (string.IsNullOrEmpty(stateName))
                return false;

            return stateName.IndexOf("Sleep", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Asleep", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Hide", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Hidden", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Hiding", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Burrow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Dormant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Inactive", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Idle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Wait", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Rest", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Pause", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Ambush", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Ready", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Crowd", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Roof Hang", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Custom Target", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Spear Spawn", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Start State", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Wake Range", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("On-plane Rest", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Drop Wait", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("BG Work", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Start Work", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Guard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Battle Dormant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Fly In Pause", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Battle Start Pause", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Spawn Antic", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Spawn Pause", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Ready for Mother", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Mother Init", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Configure Tele", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Cancel Pause", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Preacher Pray", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stateName.IndexOf("Wall", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool FsmSupportsEvent(PlayMakerFSM fsm, string eventName)
        {
            if (fsm == null || fsm.Fsm == null)
                return false;

            FsmTransition[] globals = fsm.FsmGlobalTransitions;
            if (globals != null)
            {
                for (int i = 0; i < globals.Length; i++)
                {
                    if (string.Equals(globals[i].EventName, eventName, StringComparison.Ordinal))
                        return true;
                }
            }

            FsmState activeState = fsm.Fsm.ActiveState;
            if (activeState != null && activeState.Transitions != null)
            {
                for (int i = 0; i < activeState.Transitions.Length; i++)
                {
                    if (string.Equals(activeState.Transitions[i].EventName, eventName, StringComparison.Ordinal))
                        return true;
                }
            }

            return false;
        }

        private static void PatchDeadEndFsmTransitions(GameObject clone)
        {
            if (clone == null)
                return;

            foreach (PlayMakerFSM fsm in clone.GetComponentsInChildren<PlayMakerFSM>(true))
            {
                if (fsm == null || fsm.Fsm == null || fsm.Fsm.States == null)
                    continue;

                if (fsm.FsmName != "Control" && fsm.FsmName != "Behaviour" && fsm.FsmName != "Attack")
                    continue;

                HutongGames.PlayMaker.FsmState fallback = FindStateByNames(
                    fsm.Fsm.States, "Start Walker", "Walking", "Chase", "Idle");
                if (fallback == null)
                    continue;

                for (int s = 0; s < fsm.Fsm.States.Length; s++)
                {
                    HutongGames.PlayMaker.FsmState st = fsm.Fsm.States[s];
                    if (st == null || st.Transitions == null)
                        continue;

                    if (!string.Equals(st.Name, "Land 2", StringComparison.Ordinal) &&
                        !string.Equals(st.Name, "Jump In End", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    for (int t = 0; t < st.Transitions.Length; t++)
                    {
                        HutongGames.PlayMaker.FsmTransition tr = st.Transitions[t];
                        if (tr != null && string.IsNullOrEmpty(tr.ToState))
                        {
                            tr.ToState = fallback.Name;
                            tr.ToFsmState = fallback;
                        }
                    }
                }
            }
        }

        private static HutongGames.PlayMaker.FsmState FindStateByNames(
            HutongGames.PlayMaker.FsmState[] states,
            params string[] names)
        {
            if (states == null || names == null)
                return null;

            for (int n = 0; n < names.Length; n++)
            {
                for (int i = 0; i < states.Length; i++)
                {
                    if (states[i] != null && string.Equals(states[i].Name, names[n], StringComparison.Ordinal))
                        return states[i];
                }
            }
            return null;
        }

        public static bool TryJumpToAnyState(PlayMakerFSM fsm, params string[] names)
        {
            if (fsm == null || fsm.Fsm == null || names == null)
                return false;

            for (int i = 0; i < names.Length; i++)
            {
                if (FsmHasState(fsm, names[i]))
                {
                    fsm.SetState(names[i]);
                    return true;
                }
            }
            return false;
        }

        public static void ReleaseHeroWoundLock(HeroController hc, PlayMakerFSM woundFsm = null)
        {
            if (hc == null)
                return;

            if (woundFsm == null)
                woundFsm = PlayMakerFSM.FindFsmOnGameObject(hc.gameObject, "Roar and Wound States");

            if (woundFsm != null)
            {
                string ws = woundFsm.ActiveStateName ?? string.Empty;
                if (!string.Equals(ws, "Idle", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(ws, "Inactive", StringComparison.OrdinalIgnoreCase))
                {
                    woundFsm.SendEvent("MULTI HIT RELEASE");
                    woundFsm.SendEvent("WOUND END");
                    woundFsm.SendEvent("ROAR EXIT");
                    woundFsm.SendEvent("HERO GRAB RELEASE");

                    string after = woundFsm.ActiveStateName ?? string.Empty;
                    if (!string.Equals(after, "Idle", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(after, "Inactive", StringComparison.OrdinalIgnoreCase))
                    {
                        TryJumpToAnyState(woundFsm, "Cancel Effects", "Regain Control", "Idle");
                    }
                }
            }

            if (!hc.cState.dead)
            {
                hc.RemoveLockStates(
                    GlobalEnums.HeroLockStates.ControlLocked |
                    GlobalEnums.HeroLockStates.GravityLocked |
                    GlobalEnums.HeroLockStates.AnimationLocked);

                if (hc.controlReqlinquished)
                {
                    hc.RegainControl();
                    hc.StartAnimationControl();
                }

                hc.TryRestoreGravity();
                Rigidbody2D heroRb = hc.GetComponent<Rigidbody2D>();
                if (heroRb != null && heroRb.gravityScale <= 0.01f)
                    hc.ResetGravity();
            }
        }
    }
}
