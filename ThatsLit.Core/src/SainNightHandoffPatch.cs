using SPTushonka.Reflection.Patching;
using EFT;
using HarmonyLib;
using System;
using System.Reflection;
using System.Threading;

namespace ThatsLit
{
    // SAIN slows a bot's first sight at night for every target. For a human whose brightness That's Lit applies,
    // drop that delay so darkness is judged once. Results of 1 or less are SAIN's light effects and stay.
    public class SainNightHandoffPatch : ModulePatch
    {
        private static Func<object, EnemyInfo> enemyInfoOf;

        // SAIN 4.5.x: float EnemyGainSightClass.CalcTimeModifier(bool flareEnabled, Enemy Enemy)
        internal static MethodInfo FindTarget()
            => TryResolveTarget(out _);

        private static MethodInfo TryResolveTarget(out Func<object, EnemyInfo> getter)
        {
            getter = null;
            var type = AccessTools.TypeByName("SAIN.SAINComponent.Classes.EnemyClasses.EnemyGainSightClass");
            if (type == null)
                return null;

            var methods = AccessTools.GetDeclaredMethods(type);
            if (methods == null)
                return null;

            MethodInfo fallbackMethod = null;
            Func<object, EnemyInfo> fallbackGetter = null;

            for (int i = 0; i < methods.Count; i++)
            {
                var method = methods[i];
                if (method == null
                    || method.Name != "CalcTimeModifier"
                    || method.IsGenericMethod
                    || method.ContainsGenericParameters
                    || method.ReturnType != typeof(float))
                    continue;

                var parameters = method.GetParameters();
                if (parameters.Length < 2)
                    continue;

                if (parameters[0].ParameterType != typeof(bool))
                    continue;

                var enemyType = parameters[1].ParameterType;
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

        [PatchPostfix]
        public static void PatchPostfix(object __1, ref float __result)
        {
            if (float.IsNaN(__result) || float.IsInfinity(__result))
                return;
            if (__result <= 1f || __1 == null)
                return;

            if (ThatsLitPlugin.EnabledMod?.Value != true || ThatsLitPlugin.EnabledLighting?.Value != true)
                return;

            var getter = Volatile.Read(ref enemyInfoOf);
            if (getter == null)
                return;

            var info = getter(__1);
            if (info == null || info.Person == null || info.Person.IsAI)
                return;

            if (ThatsLitPlugin.DarknessImpactScaleOffset == null
                || ThatsLitPlugin.FinalImpactScaleDelaying == null
                || ThatsLitPlugin.DarknessImpactScale <= 0f
                || ThatsLitPlugin.FinalImpactScaleDelaying.Value <= 0f)
                return;

            if (SeenCoefPatch.AppliesBrightness(info))
                __result = 1f;
        }
    }
}
