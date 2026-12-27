<div align="center">

<h1>MechJebTiltEmCompat</h1>

<p>Harmony coordinate-frame bridge for Kerbal Space Program 1.12.5 that aligns MechJeb2 inclination burns, Launch-to-Plane, and PVG guidance with TiltEm planetary axial tilts.</p>

<p>
  <img src="https://img.shields.io/badge/KSP-1.12.5-0f172a?style=flat-square" alt="KSP 1.12.5">
  <img src="https://img.shields.io/badge/version-1.0.0-0284c7?style=flat-square" alt="Version 1.0.0">
  <img src="https://img.shields.io/badge/.NET-4.7.2-1e293b?style=flat-square" alt=".NET 4.7.2">
  <img src="https://img.shields.io/badge/MechJeb2-2.15%2B-334155?style=flat-square" alt="MechJeb2 2.15+">
  <img src="https://img.shields.io/badge/TiltEm-2.0%2B-334155?style=flat-square" alt="TiltEm 2.0+">
  <img src="https://img.shields.io/badge/license-MIT-15803d?style=flat-square" alt="License MIT">
</p>

<p>
  <a href="#overview">Overview</a> |
  <a href="#coordinate-pipeline">Coordinate pipeline</a> |
  <a href="#harmony-patches">Harmony patches</a> |
  <a href="#installation">Installation</a> |
  <a href="#building-from-source">Build</a>
</p>

</div>

## Overview

When TiltEm tilts a planet's spin axis, such as Real Solar System Earth tilted `23.446 deg` relative to the B1950 ecliptic, KSP's `Vessel.north`, `Vessel.east`, and surface rotation follow the tilted pole. Unpatched MechJeb2 still assumes a `(0, 0, 1)` spin axis inside `OrbitalManeuverCalculator`, `VesselState.celestialLongitude`, Launch-to-Plane calculations, and Primer Vector Guidance.

That frame mismatch causes severe ascent failures. When Ascent Guidance transitions to circularization at apoapsis inside `DriveCircularizationBurn`, MechJeb evaluates `DeltaVToChangeInclination` against the untilted pole and injects a plane-change burn of `3,000 m/s` to `6,000 m/s` into the circularization node. PVG pitch steering, Map View trajectory overlays, and Launch-to-Plane LAN targets drift by the body's axial tilt angle.

MechJebTiltEmCompat fixes all seven entry points at runtime through Harmony without altering MechJeb2 or TiltEm DLLs. It requires zero configuration, has no UI, and immediately bypasses all transforms on untilted bodies or when `TiltEm.Singleton` is absent.

| Property | Value |
|---|---|
| Target game | Kerbal Space Program 1.12.5 |
| Runtime framework | .NET Framework 4.7.2 |
| Hard dependencies | `000_Harmony`, `MechJeb2` 2.15 or newer, `TiltEm` 2.0 or newer |
| Configuration required | None. Activates automatically on tilted bodies |
| Runtime allocations | Zero-allocation value-type math, IL transpiler, and cached `FieldRef` delegates |

## Coordinate pipeline

```mermaid
flowchart LR
    A[Orbit state in Celestial ecliptic frame] --> B[eqFrame.WorldToLocal into Body Equatorial frame]
    B --> C[MechJebLib Simple / Astro / PVG math in tilted frame]
    C --> D[eqFrame.LocalToWorld back to Celestial frame]
    D --> E[Planetarium.Zup.WorldToLocal and .xzy into Unity World space]
```

`TiltFrameHelper` gates every patch behind `NeedsTiltTransform(body)`. It exits immediately unless `TiltEm.TryGetTilt` supplies a usable non-identity `tilt.Tilt` frame or `Planetarium.Zup.Z.z < 0.999999`. Three conversions handle all direction and state-vector math:

- **Orbit state to body equatorial.** Reads `orbit.GetOrbitalStateVectorsAtTrueAnomaly` in Celestial ecliptic coordinates and applies `eqFrame.WorldToLocal` to produce `V3` position and velocity vectors aligned with the tilted spin pole.
- **Body equatorial to Unity world.** Transforms `vEq` through `eqFrame.LocalToWorld`, converts into local Z-up coordinates via `Planetarium.Zup.WorldToLocal`, and swizzles `.xzy` into Unity World space.
- **Target local orbital elements.** Queries `TiltEm.ParentRelativeOrbit.TryGetLocalElements` to obtain target inclination and longitude of ascending node relative to the parent body's tilted equator.

## Harmony patches

All patches apply at `Instantly` under Harmony ID `rafif.MechJebTiltEmCompat`.

