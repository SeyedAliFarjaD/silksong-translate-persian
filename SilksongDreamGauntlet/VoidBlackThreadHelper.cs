using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using GlobalSettings;
using HarmonyLib;
using HutongGames.PlayMaker;
using UnityEngine;

namespace SilksongDreamGauntlet
{
    internal static class VoidBlackThreadHelper
    {
        private static readonly FieldInfo HasStartedField = AccessTools.Field(typeof(BlackThreadState), "hasStarted");
        private static readonly FieldInfo IsBlackThreadWorldField = AccessTools.Field(typeof(BlackThreadState), "isBlackThreadWorld");
        private static readonly FieldInfo ForceField = AccessTools.Field(typeof(BlackThreadState), "force");
        private static readonly FieldInfo StartThreadedField = AccessTools.Field(typeof(BlackThreadState), "startThreaded");
        private static readonly FieldInfo IsThreadedField = AccessTools.Field(typeof(BlackThreadState), "isThreaded");
        private static readonly FieldInfo StartOnEnableField = AccessTools.Field(typeof(BlackThreadState), "startAlreadyBlackThreadedOnEnable");
        private static readonly FieldInfo SingFsmField = AccessTools.Field(typeof(BlackThreadState), "singFsm");
        private static readonly FieldInfo AttacksField = AccessTools.Field(typeof(BlackThreadState), "attacks");
        private static readonly FieldInfo ExtraSpriteRenderersField = AccessTools.Field(typeof(BlackThreadState), "extraSpriteRenderers");
        private static readonly FieldInfo ExtraMeshRenderersField = AccessTools.Field(typeof(BlackThreadState), "extraMeshRenderers");
        private static readonly FieldInfo SpawnedAttackObjsField = AccessTools.Field(typeof(BlackThreadState), "spawnedAttackObjs");
        private static readonly FieldInfo HealthManagerField = AccessTools.Field(typeof(BlackThreadState), "healthManager");
        private static readonly FieldInfo UseCustomHpField = AccessTools.Field(typeof(BlackThreadState), "useCustomHPMultiplier");
        private static readonly FieldInfo CustomHpMultField = AccessTools.Field(typeof(BlackThreadState), "customHPMultiplier");
        private static readonly FieldInfo ChosenAttackField = AccessTools.Field(typeof(BlackThreadState), "chosenAttack");
        private static readonly FieldInfo ActiveAttackField = AccessTools.Field(typeof(BlackThreadState), "activeAttack");
        private static readonly FieldInfo HmHasBlackThreadStateField = AccessTools.Field(typeof(HealthManager), "hasBlackThreadState");
        private static readonly FieldInfo HmBlackThreadStateField = AccessTools.Field(typeof(HealthManager), "blackThreadState");

        private static readonly MethodInfo PreSpawnEffectsMethod = AccessTools.Method(typeof(BlackThreadState), "PreSpawnBlackThreadEffects");
        private static readonly MethodInfo FirstThreadedSetUpMethod = AccessTools.Method(typeof(BlackThreadState), "FirstThreadedSetUp");
        private static readonly MethodInfo SetBlackThreadAmountMethod = AccessTools.Method(typeof(BlackThreadState), "SetBlackThreadAmount");
        private static readonly MethodInfo WaitForActiveMethod = AccessTools.Method(typeof(BlackThreadState), "WaitForActive");
        private static readonly MethodInfo DoAttackMethod = AccessTools.Method(typeof(BlackThreadState), "DoAttack");

        public static void PrepareCloneForVoidMode(GameObject clone)
        {
            if (clone == null || !DreamGauntletSession.IsActiveSession || !DreamGauntletSession.IsVoidMode)
                return;

            HealthManager hm = clone.GetComponent<HealthManager>();
            if (hm == null)
                hm = clone.GetComponentInChildren<HealthManager>(true);
            if (hm == null)
                return;

            // Attach BlackThreadState to the HealthManager's own object so BlackThreadState.OnAwake
            // resolves the same HealthManager via GetComponent, and do it while the clone is still
            // inactive so both Awake calls run together on activation.
            GameObject host = hm.gameObject;
            BlackThreadState bts = host.GetComponent<BlackThreadState>();
            if (bts == null)
                bts = host.AddComponent<BlackThreadState>();

            ForceField?.SetValue(bts, true);
            StartThreadedField?.SetValue(bts, true);
            EnsureRequiredArraysNonNull(bts);

            // HealthManager.OnAwake caches hasBlackThreadState/blackThreadState once; if its Awake runs
            // before BlackThreadState.Awake, the cache would stay false/null. Prime it explicitly.
            if (HealthManagerField != null && HealthManagerField.GetValue(bts) == null)
                HealthManagerField.SetValue(bts, hm);
            HmHasBlackThreadStateField?.SetValue(hm, true);
            HmBlackThreadStateField?.SetValue(hm, bts);
        }

