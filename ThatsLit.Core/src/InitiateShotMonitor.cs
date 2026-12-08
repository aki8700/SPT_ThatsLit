using SPT.Reflection.Patching;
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
        public static void PatchPostfix(Player.FirearmController __instance, Vector3 shotDirection, Player ____player)
        {
            if (____player == null || ____player.IsAI)
                return;

            if (float.IsNaN(shotDirection.x) || float.IsNaN(shotDirection.y) || float.IsNaN(shotDirection.z)
             || float.IsInfinity(shotDirection.x) || float.IsInfinity(shotDirection.y) || float.IsInfinity(shotDirection.z)
             || shotDirection.sqrMagnitude <= 1e-6f)
                return;

            ThatsLitPlayer player = null;
            Singleton<ThatsLitGameworld>.Instance?.AllThatsLitPlayers?.TryGetValue(____player, out player);
            if (player == null)
                return;

            player.lastShotVector = shotDirection;
            player.lastShotTime = Time.time;
        }
    }
}