| Target method | Patch type | Problem fixed |
|---|---|---|
| `OrbitalManeuverCalculator.DeltaVToChangeInclination` | Prefix | Evaluates `MechJebLib.Maneuvers.Simple.DeltaVToChangeInclination` in the body equatorial frame and converts the burn vector back to Unity World space. Fixes Ascent Guidance and Maneuver Planner inclination burns. |
| `OrbitalManeuverCalculator.HeadingForLaunchInclination` | Prefix | Evaluates `Simple.HeadingForLaunchInclination` in the body equatorial frame so Classic Ascent launch azimuth matches the tilted equator. |
| `MechJebModuleAscentBaseAutopilot.DriveCircularizationBurn` | Prefix | Places a combined inclination-trim and circularization node at `NextApoapsisTime` with two safety guards, then runs `Core.Node.ExecuteOneNode` while leaving deployable-component handling active. |
| `VesselState.UpdateBasicInfo` | Postfix | Recomputes `celestialLongitude.Value` from `Atan2(posEq.y, posEq.x)` in the tilted equatorial frame. |
| `MechJebModuleAscentMenu.ShowAutoWarpGUIElements` | Transpiler | Replaces IL `ldfld Orbit.LAN` and `ldfld Orbit.inclination` instructions with calls that read TiltEm local elements via `ParentRelativeOrbit.TryGetLocalElements`. |
| `MechJebModulePVGGlueBall.SetTarget` | Prefix and Finalizer | Temporarily rotates `Core.StageStats` `VacR`, `VacV`, and `VacU` into the body equatorial frame, restores them in the Finalizer, and overrides `lan` and signed `inclination` with TiltEm local elements during `LaunchingToPlane` or `LaunchingToMatchLan`. |
| `MechJebModuleGuidanceController.UpdatePitchAndHeading` and `DrawTrajetory` | Postfix and Prefix | Re-projects PVG inertial steering from body equatorial into Unity World space outside `PVGStatus.TERMINAL_RCS`, and redraws the 51-point red Map View trajectory plus yellow terminal orbit in the tilted frame. |

### Circularization safety guards

Inside `DriveCircularizationBurn`, MechJebTiltEmCompat checks two guards before adding inclination trim to the apoapsis circularization burn:

- **Reachability guard.** Computes apoapsis latitude `apLatDeg` in body equatorial coordinates and skips inclination trim if `|apLatDeg| > min(|inc|, 180 - |inc|) + 0.5 deg`. That blocks impossible plane changes at unreachable latitudes.
- **Trim-gap guard.** Skips inclination trim if the gap between current equatorial inclination and target inclination exceeds `5.0 deg`. That stops runaway multi-kilometer-per-second burns on off-azimuth ascents.

When both guards pass, the patch tests both `+absInc` and `-absInc` and selects the smaller burn magnitude so ascending and descending launch branches stay intact. Circularization diagnostics log to `KSP.log`.

## Architecture

<details>
<summary>Source module map</summary>

| File | Responsibility |
|---|---|
| `src/MechJebTiltEmCompatHarmonyBootstrap.cs` | `[KSPAddon(Instantly, true)]` loader executing `harmony.PatchAll`. |
| `src/TiltFrameHelper.cs` | Static coordinate-frame conversions between Celestial, Body Equatorial, and Unity World frames, plus finite-value guards. |
| `src/Patches/OrbitalManeuverCalculatorPatches.cs` | Prefixes on `DeltaVToChangeInclination` and `HeadingForLaunchInclination`. |
| `src/Patches/AscentCircularizationPatch.cs` | Prefix on `DriveCircularizationBurn` with reachability and `5.0 deg` trim-gap guards. |
| `src/Patches/LaunchToPlanePatches.cs` | Postfix on `VesselState.UpdateBasicInfo` and IL transpiler on `MechJebModuleAscentMenu.ShowAutoWarpGUIElements`. |
| `src/Patches/PvgTiltPatches.cs` | Prefix and Finalizer on `MechJebModulePVGGlueBall.SetTarget`, Postfix on `UpdatePitchAndHeading`, and Prefix on `DrawTrajetory`. |

</details>

## Installation

1. Install [HarmonyKSP](https://github.com/KSPModdingLibs/HarmonyKSP), [MechJeb2](https://github.com/MuMech/MechJeb2) `2.15` or newer, and [TiltEm](https://github.com/R-T-B/TiltEm) `2.0` or newer.
2. Download the latest release archive from [GitHub Releases](https://github.com/rafonium/MechJebTiltEmCompat/releases).
3. Extract `MechJebTiltEmCompat` into `GameData/`.

```text
GameData/
└── MechJebTiltEmCompat/
    ├── Plugins/
    │   └── MechJebTiltEmCompat.dll
    └── MechJebTiltEmCompat.version
```

## Building from source

The `.csproj` targets `.NET Framework 4.7.2` and sets `ResolveAssemblyReferenceIgnoreTargetFrameworkAttributeVersionMismatch` to `true` because upstream MechJeb2 and TiltEm assemblies target `.NET 4.8`. Compile references include KSP 1.12.5 core assemblies, `0Harmony.dll`, `MechJeb2.dll`, `MechJebLib.dll`, `MechJebLibBindings.dll`, and `TiltEm.dll`.

From the `ksp-mod-dev` workspace root:

```powershell
.\ksp-dev.cmd build MechJebTiltEmCompat -Configuration Release
```

## License

Released under the [MIT License](LICENSE). Copyright 2026 rafonium.
