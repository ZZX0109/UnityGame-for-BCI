# CODEX-H02-110 control interface and rework notes — 2026-12-09

## Existing single-writer route

The candidate continues through the existing runtime route:

Hand input provider → HandInputRouter → VirtualHandHost authorization → JointCommandComposer → HandRigDriver → Elena skeleton.

The H02 controller does not write skeleton transforms. H05 computes a 20-channel proposal; the Host/Router/Composer/Driver path remains the only production control writer. The new readback samples transforms after routing and is read-only.

## Mode contracts

- Joint mode: manual channel inputs are submitted through the authorized Host lane and composed by the existing Router and command composer.
- Synergy mode: a low-dimensional intent frame is checked against the configured basis and source/sequence state, decoded to the existing 20 control channels, and routed through the same Host lane.
- IK mode: one to five target records are accepted per hand. Targets are expressed in metres in the Elena driver-root bind frame. The controller converts targets through world space to the H05 provider's frozen root-local frame and submits only a validated 20-channel proposal to the Host.
- Wrist motion remains side-specific and outside the 20 finger channels. It continues to use the existing authorized bilateral wrist path.
- Optical tracking is not proven by the 26-landmark export or mapping table alone. An optical provider must publish through the existing input/authorization path; this static review does not claim live optical ingress.

## Coordinate and readback contract

The accepted FingertipIkPoseProvider.BuildFromProfile freezes the physical `_01`–`_03` joint origins in its resolved root frame; its source blob remains byte-identical to the accepted H05 source object. The H02 controller reads each actual terminal marker from ElenaSkinContactSampler, verifies its parent matches the H05 distal origin, and caches the marker-to-joint offset. For a target, it subtracts the bind-relative marker offset from the endpoint position, calls H05, then iterates the offset using the returned first-two-flex-channel proposal. Solver controls are translated relative to the frozen bind controls, with the mirrored driver's flex sign accounted for, then translated back before Host submission. Predicted endpoint position is H05's distal-origin result plus the rotated fixed marker offset. Solver coordinates are resolved-root local Unity units; public targets and readbacks use driver-root local metres. The controller requires matching finite orthogonal uniform root scales and rejects scale changes after bind.

The readback waits for the same inference source ID, epoch, sequence/revision, and routed revision. It also requires the composed 20 controls to match HandRigDriver.LastControls. It then samples the same terminal end-marker Transform supplied by the existing ElenaSkinContactSampler and records target, predicted, actual, and residual values separately.

The sampled point is the authored skeletal end marker, not a baked skin-surface point or contact patch. The endpoint adapter and routed readback remain unexercised until an authorized Unity run.

## Known solver limits

The H05 solver itself is unchanged. It solves two flex DOFs per targeted digit and passes all other channels through. It does not solve DIP flexion, spread/abduction, thumb opposition, or palm arch. The H02 adapter still returns proposals only and does not write Transforms.

## Appearance constraint

Use bare wrists and forearms with no sleeves. This H02 file scope makes no appearance-prefab or mesh changes. The refreshed bare-forearm candidate remains separate from the production baseline.

## Verification state

Static evidence only: H05 provider blob `65f3f0715a94aaf47d06a363617949378834829d` matches the accepted source object from `38bc5f3`. Code commit `09f4a3f2c90ebafb2fb8d3b0fd81885f80ac2189` is pushed to feature branch `codex/h02-110-control-modes-20261207`; no production merge was made. SAFE_STOP remains active: no Unity run, build, PlayMode tests, XML, or runtime motion sample was produced.
