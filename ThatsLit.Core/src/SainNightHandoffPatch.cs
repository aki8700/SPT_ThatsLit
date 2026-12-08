using SPT.Reflection.Patching;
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

            var method = AccessTools.Method(type, "CalcTimeModifier");
            if (method == null || method.ReturnType != typeof(float))
                return null;

            var parameters = method.GetParameters();
            if (parameters.Length < 2)
                return null;

            if (parameters[0].ParameterType != typeof(bool))
                return null;

            var enemyType = parameters[1].ParameterType;
            if (enemyType == null || enemyType.IsByRef)
                return null;

            getter = SainEnemy.TryCreateEnemyInfoGetter(enemyType);
            return getter != null ? method : null;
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

            var getter = Volatile.Read(ref enemyInfoOf);
            if (getter == null)
                return;

            if (ThatsLitPlugin.DarknessImpactScaleOffset == null
                || ThatsLitPlugin.FinalImpactScaleDelaying == null
                || ThatsLitPlugin.DarknessImpactScale <= 0f
                || ThatsLitPlugin.FinalImpactScaleDelaying.Value <= 0f)
                return;

            if (SeenCoefPatch.AppliesBrightness(getter(__1)))
                __result = 1f;
        }
    }
}
