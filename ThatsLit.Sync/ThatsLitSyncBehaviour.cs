using System;
using UnityEngine;

namespace ThatsLit.Sync
{
    public sealed class ThatsLitSyncBehaviour : MonoBehaviour
    {
        public ThatsLitSyncBehaviour(IntPtr ptr) : base(ptr) { }
        private void Update() => ThatsLitSyncPlugin.Instance?.Tick();
        private void OnDestroy() => ThatsLitSyncPlugin.Instance?.UnloadRuntime();
    }
}
