using System.Collections.Generic;
using HarmonyLib;
using MechJebLib.Primitives;
using MechJebLib.PVG;
using MechJebLibBindings;
using MuMech;
using UnityEngine;

namespace MechJebTiltEmCompat.Patches
{
    /// <summary>
    /// Transforms PVG (Primer Vector Guidance) initial state vectors, target plane elements,
    /// inertial steering vectors, and map trajectory previews into TiltEm's body-equatorial frame.
    /// </summary>
    [HarmonyPatch(typeof(MechJebModulePVGGlueBall), nameof(MechJebModulePVGGlueBall.SetTarget))]
    internal static class PvgGlueBallSetTargetPatch
    {
        private struct SavedStageState
        {
            public bool Active;
            public V3 VacR;
            public V3 VacV;
            public V3 VacU;
        }

        [HarmonyPrefix]
        private static void PrefixSetTarget(
            MechJebModulePVGGlueBall __instance,
            ref double inclination,
            ref double lan,
            out SavedStageState __state)
        {
            __state = default;
            if (__instance == null || __instance.MainBody == null || !TiltFrameHelper.NeedsTiltTransform(__instance.MainBody))
            {
                return;
            }

            MechJebModuleStageStats stageStats = __instance.Core?.StageStats;
            if (stageStats == null)
            {
                return;
            }

            Planetarium.CelestialFrame eqFrame = TiltFrameHelper.GetEquatorialFrame(__instance.MainBody);

            __state = new SavedStageState
            {
                Active = true,
                VacR = stageStats.VacR,
                VacV = stageStats.VacV,
                VacU = stageStats.VacU
            };

            stageStats.VacR = TiltFrameHelper.CelestialToBodyEquatorial(stageStats.VacR, in eqFrame);
            stageStats.VacV = TiltFrameHelper.CelestialToBodyEquatorial(stageStats.VacV, in eqFrame);
            stageStats.VacU = TiltFrameHelper.CelestialToBodyEquatorial(stageStats.VacU, in eqFrame);

            MechJebModuleAscentSettings settings = __instance.Core.AscentSettings;
            MechJebModuleTargetController target = __instance.Core.Target;
            if (settings != null && target != null && target.NormalTargetExists &&
                (settings.LaunchingToPlane || settings.LaunchingToMatchLan) &&
                TiltFrameHelper.TryGetTargetLocalElements(target.TargetOrbit, __instance.MainBody, out var local))
            {
                lan = local.LongitudeOfAscendingNode;
                if (settings.LaunchingToPlane)
                {
                    int sign = settings.DesiredInclination.Val < 0.0 ? -1 : 1;
                    inclination = sign * local.Inclination;
                }
            }
        }

        [HarmonyFinalizer]
        private static void FinalizerSetTarget(MechJebModulePVGGlueBall __instance, SavedStageState __state)
        {
            if (!__state.Active)
            {
                return;
            }

            MechJebModuleStageStats stageStats = __instance?.Core?.StageStats;
            if (stageStats == null)
            {
                return;
            }

            stageStats.VacR = __state.VacR;
            stageStats.VacV = __state.VacV;
            stageStats.VacU = __state.VacU;
        }
    }

    [HarmonyPatch(typeof(MechJebModuleGuidanceController))]
    internal static class PvgGuidanceControllerPatches
    {
        private static readonly AccessTools.FieldRef<MechJebModuleGuidanceController, List<Vector3d>> TrajectoryRef =
            AccessTools.FieldRefAccess<MechJebModuleGuidanceController, List<Vector3d>>("_trajectory");

        private static readonly AccessTools.FieldRef<MechJebModuleGuidanceController, Orbit> FinalOrbitRef =
            AccessTools.FieldRefAccess<MechJebModuleGuidanceController, Orbit>("_finalOrbit");

        [HarmonyPostfix]
        [HarmonyPatch("UpdatePitchAndHeading")]
        private static void PostfixUpdatePitchAndHeading(MechJebModuleGuidanceController __instance)
        {
            if (__instance == null || __instance.Solution == null || __instance.Status == PVGStatus.TERMINAL_RCS)
            {
                return;
            }

            if (!TiltFrameHelper.NeedsTiltTransform(__instance.MainBody))
            {
                return;
            }

            // Original code set Inertial = inertialEq.V3ToWorldRotated() assuming Celestial frame.
            // Recover inertialEq cleanly and re-project from Body Equatorial -> Celestial -> Unity World.
            V3 inertialEq = __instance.Inertial.WorldToV3Rotated();
            Planetarium.CelestialFrame eqFrame = TiltFrameHelper.GetEquatorialFrame(__instance.MainBody);
            Vector3d worldInertial = TiltFrameHelper.BodyEquatorialToWorld(inertialEq, in eqFrame);
            if (TiltFrameHelper.IsFinite(worldInertial))
            {
                __instance.Inertial = worldInertial;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch("DrawTrajetory")]
        private static bool PrefixDrawTrajectory(MechJebModuleGuidanceController __instance)
        {
            if (__instance == null || __instance.Solution == null || !__instance.Enabled ||
                !MapView.MapIsEnabled || !__instance.ShouldDrawTrajectory)
            {
                return true;
            }

            if (!TiltFrameHelper.NeedsTiltTransform(__instance.MainBody))
            {
                return true;
            }

            Solution solution = __instance.Solution;
            CelestialBody body = __instance.MainBody;
            Planetarium.CelestialFrame eqFrame = TiltFrameHelper.GetEquatorialFrame(body);
            List<Vector3d> trajectory = TrajectoryRef(__instance);
            Orbit finalOrbit = FinalOrbitRef(__instance);

            if (trajectory == null || finalOrbit == null)
            {
                return true;
            }

            trajectory.Clear();
            double step = (solution.Tf - solution.T0) / 50.0;
            for (int i = 0; i <= 50; i++)
            {
                double t = solution.T0 + step * i;
                Vector3d rWorld = TiltFrameHelper.BodyEquatorialToWorld(solution.R(t), in eqFrame);
                trajectory.Add(rWorld + body.position);
            }

            GLUtils.DrawPath(body, trajectory, Color.red, MapView.MapIsEnabled);

            Vector3d rfWorld = TiltFrameHelper.BodyEquatorialToWorld(solution.R(solution.Tf), in eqFrame);
            Vector3d vfWorld = TiltFrameHelper.BodyEquatorialToWorld(solution.V(solution.Tf), in eqFrame);
            finalOrbit.UpdateFromStateVectors(rfWorld.xzy, vfWorld.xzy, body, solution.Tf);
            GLUtils.DrawOrbit(finalOrbit, Color.yellow);

            return false;
        }
    }
}
