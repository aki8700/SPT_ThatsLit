using SPTushonka.Reflection.Patching;
using HarmonyLib;
using System.Reflection;
using UnityEngine;
using Comfort.Common;
using EFT;

namespace ThatsLit.Patches.Vision
{
    public class InitiateShotMonitor : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.InitiateShot));
        }

        [PatchPostfix]
        public static void PatchPostfix(Player.FirearmController __instance, Vector3 shotDirection)
        {
            if (!ThatsLitPlugin.EnabledMod.Value)
                return;
            Player ownerPlayer = __instance?._player;
            if (ownerPlayer == null || ownerPlayer.IsAI)
                return;

            float sqrMag = shotDirection.sqrMagnitude;
            if (float.IsNaN(sqrMag) || float.IsInfinity(sqrMag) || sqrMag <= 1e-6f)
                return;

            ThatsLitPlayer player = null;
            ThatsLitGameworld.Instance?.AllThatsLitPlayers?.TryGetValue(ownerPlayer, out player);
            if (player == null)
                return;

            player.lastShotVector = shotDirection / Mathf.Sqrt(sqrMag);
            player.lastShotTime = Time.time;
        }
    }
}
