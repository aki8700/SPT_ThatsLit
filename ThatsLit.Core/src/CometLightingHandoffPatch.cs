using SPT.Reflection.Patching;
using EFT;
using HarmonyLib;
using System;
using System.Linq.Expressions;
using System.Reflection;

namespace ThatsLit
{
    // COMET (com.chazut.comet) scales SAIN's first-sight speed by local light for every target.
    // For a human target that That's Lit already darkens or brightens, skip COMET's factor so the delay is not applied twice.
    // COMET keeps lighting for AI targets and for humans That's Lit has no brightness for (e.g. Fika remotes without Sync).
    public class CometLightingHandoffPatch : ModulePatch
    {
        internal const string CometGuid = "com.chazut.comet";

        private static Func<object, EnemyInfo> enemyInfoOf;

        // COMET 1.0.0 through 1.2.0: Comet.Client.Plugin.ApplyLocalExposure(SAIN Enemy enemy, ref float __result)
        internal static MethodInfo FindTarget()
        {
            var plugin = AccessTools.TypeByName("Comet.Client.Plugin");
            return plugin == null ? null : AccessTools.Method(plugin, "ApplyLocalExposure");
        }

        protected override MethodBase GetTargetMethod()
        {
            var target = FindTarget();
            var enemy = Expression.Parameter(typeof(object));
            var enemyType = target.GetParameters()[0].ParameterType;
            enemyInfoOf = Expression.Lambda<Func<object, EnemyInfo>>(
                Expression.PropertyOrField(Expression.Convert(enemy, enemyType), "EnemyInfo"), enemy).Compile();
            return target;
        }

        [PatchPrefix]
        public static bool PatchPrefix(object __0)
            => __0 == null || !SeenCoefPatch.AppliesBrightness(enemyInfoOf(__0));
    }
}
