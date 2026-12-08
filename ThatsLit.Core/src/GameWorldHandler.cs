using Comfort.Common;
using EFT;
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
            else if (ThatsLitGameWorld == null)
            {
                ThatsLitGameWorld = gameWorld.GetOrAddComponent<ThatsLitGameworld>();
            }
            else if (ThatsLitGameWorld.gameObject != gameWorld.gameObject)
            {
                Object.Destroy(ThatsLitGameWorld);
                ThatsLitGameWorld = null;
                return;
            }
        }

        public static ThatsLitGameworld ThatsLitGameWorld { get; private set; }
    }
}
