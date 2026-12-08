using SPT.Reflection.Patching;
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

        // COMET 1.0.0 through 1.2.0: Comet.Client.Plugin.ApplyLocalExposure(SAIN Enemy enemy, ref float __result)
        internal static MethodInfo FindTarget()
            => TryResolveTarget(out _);

        private static MethodInfo TryResolveTarget(out Func<object, EnemyInfo> getter)
        {
            getter = null;
            var plugin = AccessTools.TypeByName("Comet.Client.Plugin");
            if (plugin == null)
                return null;

            var method = AccessTools.Method(plugin, "ApplyLocalExposure");
            if (method == null || method.ReturnType != typeof(void))
                return null;

            var parameters = method.GetParameters();
            if (parameters.Length < 2)
                return null;

            if (parameters[1].ParameterType != typeof(float).MakeByRefType())
                return null;

            var enemyType = parameters[0].ParameterType;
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

        [PatchPrefix]
        public static bool PatchPrefix(object __0)
        {
            if (__0 == null)
                return true;

            var getter = Volatile.Read(ref enemyInfoOf);
            if (getter == null)
                return true;

            if (ThatsLitPlugin.DarknessImpactScaleOffset == null
                || ThatsLitPlugin.BrightnessImpactScaleOffset == null
                || (ThatsLitPlugin.DarknessImpactScale <= 0f && ThatsLitPlugin.BrightnessImpactScale <= 0f))
                return true;

            return !SeenCoefPatch.AppliesBrightness(getter(__0));
        }
    }
}
