using SPT.Reflection.Patching;
using EFT;
using HarmonyLib;
using System;
using System.Reflection;

namespace ThatsLit
{
    // SAIN slows a bot's first sight at night for every target. For a human whose brightness That's Lit applies,
    // drop that delay so darkness is judged once. Results of 1 or less are SAIN's light effects and stay.
    public class SainNightHandoffPatch : ModulePatch
    {
        private static Func<object, EnemyInfo> enemyInfoOf;

        // SAIN 4.5.x: float EnemyGainSightClass.CalcTimeModifier(bool flareEnabled, Enemy Enemy)
        internal static MethodInfo FindTarget()
        {
            var type = AccessTools.TypeByName("SAIN.SAINComponent.Classes.EnemyClasses.EnemyGainSightClass");
            return type == null ? null : AccessTools.Method(type, "CalcTimeModifier");
        }

        protected override MethodBase GetTargetMethod()
        {
            var target = FindTarget();
            enemyInfoOf = SainEnemy.EnemyInfoGetter(target.GetParameters()[1].ParameterType);
            return target;
        }

        [PatchPostfix]
        public static void PatchPostfix(object __1, ref float __result)
        {
            if (__result > 1f && __1 != null && SeenCoefPatch.AppliesBrightness(enemyInfoOf(__1)))
                __result = 1f;
        }
    }
}