        private static void EnsureRequiredArraysNonNull(BlackThreadState bts)
        {
            if (bts == null)
                return;

            if (AttacksField != null && AttacksField.GetValue(bts) == null)
                AttacksField.SetValue(bts, Array.Empty<BlackThreadAttack>());
            if (ExtraSpriteRenderersField != null && ExtraSpriteRenderersField.GetValue(bts) == null)
                ExtraSpriteRenderersField.SetValue(bts, Array.Empty<SpriteRenderer>());
            if (ExtraMeshRenderersField != null && ExtraMeshRenderersField.GetValue(bts) == null)
                ExtraMeshRenderersField.SetValue(bts, Array.Empty<MeshRenderer>());
        }

        internal static bool ShouldForceVoidFor(BlackThreadState bts)
        {
            if (bts == null || !DreamGauntletSession.IsActiveSession || !DreamGauntletSession.IsVoidMode)
                return false;

            if (!string.Equals(bts.gameObject.scene.name, DreamGauntletSession.BackingSceneName, StringComparison.OrdinalIgnoreCase))
                return false;

            return bts.GetComponent<HealthManager>() != null ||
                   bts.GetComponentInParent<HealthManager>() != null ||
                   bts.GetComponentInParent<ArenaEnemyGuard>() != null;
        }

        internal static bool HandleOnStartPrefix(BlackThreadState __instance, ref bool __result)
        {
            if (!ShouldForceVoidFor(__instance))
                return true;

            EnsureRequiredArraysNonNull(__instance);
            __instance.OnAwake();

            if (HasStartedField != null && (bool)HasStartedField.GetValue(__instance))
            {
                __result = false;
                return false;
            }

            HasStartedField?.SetValue(__instance, true);
            IsBlackThreadWorldField?.SetValue(__instance, true);
            ForceField?.SetValue(__instance, true);
            StartThreadedField?.SetValue(__instance, true);

            EnsureSpawnedAttackPrefabs(__instance);
            PreSpawnEffectsMethod?.Invoke(__instance, null);
            FirstThreadedSetUpMethod?.Invoke(__instance, null);

            __result = true;
            return false;
        }

        internal static bool HandleSetupThreadedPrefix(BlackThreadState __instance, bool isFirst)
        {
            if (!ShouldForceVoidFor(__instance))
                return true;

            ForceField?.SetValue(__instance, true);
            StartThreadedField?.SetValue(__instance, true);
            IsBlackThreadWorldField?.SetValue(__instance, true);

            PlayMakerFSM singFsm = SingFsmField?.GetValue(__instance) as PlayMakerFSM;
            if (singFsm != null)
            {
                // Enemy supports native Sing states: run vanilla BlackThreadState.SetupThreaded cleanly
                return true;
            }

            if (IsThreadedField != null && (bool)IsThreadedField.GetValue(__instance))
                return false;

            IsThreadedField?.SetValue(__instance, true);
            EnsureSpawnedAttackPrefabs(__instance);
            PreSpawnEffectsMethod?.Invoke(__instance, null);
            if (isFirst)
                FirstThreadedSetUpMethod?.Invoke(__instance, null);

            SetBlackThreadAmountMethod?.Invoke(__instance, new object[] { 0f });
            __instance.ChooseAttack(force: true);

            HealthManager hm = HealthManagerField?.GetValue(__instance) as HealthManager ?? __instance.GetComponent<HealthManager>();
            if (hm != null && hm.hp > 0)
            {
                bool useCustom = UseCustomHpField != null && (bool)UseCustomHpField.GetValue(__instance);
                float customMult = CustomHpMultField != null ? (float)CustomHpMultField.GetValue(__instance) : 2f;
                float mult = useCustom ? customMult : 2f;
                hm.hp = Mathf.Max(1, Mathf.FloorToInt(hm.hp * mult));
            }

            StartOnEnableField?.SetValue(__instance, true);

            if (WaitForActiveMethod != null)
            {
                object routine = WaitForActiveMethod.Invoke(__instance, null);
                if (routine is IEnumerator waitEnum)
                    __instance.StartCoroutine(waitEnum);
            }

            SetBlackThreadAmountMethod?.Invoke(__instance, new object[] { 1f });

            // The native BlackThreadState.StartAttackTest / ThreadAttackTest dereferences singFsm (null on
            // enemies without a Sing FSM), so the forced-thread fallback drives DoAttack itself instead.
            BlackThreadAttack chosen = ChosenAttackField?.GetValue(__instance) as BlackThreadAttack;
            if (chosen != null)
                __instance.StartCoroutine(NoSingFallbackAttackRoutine(__instance, hm, chosen));

            return false;
        }

