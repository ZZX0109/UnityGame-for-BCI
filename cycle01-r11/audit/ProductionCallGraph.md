# Actual call paths before R11

Reviewed base d2f74a9 is a direct descendant of Game04 2e317d7. The FirstPersonHands prefab serializes VirtualHandHost.inputRouter as null; the host can only discover a same-object router when one exists. The prefab carries ControllerHandPair which polls XR controller grip in Update and onBeforeRender, updates FirstPersonWrist, then writes SetControls directly. HandInputRouter separately chooses IHandPoseProvider per side and calls UpdateControls. Nothing prevents both callers from taking the same driver.

XRHandsPoseProvider.Update already polls ITrackedJointSource via TrackedJointSourceSeam and feeds JointLayoutBridge and FillControls. The typed output is stored separately from the smoothed provider pose. Provider activation depends on an XR subsystem flag that never activates for the injected source. The XR Hands package path is a stub. HandTrackingFrame.TryGetLegacyJointTable can synthesize IDs from raw array position. The checked bridge takes explicit IDs, so that positional wrapper must not enter the routed path.

ElenaHand_L and ElenaHand_R are authored prefabs with a real HandRigDriver and a shared ElenaNativeRigProfile asset. HandRigDriver resolves native bone paths and applies its profile bindings. ElenaWristAligner is a separate full-body mounting path, and does not write the finger control vector for the isolated Elena hands.

## Verified R11 replay path

ITrackedJointSource -> XRHandsPoseProvider.Update -> TrackedJointSourceSeam -> strict declared ID validation -> per-hand StreamClock/SegmentController and TrackingStabilityFilter -> JointLayoutBridge -> HandJointRetargeter.FillControls -> HandInputRouter.Update -> exclusive HandRigDriver write -> authored native Elena Transform readback. The provider Update precedes the router. The source time provides within-segment identity; arrival time governs the lease. The unchanged controller prefab entry remains a separate mode.
