using System.Reflection;
using UnityEngine;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace ThatsLit.Patches.Vision
{
    public class BlindFirePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            // EFT 40743: the obfuscated aiming class is now BotAimingData; the end point is stored in
            // _endTargetPoint by UpdateEndTargetPoint() (the getter is a plain field read now).
            return AccessTools.Method(typeof(BotAimingData), nameof(BotAimingData.UpdateEndTargetPoint));
        }

        [PatchPrefix]
        public static void Prefix(BotAimingData __instance, out Vector3 __state)
        {
            __state = __instance != null ? __instance._endTargetPoint : default;
        }

        [PatchPostfix]
        public static void Postfix(BotAimingData __instance, BotOwner ____owner, Vector3 __state)
        {
            if (!ThatsLitPlugin.EnabledMod.Value) return;
            if (!ThatsLitPlugin.ForceBlindFireScatter.Value) return;
            if (__instance == null || ____owner == null || ____owner.IsDead) return;

            var role = ____owner.Profile?.Info?.Settings?.Role;
            if (ThatsLitPlugin.PMCOnlyMode.Value && !Utility.IsPMCSpawnType(role))
                return;
            if (!ThatsLitPlugin.IncludeBosses.Value && Utility.GetBotImpactType(role ?? WildSpawnType.assault) == BotImpactType.BOSS)
                return;

            ThatsLitPlugin.swBlindFireScatter.MaybeResume();
            try
            {
                Player botPlayer = ____owner.GetPlayer;
                if (botPlayer == null
                 || (botPlayer.HandsController as Player.FirearmController)?.Blindfire != true)
                    return;

                // Only scatter when UpdateEndTargetPoint actually recomputed _endTargetPoint,
                // preventing unbounded random-walk drift across frames.
                if (__instance._endTargetPoint == __state)
                    return;

                float dis = Vector3.Distance(__instance._endTargetPoint, botPlayer.Position);
                float scatterRadius = Mathf.Lerp(0.35f, 5f, Mathf.InverseLerp(3f, 200f, dis));
                __instance._endTargetPoint += UnityEngine.Random.insideUnitSphere * scatterRadius;
                __instance.UpdateLookDir();
            }
            finally
            {
                ThatsLitPlugin.swBlindFireScatter.Stop();
            }
        }
    }
}
