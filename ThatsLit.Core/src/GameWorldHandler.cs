using Comfort.Common;
using EFT;
using System.Collections.Generic;
using UnityEngine;

namespace ThatsLit
{
    public class GameWorldHandler
    {
        public static void Update()
        {
            var gameWorld = Singleton<GameWorld>.Instance;
            if (gameWorld == null)
            {
                if (ThatsLitGameWorld != null)
                    Object.Destroy(ThatsLitGameWorld);
                ThatsLitGameWorld = null;
            }
            else if (ThatsLitGameWorld == null || ThatsLitGameWorld.gameObject != gameWorld.gameObject)
            {
                if (ThatsLitGameWorld != null)
                    Object.Destroy(ThatsLitGameWorld);
                ThatsLitGameWorld = gameWorld.GetOrAddComponent<ThatsLitGameworld>();
            }
        }

        public static ThatsLitGameworld ThatsLitGameWorld { get; private set; }
    }
}
