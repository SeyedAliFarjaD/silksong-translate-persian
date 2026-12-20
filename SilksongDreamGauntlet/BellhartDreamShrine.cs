using System;
using System.Collections;
using System.Collections.Generic;
using TeamCherry.Localization;
using UnityEngine;
using UnityEngine.ResourceManagement.ResourceLocations;

namespace SilksongDreamGauntlet
{
    internal sealed class BellhartDreamShrine : MonoBehaviour
    {
        public const float ShrineX = 39.5f;
        public const float VoidShrineX = 44.0f;
        public const float InteractRadiusX = 2.0f;
        public const float InteractRadiusY = 2.8f;
        public const float HoldDuration = 1.15f;

        private bool _isVoidShrine;
        private float _floorY;
        private Transform _crestTransform;
        private SpriteRenderer _crestRenderer;
        private SpriteRenderer _haloRenderer;
        private ParticleSystem _moteParticles;

        private bool _isNearHero;
        private bool _showingPrompt;
        private bool _transitioning;
        private float _holdTimer;
        private bool _rewardRoutineStarted;

        public static BellhartDreamShrine SpawnInBelltown()
        {
            BellhartDreamShrine normal = SpawnSingleShrine("DreamGauntlet_BellhartShrine", ShrineX, isVoidShrine: false);
            SpawnSingleShrine("DreamGauntlet_BellhartVoidShrine", VoidShrineX, isVoidShrine: true);
            return normal;
        }

        private static BellhartDreamShrine SpawnSingleShrine(string objName, float shrineX, bool isVoidShrine)
        {
            GameObject existing = GameObject.Find(objName);
            if (existing != null)
                return existing.GetComponent<BellhartDreamShrine>();

            float floorY = SampleBelltownFloorY(shrineX);

            GameObject root = new GameObject(objName);
            root.transform.position = new Vector3(shrineX, floorY, 0.05f);

            RegisterReturnEndpoints(root.transform, shrineX, floorY, isVoidShrine);

            BellhartDreamShrine shrine = root.AddComponent<BellhartDreamShrine>();
            shrine._isVoidShrine = isVoidShrine;
            shrine._floorY = floorY;
            shrine.BuildShrineVisuals();
            return shrine;
        }

        private static float SampleBelltownFloorY(float x)
        {
            RaycastHit2D hit = Physics2D.Raycast(
                new Vector2(x, 15.0f),
                Vector2.down,
                20.0f,
                ArenaGeometry.TerrainMask);

            if (hit.collider != null && hit.point.y > 0f && hit.point.y < 14f)
                return hit.point.y;

            return 6.0f;
        }

        private static void RegisterReturnEndpoints(Transform shrineRoot, float shrineX, float floorY, bool isVoidShrine)
        {
            string respawnMarkerName = isVoidShrine ? DreamGauntletSession.VoidReturnRespawnMarker : DreamGauntletSession.ReturnRespawnMarker;
            string returnGateName = isVoidShrine ? DreamGauntletSession.VoidReturnGateName : DreamGauntletSession.ReturnGateName;

            SceneTeleportMap.AddRespawnPoint("Belltown", respawnMarkerName);
            SceneTeleportMap.AddTransitionGate("Belltown", returnGateName);

            // RespawnMarker used on non-lethal dream death
            GameObject respawnObj = new GameObject(respawnMarkerName);
            respawnObj.transform.SetParent(shrineRoot, worldPositionStays: false);
            respawnObj.transform.position = new Vector3(shrineX + 1.4f, floorY + 0.9f, 0f);
            RespawnMarker marker = respawnObj.AddComponent<RespawnMarker>();
            marker.respawnFacingRight = false;
            marker.customWakeUp = false;
            marker.customFadeDuration = new TeamCherry.SharedUtils.OverrideFloat();
            marker.overrideMapZone = new OverrideMapZone();

            // TransitionPoint used on normal exit / victory door return
            GameObject gateObj = new GameObject(returnGateName);
            gateObj.transform.SetParent(shrineRoot, worldPositionStays: false);
            gateObj.transform.position = new Vector3(shrineX + 1.4f, floorY + 0.9f, 0f);
            TransitionPoint gate = gateObj.AddComponent<TransitionPoint>();
            gate.isInactive = true;
            gate.isADoor = true;
            gate.dontWalkOutOfDoor = true;
            gate.nonHazardGate = true;
            gate.alwaysEnterLeft = true;
            gate.entryOffset = Vector2.zero;
            gate.targetScene = "Belltown";
        }

