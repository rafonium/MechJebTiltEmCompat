using System;
using HarmonyLib;
using MechJebLib.Maneuvers;
using MechJebLib.Primitives;
using MechJebLib.Utils;
using MuMech;

namespace MechJebTiltEmCompat.Patches
{
    /// <summary>
    /// Evaluates inclination-change delta-v and launch-azimuth heading in the reference body's
    /// true tilted equatorial frame instead of KSP's raw Planetarium.Zup local frame.
    /// Fixes Ascent Guidance circularization, Ascent Guidance heading steering, and
    /// Maneuver Planner "Change inclination" for all TiltEm-tilted bodies.
    /// </summary>
    [HarmonyPatch(typeof(OrbitalManeuverCalculator))]
    internal static class OrbitalManeuverCalculatorPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(OrbitalManeuverCalculator.DeltaVToChangeInclination))]
        private static bool PrefixDeltaVToChangeInclination(
            Orbit o,
            double ut,
            double newInclination,
            ref Vector3d __result)
        {
            if (o == null || o.referenceBody == null || !TiltFrameHelper.NeedsTiltTransform(o.referenceBody))
            {
                return true;
            }

            if (!TiltFrameHelper.TryGetBodyEquatorialStateVectorsAtUT(o, ut, out V3 rEq, out V3 vEq, out Planetarium.CelestialFrame eqFrame))
            {
                return true;
            }

            V3 dvEq = Simple.DeltaVToChangeInclination(rEq, vEq, Statics.Deg2Rad(newInclination));
            if (!TiltFrameHelper.IsFinite(dvEq))
            {
                return true;
            }

            Vector3d dvWorld = TiltFrameHelper.BodyEquatorialToWorld(dvEq, in eqFrame);
            if (!TiltFrameHelper.IsFinite(dvWorld))
            {
                return true;
            }

            __result = dvWorld;
            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(OrbitalManeuverCalculator.HeadingForLaunchInclination))]
        private static bool PrefixHeadingForLaunchInclination(
            Orbit o,
            double inclinationDegrees,
            double desiredApoapsis,
            ref double __result)
        {
            if (o == null || o.referenceBody == null || !TiltFrameHelper.NeedsTiltTransform(o.referenceBody))
            {
                return true;
            }

            if (!TiltFrameHelper.TryGetBodyEquatorialStateVectorsAtUT(o, Planetarium.GetUniversalTime(), out V3 rEq, out V3 vEq, out _))
            {
                return true;
            }

            double rotPeriod = o.referenceBody.rotationPeriod;
            double rotFreq = Math.Abs(rotPeriod) > 1e-6 ? (Math.PI * 2.0 / rotPeriod) : 0.0;

            double headingRad = Simple.HeadingForLaunchInclination(
                o.referenceBody.gravParameter,
                rEq,
                vEq,
                Statics.Deg2Rad(inclinationDegrees),
                rotFreq,
                o.referenceBody.Radius + desiredApoapsis);

            if (!TiltFrameHelper.IsFinite(headingRad))
            {
                return true;
            }

            __result = Statics.Rad2Deg(headingRad);
            return false;
        }
    }
}
