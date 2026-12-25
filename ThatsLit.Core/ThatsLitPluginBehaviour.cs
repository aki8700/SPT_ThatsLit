using System;
using UnityEngine;

namespace ThatsLit
{
    public sealed class ThatsLitPluginBehaviour : MonoBehaviour
    {
        public ThatsLitPluginBehaviour(IntPtr ptr) : base(ptr) { }
        private void Start() => ThatsLitPlugin.Instance?.VerifySyncInstalled();
        private void Update() => ThatsLitPlugin.Instance?.Tick();
    }
}
