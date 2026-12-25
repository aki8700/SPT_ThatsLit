using SPTushonka.Reflection.Patching;
using EFT;
using HarmonyLib;
using System;
using System.Reflection;
using System.Threading;

namespace ThatsLit
{
    // COMET (com.chazut.comet) scales SAIN's first-sight speed by local light for every target.
    // For a human target that That's Lit already darkens or brightens, skip COMET's factor so the delay is not applied twice.
    // COMET keeps lighting for AI targets and for humans That's Lit has no brightness for (e.g. Fika remotes without Sync).
    public class CometLightingHandoffPatch : ModulePatch
    {
        internal const string CometGuid = "com.chazut.comet";

        private static Func<object, EnemyInfo> enemyInfoOf;

        // COMET 1.0.0 through 1.3.0: Comet.Client.Plugin.ApplyLocalExposure(SAIN Enemy enemy, ref float __result)
        internal static MethodInfo FindTarget()
            => TryResolveTarget(out _);

        private static MethodInfo TryResolveTarget(out Func<object, EnemyInfo> getter)
        {
            getter = null;
            var plugin = AccessTools.TypeByName("Comet.Client.Plugin");
            if (plugin == null)
                return null;

            var methods = AccessTools.GetDeclaredMethods(plugin);
            if (methods == null)
                return null;

            MethodInfo fallbackMethod = null;
            Func<object, EnemyInfo> fallbackGetter = null;
            Type floatByRef = typeof(float).MakeByRefType();

            for (int i = 0; i < methods.Count; i++)
            {
                var method = methods[i];
                if (method == null
                    || method.Name != "ApplyLocalExposure"
                    || method.IsGenericMethod
                    || method.ContainsGenericParameters
                    || method.ReturnType != typeof(void))
                    continue;

                var parameters = method.GetParameters();
                if (parameters.Length < 2)
                    continue;

                if (parameters[1].ParameterType != floatByRef)
                    continue;

                var enemyType = parameters[0].ParameterType;
                if (enemyType == null || enemyType.IsByRef)
                    continue;

                var candidateGetter = SainEnemy.TryCreateEnemyInfoGetter(enemyType);
                if (candidateGetter == null)
                    continue;

                if (parameters.Length == 2)
                {
                    getter = candidateGetter;
                    return method;
                }

                if (fallbackMethod == null)
                {
                    fallbackMethod = method;
                    fallbackGetter = candidateGetter;
                }
            }

            getter = fallbackGetter;
            return fallbackMethod;
        }

        protected override MethodBase GetTargetMethod()
        {
            var target = TryResolveTarget(out var getter);
            Volatile.Write(ref enemyInfoOf, getter);
            return target;
        }

        public struct HandoffState
        {
            public bool active;
            public bool blockDelaying;
            public bool blockFastening;
            public float before;
        }

        [PatchPrefix]
        public static bool PatchPrefix(object __0, ref float __1, ref HandoffState __state)
        {
            __state = default;
            if (__0 == null || float.IsNaN(__1) || float.IsInfinity(__1))
                return true;

            if (ThatsLitPlugin.EnabledMod?.Value != true || ThatsLitPlugin.EnabledLighting?.Value != true)
                return true;

            var getter = Volatile.Read(ref enemyInfoOf);
            if (getter == null)
                return true;

            var info = getter(__0);
            if (info == null || info.Person == null || info.Person.IsAI)
                return true;

            bool delaysDarkness = ThatsLitPlugin.DarknessImpactScaleOffset != null
                && ThatsLitPlugin.FinalImpactScaleDelaying != null
                && ThatsLitPlugin.DarknessImpactScale > 0f
                && ThatsLitPlugin.FinalImpactScaleDelaying.Value > 0f;
            bool speedsBrightness = ThatsLitPlugin.BrightnessImpactScaleOffset != null
                && ThatsLitPlugin.FinalImpactScaleFastening != null
                && ThatsLitPlugin.BrightnessImpactScale > 0f
                && ThatsLitPlugin.FinalImpactScaleFastening.Value > 0f;
            if (!delaysDarkness && !speedsBrightness)
                return true;

            if (!SeenCoefPatch.AppliesBrightness(info))
                return true;

            if (delaysDarkness && speedsBrightness)
            {
                __state = default;
                return false;
            }

            __state = new HandoffState
            {
                active = true,
                blockDelaying = delaysDarkness,
                blockFastening = speedsBrightness,
                before = __1,
            };
            return true;
        }

        [PatchPostfix]
        public static void PatchPostfix(ref float __1, HandoffState __state)
        {
            if (!__state.active)
                return;

            if (float.IsNaN(__1) || float.IsInfinity(__1))
            {
                __1 = __state.before;
                return;
            }

            // SAIN divides native acquisition speed by this modifier:
            // larger value (__1 > before) => slower sight (darkness/delaying),
            // smaller value (__1 < before) => faster sight (brightness/fastening).
            if ((__state.blockDelaying && __1 > __state.before)
                || (__state.blockFastening && __1 < __state.before))
            {
                __1 = __state.before;
            }
        }
    }
}
