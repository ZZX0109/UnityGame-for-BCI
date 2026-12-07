# Game04 shared-core input-frame verification

- Game04 worktree HEAD: `403fdd11c41265d043bbf1afcd4361f1162c77d9` (worktree was clean before the run).
- Game04 dependency: `com.neuralife.upper-limb-core` version `0.2.0`, pinned to `30e9cb9d0f24db24e46d0aa003f8519fa5564829`.
- Pinned package source tree: `0d275c3f714cf369c413ca7b2c6113cdfced71b0`, identical to the package tree in Game03 branch commit `8bbf093d0b884776551ab8851b462469a8d38688`.
- Game04 `BilateralUpperLimbController` routes joint frames, silence timeout, and stream end through the shared runtime APIs.
- Unity: `2022.3.62f3c1`.
- Command: EditMode, filter `UpperLimbRuntimeInputFrameTests`.
- Result: **7 passed, 0 failed, 0 skipped**. Covered independent bilateral watermarks, silence/recovery, epoch changes, consumer rejection, and non-finite frame handling.

This is a Unity software test against Game04's configured shared package. It does not represent headset optical-tracking or patient data, nor does it satisfy full anatomical or physical-device acceptance.
