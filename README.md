# MechJebTiltEmCompat

MechJebTiltEmCompat is a Harmony compatibility plugin for Kerbal Space Program 1.12.5 that aligns MechJeb2 (2.15 or newer) guidance, inclination burns, and PVG trajectories with TiltEm (2.0 or newer) planetary axial tilts without modifying either mod's DLLs.

## Problem fixed

When TiltEm tilts a planet's spin axis (for example, Real Solar System Earth tilted 23.446 degrees relative to the B1950 ecliptic), KSP's `Vessel.north`, `Vessel.east`, and surface rotation follow the tilted axis. Unpatched MechJeb2 still assumes a `(0, 0, 1)` spin pole inside `OrbitalManeuverCalculator`, Launch-to-Plane calculations, and PVG. When Ascent Guidance transitions to circularization at apoapsis (`DriveCircularizationBurn`), MechJeb evaluates `DeltaVToChangeInclination` in the untilted frame and inserts a plane-change burn of 3,000 to 6,000+ m/s into the circularization node.

## Patched methods

1. `OrbitalManeuverCalculator.DeltaVToChangeInclination` evaluates inclination changes in the reference body's tilted equatorial frame (`TiltEm.TiltEm.TryGetTilt` and `BodyTilt.Tilt`), then converts the resulting delta-v back through Celestial, `Planetarium.Zup`, and Unity World coordinates. This fixes both Ascent Guidance circularization and Maneuver Planner's Change Inclination node.
2. `OrbitalManeuverCalculator.HeadingForLaunchInclination` computes launch azimuth in the tilted equatorial frame so Classic Ascent tracks the true equator and latitude during ascent.
3. `MechJebModuleAscentBaseAutopilot.DriveCircularizationBurn` selects the cheaper of positive or negative `DesiredInclination` to preserve the ascending or descending launch branch, and falls back to an in-plane circularization burn if the target inclination is unreachable at apoapsis latitude or differs by more than 5 degrees from the launched orbit.
4. `VesselState.UpdateBasicInfo` and `MechJebModuleAscentMenu.ShowAutoWarpGUIElements` compute `celestialLongitude` and read target `LAN` and `inclination` in TiltEm's local body-equatorial frame so Launch into Plane of Target and Launch to LAN align with tilted planets.
5. `MechJebModulePVGGlueBall.SetTarget` and `MechJebModuleGuidanceController` transform PVG initial states, target plane elements, inertial steering vectors, and Map View trajectory previews into and out of the body's tilted equatorial frame.

## Requirements and installation

Required:

- Kerbal Space Program 1.12.5
- HarmonyKSP (`000_Harmony`)
- MechJeb2 (2.15 or newer)
- TiltEm (2.0 or newer)

Installation:

1. Download `MechJebTiltEmCompat.zip` from [GitHub Releases](https://github.com/rafonium/MechJebTiltEmCompat/releases).
2. Extract `GameData/MechJebTiltEmCompat/` into `<KSP>/GameData/`.

## Building from source

Compile `src/MechJebTiltEmCompat.csproj` targeting `.NET Framework 4.7.2` against KSP 1.12.5 managed assemblies, `0Harmony.dll`, `MechJeb2.dll`, and `TiltEm.dll` with `<Private>false</Private>` on all references.

## License

MIT License. See [LICENSE](LICENSE).
