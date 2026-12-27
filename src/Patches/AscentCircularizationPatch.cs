using System;
using HarmonyLib;
using MechJebLib.Functions;
using MechJebLib.Primitives;
using MechJebLib.Utils;
using MuMech;
using UnityEngine;

namespace MechJebTiltEmCompat.Patches
{
    /// <summary>
    /// Ensures Ascent Guidance circularization respects the tilted equatorial frame and the
    /// launched orbital branch (+/- DesiredInclination) instead of forcing an ascending-only
    /// plane flip or an unreachable inclination change at apoapsis.
    /// </summary>
    [HarmonyPatch(typeof(MechJebModuleAscentBaseAutopilot), "DriveCircularizationBurn")]
    internal static class AscentCircularizationPatch
    {
        private const double ReachabilityMarginDeg = 0.5;
        private const double MaxTrimInclinationGapDeg = 5.0;

        private static readonly AccessTools.FieldRef<MechJebModuleAscentBaseAutopilot, bool> PlacedCircularizeNodeRef =
            AccessTools.FieldRefAccess<MechJebModuleAscentBaseAutopilot, bool>("_placedCircularizeNode");

        [HarmonyPrefix]
        private static bool PrefixDriveCircularizationBurn(MechJebModuleAscentBaseAutopilot __instance)
        {
            if (__instance == null || !TiltFrameHelper.IsTiltEmActive)
            {
                return true;
            }

            if (PlacedCircularizeNodeRef(__instance))
            {
                return true;
            }

            Vessel vessel = __instance.Vessel;
            MechJebModuleAscentSettings settings = __instance.Core?.AscentSettings;
            Orbit orbit = __instance.Orbit;
            VesselState vesselState = __instance.VesselState;

            if (vessel == null || settings == null || orbit == null || orbit.referenceBody == null || vesselState == null)
            {
                return true;
            }

            if (!vessel.patchedConicsUnlocked() || settings.SkipCircularization || orbit.eccentricity >= 1.0)
            {
                return true;
            }

            if (!TiltFrameHelper.NeedsTiltTransform(orbit.referenceBody))
            {
                return true;
            }

            double apUT = orbit.NextApoapsisTime(vesselState.time);
            if (!TiltFrameHelper.IsFinite(apUT))
            {
                return true;
            }

            double desiredInc = settings.DesiredInclination.Val;
            Vector3d dvInc = ComputeSafeAscentInclinationTrim(
                orbit,
                apUT,
                desiredInc,
                out double apLatDeg,
                out double currentIncDeg,
                out double chosenIncDeg,
                out string skipReason);

            Orbit orbitAfterInc = dvInc.sqrMagnitude > 1e-6 ? orbit.PerturbedOrbit(apUT, dvInc) : orbit;
            Vector3d dvCirc = OrbitalManeuverCalculator.DeltaVToCircularize(orbitAfterInc, apUT);
            Vector3d totalDv = dvInc + dvCirc;

            if (!TiltFrameHelper.IsFinite(totalDv))
            {
                Debug.LogWarning("[MechJebTiltEmCompat] Non-finite circularization dV computed; falling back to stock MechJeb.");
                return true;
            }

            vessel.RemoveAllManeuverNodes();
            vessel.PlaceManeuverNode(orbit, totalDv, apUT);
            PlacedCircularizeNodeRef(__instance) = true;
            __instance.Core.Node.ExecuteOneNode(__instance);

            string reasonSuffix = string.IsNullOrEmpty(skipReason) ? string.Empty : $" [{skipReason}]";
            Debug.Log(
                $"[MechJebTiltEmCompat] Ascent circularization on {orbit.referenceBody.bodyName}: " +
                $"targetInc={desiredInc:F2} deg (branch={chosenIncDeg:F2} deg), currentEqInc={currentIncDeg:F2} deg, " +
                $"apEqLat={apLatDeg:F2} deg, dvInc={dvInc.magnitude:F1} m/s, dvCirc={dvCirc.magnitude:F1} m/s, " +
                $"total={totalDv.magnitude:F1} m/s{reasonSuffix}");

            // Continue into original method so DriveDeployableComponents() and Status updates still run.
            return true;
        }

        private static Vector3d ComputeSafeAscentInclinationTrim(
            Orbit orbit,
            double apUT,
            double desiredIncDeg,
            out double apLatDeg,
            out double currentIncDeg,
            out double chosenIncDeg,
            out string skipReason)
        {
            apLatDeg = double.NaN;
            currentIncDeg = double.NaN;
            chosenIncDeg = desiredIncDeg;
            skipReason = null;

            if (!TiltFrameHelper.TryGetBodyEquatorialStateVectorsAtUT(orbit, apUT, out V3 rEq, out V3 vEq, out _))
            {
                skipReason = "in-plane fallback: state vectors unavailable";
                return Vector3d.zero;
            }

            apLatDeg = Statics.Rad2Deg(Astro.LatitudeFromBCI(rEq));
            currentIncDeg = Statics.Rad2Deg(Astro.IncFromStateVectors(rEq, vEq));

            double absInc = NormalizeInclinationMagnitude(desiredIncDeg);
            double minReachableLat = Math.Min(absInc, 180.0 - absInc);

            if (Math.Abs(apLatDeg) > minReachableLat + ReachabilityMarginDeg)
            {
                skipReason = "in-plane: target inclination unreachable at apoapsis latitude";
                return Vector3d.zero;
            }

            double incGap = Math.Abs(currentIncDeg - absInc);
            if (incGap > MaxTrimInclinationGapDeg)
            {
                skipReason = $"in-plane: launched inclination differs by {incGap:F1} deg (> {MaxTrimInclinationGapDeg:F1} deg trim limit)";
                return Vector3d.zero;
            }

            Vector3d dvPos = OrbitalManeuverCalculator.DeltaVToChangeInclination(orbit, apUT, absInc);
            Vector3d dvNeg = OrbitalManeuverCalculator.DeltaVToChangeInclination(orbit, apUT, -absInc);

            bool posValid = TiltFrameHelper.IsFinite(dvPos);
            bool negValid = TiltFrameHelper.IsFinite(dvNeg);

            if (posValid && negValid)
            {
                if (dvPos.sqrMagnitude <= dvNeg.sqrMagnitude)
                {
                    chosenIncDeg = absInc;
                    return dvPos;
                }

                chosenIncDeg = -absInc;
                return dvNeg;
            }

            if (posValid)
            {
                chosenIncDeg = absInc;
                return dvPos;
            }

            if (negValid)
            {
                chosenIncDeg = -absInc;
                return dvNeg;
            }

            skipReason = "in-plane fallback: non-finite inclination trim";
            return Vector3d.zero;
        }

        private static double NormalizeInclinationMagnitude(double incDeg)
        {
            double abs = Math.Abs(incDeg) % 360.0;
            if (abs > 180.0)
            {
                abs = 360.0 - abs;
            }

            return abs;
        }
    }
}
