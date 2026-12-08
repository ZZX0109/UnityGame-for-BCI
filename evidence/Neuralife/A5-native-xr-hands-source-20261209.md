# A5 native XR Hands source adapter

Date: 2026-12-09
Status: candidate code integration; Unity compilation and device behavior unverified

## Refreshed baselines

- Candidate branch: `codex/neuralife-explicit-actual-state-20261208`, starting SHA `595c4ab4c034e62abbbd8b49d467ae5b6d1ce018`.
- Production R20 remote HEAD: `a0fb6473cadd44de2255b57c502783893540dea2`.
- A2 remote HEAD: `48cbfc1a76da440c8b58ec41e2a9e7c8106bf73c`.
- A4 remote HEAD: `d9aeb1c3e70a1eb04ed5c0e7e5d5be8570eb4daa`.
- A6 remote HEAD: `39d722e28f55e9ae4a1c9340ba16af35fc952a7b`.
- Game03 tracking reference: `50a69610f9e31c1f588e11db49360a1c883a38ef`.

## Changes

- Added direct `com.unity.xr.hands` dependency 1.2.1 and the `Unity.XR.Hands` assembly references. Unity documents XR Hands 1.2.1 for Editor 2022.3; the project is on 2022.3.62f3c1.
- Added `XRHandsTrackedJointSource`. It subscribes to `XRHandSubsystem.updatedHands`, consumes Dynamic updates, copies the official Wrist=1 through LittleTip=26 IDs into reusable per-hand arrays, preserves per-side timestamp/sequence/epoch, and emits invalid samples when an updated hand reports lost tracking.
- The timestamp is `Time.realtimeSinceStartupAsDouble` at callback receipt. XR Hands 1.2.1 does not expose a sensor timestamp through this callback; traces must treat this as Unity receipt time, not sensor time.
- Added an optional per-side timestamp interface to the existing tracked-joint source seam. The existing provider now assigns the correct side's timestamp when two hands update independently.
- Added `VirtualHandHost.AttachXRHandsTracking()` and identity-checked detach. These use the existing provider/router/host path and do not add a second provider, router, driver, or bone writer.
- Preserved the bare-wrist/bare-forearm setup. The first-person prefab's legacy woven cuffs are inactive, the runtime lab uses the Elena skin forearm visual, and the full-body prefab has an empty sleeve-renderer list.

## Focused checks

Added (not executed) tests:

- `Provider_UsesIndependentPerSideSourceTimestamps`
- `Host_AttachesNativeSourceToExistingProviderAndDetachesByIdentity`

Executed non-Unity checks: `git diff --check` passed; edited JSON files parsed successfully. No Unity test XML was produced.

The formal scheduler remains `SAFE_STOP`; no Unity editor, test run, formal experiment, or device session was started.

## Runtime setup still required

The native adapter is not proof of optical tracking on a device. `Assets/XR/XRGeneralSettingsPerBuildTarget.asset` currently has empty `Keys` and `Values`, so no OpenXR loader is assigned to a build target. The existing Standalone feature list contains a disabled Microsoft Hand Interaction entry (`XR_MSFT_hand_interaction`); it does not enable the XR Hands `Hand Tracking Subsystem` feature (`XR_EXT_hand_tracking`). Do not treat the attached source as running until an OpenXR loader and the correct native hand-tracking feature are configured and the subsystem reports `IsRunning`.

Official API references:

- [XR Hands package for Unity 2022.3](https://docs.unity3d.com/cn/2022.3/Manual/com.unity.xr.hands.html)
- [XR Hands data access and update timing](https://docs.unity3d.com/Packages/com.unity.xr.hands@1.2/manual/hand-data/xr-hand-access-data.html)
- [XR Hands joint ID mapping](https://docs.unity3d.com/Packages/com.unity.xr.hands@1.2/api/UnityEngine.XR.Hands.XRHandJointID.html)
