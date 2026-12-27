using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MechJebTiltEmCompat
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class MechJebTiltEmCompatHarmonyBootstrap : MonoBehaviour
    {
        public const string HarmonyId = "rafif.MechJebTiltEmCompat";
        private static bool _patched;

        private void Awake()
        {
            if (_patched)
            {
                return;
            }

            try
            {
                var harmony = new Harmony(HarmonyId);
                harmony.PatchAll(Assembly.GetExecutingAssembly());
                _patched = true;
                Debug.Log($"[MechJebTiltEmCompat] Harmony patches applied ({HarmonyId}).");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[MechJebTiltEmCompat] Failed to apply Harmony patches: {ex}");
            }
        }
    }
}
