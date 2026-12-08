# B5: OpenXR XR Hands source integration

## Scope

This increment adds Unity XR Hands 1.4.0 as an OpenXR-backed, per-frame source for the existing tracked-joint seam. The provider reads the official 26-joint hand set during the Dynamic update, retains joint IDs and validity, rejects non-finite poses, timestamps each frame, and advances a side-specific tracking epoch after loss. The existing `VirtualHandHost` / `HandInputRouter` route remains the hand-control path, and `FullBodyPoseController` remains the sole upper-limb skeleton writer. The saved lab maps XR tracking space through `LabTrackingOrigin`.

OpenXR `XR_EXT_hand_tracking` is enabled for the current Standalone target. Android/PICO settings are not configured on this branch. This provider supplies wrist and hand data; it does not turn XR Hands into measured shoulder or elbow tracking, and this increment does not yet route the tracked wrist into live arm IK.

## Validation evidence

| Evidence | Result |
|---|---|
| `scene-build-r3.log` | Saved lab scene built successfully; builder reported one skeleton writer and the existing hand route. |
| `tracked-joint-source-editmode.xml` | 14/14 passed. |
| `upper-limb-core-editmode.xml` | 42/42 passed. |
| `bilateral-bone-motion-playmode.xml` | 1/1 passed; Elena's left and right forearm bones responded to signed pronation/supination control. |
| `xr-hands-route-playmode.xml` | 1/1 passed; verifies the saved scene's provider/router/host/controller structure. |
| `bilateral-fullbody-playmode.xml` | 1 failed: `ActualScenePublishesV4FkTraceForBilateralIndependentMotion` reported that the left arm did not settle. The same test and message reproduce on the untouched baseline (`baseline-motion-playmode.xml`): output and target were both 8 degrees, while the frame reported `collision=Contact`. This is recorded as a baseline failure, not a B5 regression. |

The XR route PlayMode log reports `XRHandSubsystem.running=False` in the headless test run. No physical 26-joint device frame was received, and no runtime screenshot was captured; hardware tracking remains to be validated on a headset.