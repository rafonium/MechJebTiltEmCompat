using System;
using MechJebLib.Primitives;
using TiltEm;

namespace MechJebTiltEmCompat
{
    /// <summary>
    /// Converts orbital state vectors and maneuver vectors between KSP Unity World space,
    /// KSP Celestial (ecliptic) space, and TiltEm's per-body equatorial inertial frame.
    /// </summary>
    internal static class TiltFrameHelper
    {
        private const double Rad2Deg = 180.0 / Math.PI;

        public static bool IsTiltEmActive => global::TiltEm.TiltEm.Singleton != null;

        public static bool TryGetBodyTilt(CelestialBody body, out BodyTilt tilt)
        {
            tilt = TiltEmFrames.Untilted;
            if (!IsTiltEmActive || body == null)
            {
                return false;
            }

            if (!global::TiltEm.TiltEm.TryGetTilt(body.bodyName, out tilt))
            {
                return false;
            }

            if (tilt.IsIdentity || !TiltEmFrames.IsUsableRotation(in tilt.Tilt))
            {
                return false;
            }

            return true;
        }

        public static bool IsZupTilted()
        {
            if (!IsTiltEmActive || !TiltEmFrames.IsUsableRotation(in Planetarium.Zup))
            {
                return false;
            }

            return Planetarium.Zup.Z.z < 0.999999;
        }

        public static bool NeedsTiltTransform(CelestialBody body)
        {
            if (!IsTiltEmActive || body == null)
            {
                return false;
            }

            return TryGetBodyTilt(body, out _) || IsZupTilted();
        }

        public static Planetarium.CelestialFrame GetEquatorialFrame(CelestialBody body)
        {
            return TryGetBodyTilt(body, out var tilt) ? tilt.Tilt : TiltEmFrames.Identity;
        }

        public static bool TryGetBodyEquatorialStateVectorsAtUT(
            Orbit orbit,
            double ut,
            out V3 rEq,
            out V3 vEq,
            out Planetarium.CelestialFrame eqFrame)
        {
            rEq = V3.zero;
            vEq = V3.zero;
            eqFrame = TiltEmFrames.Identity;

            if (orbit == null || orbit.referenceBody == null || !IsFinite(ut))
            {
                return false;
            }

            double obt = orbit.getObtAtUT(ut);
            double tA = orbit.TrueAnomalyAtT(obt);
            if (!IsFinite(tA))
            {
                return false;
            }

            orbit.GetOrbitalStateVectorsAtTrueAnomaly(tA, ut, false, out Vector3d posC, out Vector3d velC);
            if (!IsFinite(posC) || !IsFinite(velC) || posC.sqrMagnitude < 1e-6)
            {
                return false;
            }

            eqFrame = GetEquatorialFrame(orbit.referenceBody);
            Vector3d posEq = eqFrame.WorldToLocal(posC);
            Vector3d velEq = eqFrame.WorldToLocal(velC);

            rEq = new V3(posEq.x, posEq.y, posEq.z);
            vEq = new V3(velEq.x, velEq.y, velEq.z);
            return true;
        }

        public static Vector3d BodyEquatorialToWorld(V3 vecEq, in Planetarium.CelestialFrame eqFrame)
        {
            var vEq = new Vector3d(vecEq.x, vecEq.y, vecEq.z);
            Vector3d vC = eqFrame.LocalToWorld(vEq);
            Planetarium.CelestialFrame zup = TiltEmFrames.OrIdentity(in Planetarium.Zup);
            Vector3d vW = zup.WorldToLocal(vC);
            return vW.xzy;
        }

        public static V3 WorldToBodyEquatorial(Vector3d vecWorld, in Planetarium.CelestialFrame eqFrame)
        {
            Planetarium.CelestialFrame zup = TiltEmFrames.OrIdentity(in Planetarium.Zup);
            Vector3d vC = zup.LocalToWorld(vecWorld.xzy);
            Vector3d vEq = eqFrame.WorldToLocal(vC);
            return new V3(vEq.x, vEq.y, vEq.z);
        }

        public static V3 CelestialToBodyEquatorial(V3 vecCelestial, in Planetarium.CelestialFrame eqFrame)
        {
            Vector3d vEq = eqFrame.WorldToLocal(new Vector3d(vecCelestial.x, vecCelestial.y, vecCelestial.z));
            return new V3(vEq.x, vEq.y, vEq.z);
        }

        public static double GetBodyEquatorialLongitudeDeg(Vector3d orbitalPositionWorld, CelestialBody body)
        {
            if (body == null || !IsFinite(orbitalPositionWorld))
            {
                return double.NaN;
            }

            Planetarium.CelestialFrame eqFrame = GetEquatorialFrame(body);
            V3 posEq = WorldToBodyEquatorial(orbitalPositionWorld, in eqFrame);
            if (posEq.x * posEq.x + posEq.y * posEq.y < 1e-12)
            {
                return double.NaN;
            }

            return Math.Atan2(posEq.y, posEq.x) * Rad2Deg;
        }

        public static bool TryGetTargetLocalElements(
            Orbit targetOrbit,
            CelestialBody expectedBody,
            out TiltEmFrames.OrbitElements local)
        {
            local = default;
            if (!IsTiltEmActive || targetOrbit == null)
            {
                return false;
            }

            if (expectedBody != null && targetOrbit.referenceBody != expectedBody)
            {
                return false;
            }

            return ParentRelativeOrbit.TryGetLocalElements(targetOrbit, out local);
        }

        public static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        public static bool IsFinite(Vector3d v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        public static bool IsFinite(V3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);
    }
}