        private void BuildShrineVisuals()
        {
            // Pedestal base + monolith
            GameObject basePedestal = new GameObject("Shrine_Pedestal");
            basePedestal.transform.SetParent(transform, worldPositionStays: false);
            basePedestal.transform.localPosition = new Vector3(0f, 0.22f, 0.1f);
            SpriteRenderer baseSr = basePedestal.AddComponent<SpriteRenderer>();
            Color baseFill = _isVoidShrine ? new Color(0.08f, 0.06f, 0.11f, 1f) : new Color(0.22f, 0.21f, 0.28f, 1f);
            Color baseRim = _isVoidShrine ? new Color(0.45f, 0.16f, 0.56f, 1f) : new Color(0.45f, 0.43f, 0.54f, 1f);
            baseSr.sprite = CreatePillSprite(76, 22, baseFill, baseRim);
            baseSr.sortingOrder = -2;

            GameObject pillar = new GameObject("Shrine_Monolith");
            pillar.transform.SetParent(transform, worldPositionStays: false);
            pillar.transform.localPosition = new Vector3(0f, 1.15f, 0.12f);
            SpriteRenderer pillarSr = pillar.AddComponent<SpriteRenderer>();
            pillarSr.sprite = CreateMonolithSprite(38, 128, _isVoidShrine);
            pillarSr.sortingOrder = -3;

            // Floating Weaver Dream / Void Halo
            GameObject haloObj = new GameObject("Shrine_Halo");
            haloObj.transform.SetParent(transform, worldPositionStays: false);
            haloObj.transform.localPosition = new Vector3(0f, 1.85f, 0.08f);
            haloObj.transform.localScale = new Vector3(2.8f, 2.8f, 1f);
            _haloRenderer = haloObj.AddComponent<SpriteRenderer>();
            _haloRenderer.sprite = CreateRadialGlowSprite(96);
            _haloRenderer.color = _isVoidShrine
                ? new Color(0.48f, 0.12f, 0.65f, 0.30f)
                : new Color(0.92f, 0.96f, 1f, 0.25f);
            _haloRenderer.sortingOrder = -1;

            // Floating Weaver Sigil Ring
            GameObject crestObj = new GameObject("Shrine_WeaverCrest");
            crestObj.transform.SetParent(transform, worldPositionStays: false);
            crestObj.transform.localPosition = new Vector3(0f, 1.85f, 0.02f);
            crestObj.transform.localScale = new Vector3(1.1f, 1.1f, 1f);
            _crestTransform = crestObj.transform;
            _crestRenderer = crestObj.AddComponent<SpriteRenderer>();
            _crestRenderer.sprite = CreateWeaverSigilSprite(128);
            _crestRenderer.color = _isVoidShrine
                ? new Color(0.70f, 0.24f, 0.88f, 0.90f)
                : new Color(0.88f, 0.95f, 1f, 0.85f);
            _crestRenderer.sortingOrder = 2;

            // Rising Dream / Void Motes
            GameObject particleObj = new GameObject("Shrine_DreamMotes");
            particleObj.transform.SetParent(transform, worldPositionStays: false);
            particleObj.transform.localPosition = new Vector3(0f, 0.8f, 0.05f);
            _moteParticles = particleObj.AddComponent<ParticleSystem>();
            ConfigureParticles(_moteParticles, CreateRadialGlowSprite(32), _isVoidShrine);
        }

        // Procedural textures/materials are created once and shared by both shrines (and across
        // Belltown re-entries) instead of allocating new Texture2D/Sprite/Material objects every spawn.
        private static readonly Dictionary<string, Sprite> _spriteCache = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private static Material _cachedParticleMaterial;

