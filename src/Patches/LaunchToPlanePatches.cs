using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MuMech;
using UnityEngine;

namespace MechJebTiltEmCompat.Patches
{
    /// <summary>
    /// Aligns VesselState.celestialLongitude and AscentMenu Launch-to-Plane / Launch-to-LAN
    /// target orbital elements with TiltEm's tilted equatorial frame.
    /// </summary>
    [HarmonyPatch(typeof(VesselState), "UpdateBasicInfo")]
    internal static class VesselStateCelestialLongitudePatch
    {
        [HarmonyPostfix]
        private static void PostfixUpdateBasicInfo(VesselState __instance, Vessel vessel)
        {
            if (__instance == null || vessel == null || !TiltFrameHelper.NeedsTiltTransform(vessel.mainBody))
            {
                return;
            }

            double lonEq = TiltFrameHelper.GetBodyEquatorialLongitudeDeg(__instance.orbitalPosition, vessel.mainBody);
            if (TiltFrameHelper.IsFinite(lonEq))
            {
                __instance.celestialLongitude.Value = lonEq;
            }
        }
    }

    [HarmonyPatch(typeof(MechJebModuleAscentMenu), "ShowAutoWarpGUIElements")]
    internal static class AscentMenuLaunchToPlanePatch
    {
        private static readonly FieldInfo OrbitLanField = AccessTools.Field(typeof(Orbit), nameof(Orbit.LAN));
        private static readonly FieldInfo OrbitIncField = AccessTools.Field(typeof(Orbit), nameof(Orbit.inclination));
        private static readonly MethodInfo GetEffectiveLanMethod =
            AccessTools.Method(typeof(AscentMenuLaunchToPlanePatch), nameof(GetEffectiveTargetLan));
        private static readonly MethodInfo GetEffectiveIncMethod =
            AccessTools.Method(typeof(AscentMenuLaunchToPlanePatch), nameof(GetEffectiveTargetInclination));

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> TranspileShowAutoWarpGUIElements(IEnumerable<CodeInstruction> instructions)
        {
            int lanReplacements = 0;
            int incReplacements = 0;

            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, OrbitLanField))
                {
                    lanReplacements++;
                    yield return new CodeInstruction(OpCodes.Call, GetEffectiveLanMethod)
                    {
                        labels = instruction.labels,
                        blocks = instruction.blocks
                    };
                    continue;
                }

                if (instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, OrbitIncField))
                {
                    incReplacements++;
                    yield return new CodeInstruction(OpCodes.Call, GetEffectiveIncMethod)
                    {
                        labels = instruction.labels,
                        blocks = instruction.blocks
                    };
                    continue;
                }

                yield return instruction;
            }

            if (lanReplacements == 0 || incReplacements == 0)
            {
                Debug.LogWarning(
                    $"[MechJebTiltEmCompat] AscentMenu ShowAutoWarpGUIElements transpiler replaced " +
                    $"{lanReplacements} LAN read(s) and {incReplacements} inclination read(s).");
            }
        }

        private static double GetEffectiveTargetLan(Orbit targetOrbit)
        {
            if (targetOrbit == null)
            {
                return 0.0;
            }

            if (TiltFrameHelper.TryGetTargetLocalElements(targetOrbit, null, out var local))
            {
                return local.LongitudeOfAscendingNode;
            }

            return targetOrbit.LAN;
        }

        private static double GetEffectiveTargetInclination(Orbit targetOrbit)
        {
            if (targetOrbit == null)
            {
                return 0.0;
            }

            if (TiltFrameHelper.TryGetTargetLocalElements(targetOrbit, null, out var local))
            {
                return local.Inclination;
            }

            return targetOrbit.inclination;
        }
    }
}
