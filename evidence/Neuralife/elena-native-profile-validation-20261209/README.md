# Elena native rig profile validation

This change strengthens the `ElenaNativeRigProfile.IsValid` gate already called by `HandRigDriver.CacheNativeBones`. It keeps the existing 69-bone profile and single writer path, while rejecting malformed bone maps before the driver binds them.

## Runtime validation added

- Bone paths and names must be nonempty and unique; open/closed local rotations must be finite normalized quaternions.
- The 15 finger-chain segments, thumb base, and thumb/index pad endpoints consumed by the native driver must exist in the profile.
- Every binding must reference a mapped bone whose existing `HandRigDriver` name mapping agrees with that control; cross-finger and wrong-segment bindings are rejected.
- Bindings must use a control in `0..19`, have a finite influence in `[0, 2]`, and have no duplicate `(control, bonePath)` pair.
- Every control must have at least one bone binding. Centered bindings must match the existing fourth-channel layout (`3, 7, 11, 15, 19`).
- Open, fist, and pinch vectors must each contain 20 finite values in `[0, 1]`.
- If finger-sphere proxies are present, their indices, centers, radii, thumb-bone labels, and thumb-first ordering must satisfy the existing thumb-clearance consumer.
- `IsValid` now delegates to `TryValidate(out error)` so callers can inspect the specific structural failure.

## Existing Elena resource audit

The runtime resource `Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset` was checked offline against the new rules:

- 69 unique bone paths and names;
- 21 unique control-to-bone bindings covering all 20 controls;
- 138 finite, normalized open/closed quaternions;
- 20 finite values in range for each of open, fist, and pinch;
- 40 valid finger-sphere proxies.

Asset SHA-256: `b4613801530dffa5517289bd058e979f6b8ef5109b26bda4bb15ff3af9606ef9`.

Six focused Unity EditMode cases cover the real resource, unresolved bindings, cross-finger bindings, missing chain endpoints, thumb-clearance proxy semantics, missing control coverage, and non-finite samples. They were not run because the formal scheduler is `SAFE_STOP`; no Unity XML, build, scene, or runtime claim is available for this change. The asset map agrees with the production driver's channel and landmark requirements, but this does not prove live bone motion or channel independence.