        private static void ConfigureParticles(ParticleSystem ps, Sprite glowSprite, bool isVoidShrine)
        {
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.8f, 3.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.65f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.26f);
            main.startColor = isVoidShrine
                ? new ParticleSystem.MinMaxGradient(
                    new Color(0.10f, 0.04f, 0.14f, 0.9f),
                    new Color(0.68f, 0.20f, 0.84f, 0.85f))
                : new ParticleSystem.MinMaxGradient(
                    new Color(0.82f, 0.92f, 1f, 0.7f),
                    new Color(1f, 0.96f, 0.78f, 0.85f));
            main.maxParticles = 32;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 7f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(1.4f, 0.4f, 0.1f);

            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                if (_cachedParticleMaterial == null)
                {
                    Shader shader = Shader.Find("Sprites/Default");
                    if (shader != null)
                    {
                        Material mat = new Material(shader);
                        mat.mainTexture = glowSprite.texture;
                        _cachedParticleMaterial = mat;
                    }
                }
                if (_cachedParticleMaterial != null)
                    renderer.sharedMaterial = _cachedParticleMaterial;
                renderer.sortingOrder = 3;
            }
        }

        private void Start()
        {
            if (!_rewardRoutineStarted && DreamGauntletSession.HasPendingReward)
            {
                _rewardRoutineStarted = true;
                StartCoroutine(DeliverQueuedRewardRoutine());
            }
        }

        private IEnumerator DeliverQueuedRewardRoutine()
        {
            // Wait until EnteredNewMapZone / PreMemoryState.Apply and entry fade finish
            yield return new WaitForSeconds(0.65f);

            if (!DreamGauntletSession.ConsumePendingReward(_isVoidShrine, out int amount, out bool isVictory))
                yield break;

            if (isVictory && amount > 0)
            {
                CurrencyManager.AddGeo(amount);

                if (_moteParticles != null)
                    _moteParticles.Emit(24);

                string msg = LocalizationText.FormatVictoryReward(amount, _isVoidShrine);
                MemoryMsgBox.AddText(this, msg);
                yield return new WaitForSeconds(4.5f);
                if (_showingPrompt)
                {
                    MemoryMsgBox.AddText(this, GetPromptText());
                }
                else
                {
                    MemoryMsgBox.RemoveText(this, 0.4f);
                }
            }
        }

        private void Update()
        {
            AnimateShrine();

            if (_transitioning)
                return;

            GameManager gm = GameManager.instance;
            HeroController hc = HeroController.instance;
            if (gm == null || hc == null || gm.IsGamePaused())
            {
                SetPromptVisible(false);
                _holdTimer = 0f;
                return;
            }

            Vector3 heroPos = hc.transform.position;
            bool near = Mathf.Abs(heroPos.x - transform.position.x) <= InteractRadiusX &&
                        Mathf.Abs(heroPos.y - _floorY) <= InteractRadiusY;

            _isNearHero = near;
            SetPromptVisible(near && !hc.cState.dead);

            if (!near || hc.cState.dead || !hc.cState.onGround)
            {
                _holdTimer = Mathf.Max(0f, _holdTimer - Time.deltaTime * 2f);
                return;
            }

            PlayerData pd = hc.playerData;
            bool unlocked = pd != null && pd.hasNeedolin && pd.hasNeedolinMemoryPowerup;
            if (!unlocked)
            {
                _holdTimer = 0f;
                return;
            }

            HeroActions actions = gm.inputHandler != null ? gm.inputHandler.inputActions : null;
            bool holdingDown = actions != null && (actions.Down.IsPressed || hc.cState.lookingDown || hc.cState.lookingDownAnim);
            bool needolinActive = hc.cState.needolinPlayingMemory ||
                                  (actions != null && actions.DreamNail.IsPressed && HeroPerformanceRegion.IsPerforming) ||
                                  (actions != null && actions.DreamNail.IsPressed && hc.CanPlayNeedolin());

            if (holdingDown && needolinActive)
            {
                _holdTimer += Time.deltaTime;
                if (_holdTimer >= HoldDuration)
                {
                    _transitioning = true;
                    StartCoroutine(EnterDreamGauntletRoutine(gm, hc, pd));
                }
            }
            else
            {
                _holdTimer = Mathf.Max(0f, _holdTimer - Time.deltaTime * 1.5f);
            }
        }

        private void AnimateShrine()
        {
            float chargeRatio = Mathf.Clamp01(_holdTimer / HoldDuration);
            float t = Time.time;

            if (_crestTransform != null)
            {
                float hoverY = 1.85f + Mathf.Sin(t * 2.1f) * 0.11f;
                float scale = 1.0f + Mathf.Sin(t * 3.0f) * 0.04f + chargeRatio * 0.35f;
                _crestTransform.localPosition = new Vector3(0f, hoverY, 0.02f);
                _crestTransform.localScale = new Vector3(scale, scale, 1f);
                _crestTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(t * 1.2f) * 4f + chargeRatio * 90f);
            }

            if (_crestRenderer != null)
            {
                float alpha = (_isNearHero ? 0.96f : 0.72f);
                Color baseCol = _isVoidShrine
                    ? new Color(0.66f, 0.22f, 0.86f, alpha)
                    : new Color(0.86f, 0.94f, 1f, alpha);
                Color chargedCol = _isVoidShrine
                    ? new Color(0.95f, 0.25f, 0.48f, 1f)
                    : new Color(1f, 0.97f, 0.85f, 1f);
                _crestRenderer.color = Color.Lerp(baseCol, chargedCol, chargeRatio);
            }

            if (_haloRenderer != null)
            {
                float haloAlpha = (_isNearHero ? 0.42f : 0.22f) + chargeRatio * 0.5f;
                float haloScale = 2.6f + Mathf.Sin(t * 2.4f) * 0.18f + chargeRatio * 2.2f;
                _haloRenderer.transform.localScale = new Vector3(haloScale, haloScale, 1f);
                _haloRenderer.color = _isVoidShrine
                    ? new Color(0.45f, 0.12f, 0.62f, Mathf.Clamp01(haloAlpha))
                    : new Color(0.95f, 0.98f, 1f, Mathf.Clamp01(haloAlpha));
            }
        }

        private void SetPromptVisible(bool visible)
        {
            if (visible == _showingPrompt)
                return;

            _showingPrompt = visible;
            if (visible)
                MemoryMsgBox.AddText(this, GetPromptText());
            else
                MemoryMsgBox.RemoveText(this, 0.25f);
        }

        private string GetPromptText()
        {
            DreamGauntletSession.EnsureProgressLoaded();
            HeroController hc = HeroController.instance;
            PlayerData pd = hc != null ? hc.playerData : null;
            bool hasNeedolin = pd != null && pd.hasNeedolin;
            bool hasElegy = pd != null && pd.hasNeedolinMemoryPowerup;
            int best = _isVoidShrine ? DreamGauntletSession.VoidBestWave : DreamGauntletSession.BestWave;
            int clears = _isVoidShrine ? DreamGauntletSession.VoidClearCount : DreamGauntletSession.ClearCount;
            return LocalizationText.ShrinePrompt(
                hasNeedolin,
                hasElegy,
                EnemyManifest.Entries.Length,
                best,
                clears,
                _isVoidShrine);
        }

        private IEnumerator EnterDreamGauntletRoutine(GameManager gm, HeroController hc, PlayerData pd)
        {
            SetPromptVisible(false);

            hc.IgnoreInputWithoutReset();
            hc.RelinquishControl();

            if (_moteParticles != null)
                _moteParticles.Emit(30);

            Color fadeTarget = _isVoidShrine ? new Color(0.04f, 0.01f, 0.07f, 1f) : Color.white;
            ScreenFaderUtils.Fade(Color.clear, fadeTarget, 0.75f);
            yield return new WaitForSeconds(0.8f);

            pd.nonLethalRespawnScene = "Belltown";
            pd.nonLethalRespawnMarker = _isVoidShrine
                ? DreamGauntletSession.VoidReturnRespawnMarker
                : DreamGauntletSession.ReturnRespawnMarker;

            DreamGauntletSession.ArmSession(_isVoidShrine);

            AddressablesSceneIndex.TryGetSceneLocation("Memory_Ant_Queen", out IResourceLocation arenaLoc);

            DreamGauntletPlugin.Log.LogInfo(
                $"[BellhartDreamShrine] Entering {(_isVoidShrine ? "Void" : "Dream")} Gauntlet ({EnemyManifest.Entries.Length} enemies).");

            gm.BeginSceneTransition(new GameManager.SceneLoadInfo
            {
                SceneName = DreamGauntletSession.ArenaSceneName,
                SceneResourceLocation = arenaLoc,
                EntryGateName = DreamGauntletSession.ArenaEntryGate,
                EntryDelay = 0f,
                EntrySkip = false,
                WaitForSceneTransitionCameraFade = true,
                Visualization = GameManager.SceneLoadVisualizations.ThreadMemory,
                PreventCameraFadeOut = false,
                AlwaysUnloadUnusedAssets = true
            });
        }

        private void OnDisable()
        {
            if (_showingPrompt)
            {
                _showingPrompt = false;
                MemoryMsgBox.RemoveText(this, 0f);
            }
        }

        // Procedural clean geometric textures so zero external asset paths are needed
        private static Sprite CreatePillSprite(int w, int h, Color fill, Color rim)
        {
            string key = $"pill:{w}x{h}:{ColorUtility.ToHtmlStringRGBA(fill)}:{ColorUtility.ToHtmlStringRGBA(rim)}";
            if (_spriteCache.TryGetValue(key, out Sprite cached) && cached != null)
                return cached;

            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool border = x == 0 || x == w - 1 || y == 0 || y == h - 1;
                    float nx = Mathf.Abs((x / (float)(w - 1)) * 2f - 1f);
                    float ny = Mathf.Abs((y / (float)(h - 1)) * 2f - 1f);
                    bool bevelCut = (nx > 0.88f && ny > 0.7f);
                    if (bevelCut)
                        tex.SetPixel(x, y, Color.clear);
                    else
                        tex.SetPixel(x, y, border ? rim : fill);
                }
            }
            tex.Apply();
            Sprite sprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 40f);
            _spriteCache[key] = sprite;
            return sprite;
        }

        private static Sprite CreateMonolithSprite(int w, int h, bool isVoidShrine)
        {
            string key = $"monolith:{w}x{h}:{(isVoidShrine ? 1 : 0)}";
            if (_spriteCache.TryGetValue(key, out Sprite cached) && cached != null)
                return cached;

            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < h; y++)
            {
                float tY = y / (float)(h - 1);
                float halfWidthFactor = Mathf.Lerp(0.92f, 0.45f, Mathf.Pow(tY, 1.6f));
                for (int x = 0; x < w; x++)
                {
                    float nx = Mathf.Abs((x / (float)(w - 1)) * 2f - 1f);
                    if (nx > halfWidthFactor)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    bool rim = nx > halfWidthFactor - 0.14f || tY > 0.96f;
                    bool centerRune = nx < 0.12f && tY > 0.25f && tY < 0.8f;
                    if (centerRune)
                        tex.SetPixel(x, y, isVoidShrine ? new Color(0.76f, 0.24f, 0.92f, 0.95f) : new Color(0.84f, 0.92f, 1f, 0.9f));
                    else if (rim)
                        tex.SetPixel(x, y, isVoidShrine ? new Color(0.36f, 0.15f, 0.48f, 1f) : new Color(0.50f, 0.50f, 0.62f, 1f));
                    else
                    {
                        Color bot = isVoidShrine ? new Color(0.06f, 0.05f, 0.09f, 1f) : new Color(0.18f, 0.17f, 0.24f, 1f);
                        Color top = isVoidShrine ? new Color(0.14f, 0.09f, 0.20f, 1f) : new Color(0.28f, 0.28f, 0.38f, 1f);
                        tex.SetPixel(x, y, Color.Lerp(bot, top, tY));
                    }
                }
            }
            tex.Apply();
            Sprite sprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 44f);
            _spriteCache[key] = sprite;
            return sprite;
        }

        private static Sprite CreateRadialGlowSprite(int size)
        {
            string key = $"glow:{size}";
            if (_spriteCache.TryGetValue(key, out Sprite cached) && cached != null)
                return cached;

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
                    a = a * a * a;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            Sprite sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 64f);
            _spriteCache[key] = sprite;
            return sprite;
        }

        private static Sprite CreateWeaverSigilSprite(int size)
        {
            string key = $"sigil:{size}";
            if (_spriteCache.TryGetValue(key, out Sprite cached) && cached != null)
                return cached;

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

                    bool outerRing = Mathf.Abs(r - 0.82f) < 0.045f;
                    bool innerRing = Mathf.Abs(r - 0.52f) < 0.035f;
                    bool weaverDiamond = Mathf.Abs(diamond - 0.72f) < 0.045f;
                    bool crossSilk = (Mathf.Abs(nx) < 0.025f || Mathf.Abs(ny) < 0.025f) && r < 0.82f;
                    bool core = r < 0.14f;

                    float alpha = 0f;
                    if (outerRing || weaverDiamond || core)
                        alpha = 0.95f;
                    else if (innerRing || crossSilk)
                        alpha = 0.65f;

                    tex.SetPixel(x, y, alpha > 0f ? new Color(1f, 1f, 1f, alpha) : Color.clear);
                }
            }
            tex.Apply();
            Sprite sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 64f);
            _spriteCache[key] = sprite;
            return sprite;
        }
    }
}