        private static void EnsureSpawnedAttackPrefabs(BlackThreadState bts)
        {
            if (bts == null || SpawnedAttackObjsField == null)
                return;

            var dict = SpawnedAttackObjsField.GetValue(bts) as Dictionary<BlackThreadAttack, GameObject>;
            if (dict == null)
                return;

            BlackThreadAttack[] attacks = AttacksField?.GetValue(bts) as BlackThreadAttack[];
            if (attacks == null || attacks.Length == 0)
                attacks = Effects.BlackThreadAttacksDefault;

            if (attacks == null)
                return;

            for (int i = 0; i < attacks.Length; i++)
            {
                BlackThreadAttack atk = attacks[i];
                if (atk == null || atk.Prefab == null || dict.ContainsKey(atk))
                    continue;

                GameObject obj = UnityEngine.Object.Instantiate(atk.Prefab, bts.transform);
                obj.transform.localPosition = Vector3.zero;
                obj.SetActive(false);
                dict[atk] = obj;
            }
        }

        private static IEnumerator NoSingFallbackAttackRoutine(BlackThreadState bts, HealthManager hm, BlackThreadAttack chosen)
        {
            // Give native spawn & reveal time to settle before first Void attack check
            yield return new WaitForSeconds(2.4f);

            while (bts != null && bts.enabled && DreamGauntletSession.IsActiveSession && DreamGauntletSession.IsVoidMode)
            {
                if (hm == null || hm.isDead)
                {
                    if (bts != null)
                        bts.CancelAttack();
                    yield break;
                }

                HeroController hc = HeroController.instance;
                if (hc == null || hc.cState.dead)
                {
                    yield return new WaitForSeconds(0.5f);
                    continue;
                }

                if (bts.IsVisiblyThreaded &&
                    bts.gameObject.layer == 11 &&
                    DoAttackMethod != null &&
                    chosen != null &&
                    chosen.IsInRange(hc.transform.position, bts.transform.position) &&
                    !Physics2D.Linecast(bts.transform.position, hc.transform.position, 256))
                {
                    try
                    {
                        DoAttackMethod.Invoke(bts, new object[] { chosen });
                    }
                    catch { }

                    float dur = Mathf.Clamp(chosen.Duration, 0.4f, 3.0f);
                    yield return new WaitForSeconds(dur);
                    ActiveAttackField?.SetValue(bts, null);
                    yield return new WaitForSeconds(UnityEngine.Random.Range(4.8f, 7.2f));
                }
                else
                {
                    yield return new WaitForSeconds(1.2f);
                }
            }
        }
    }

    internal static class VoidBlackThreadHooks
    {
        [HarmonyPatch(typeof(BlackThreadState), nameof(BlackThreadState.OnStart))]
        [HarmonyPrefix]
        private static bool OnBlackThreadOnStartPrefix(BlackThreadState __instance, ref bool __result)
        {
            return VoidBlackThreadHelper.HandleOnStartPrefix(__instance, ref __result);
        }

        [HarmonyPatch(typeof(BlackThreadState), "SetupThreaded")]
        [HarmonyPrefix]
        private static bool OnBlackThreadSetupThreadedPrefix(BlackThreadState __instance, bool isFirst)
        {
            return VoidBlackThreadHelper.HandleSetupThreadedPrefix(__instance, isFirst);
        }
    }
}
