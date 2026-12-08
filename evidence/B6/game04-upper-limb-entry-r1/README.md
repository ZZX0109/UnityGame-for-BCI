# Game04 B6: Full-Body Upper-Limb Lab Entry

## Source under test

- Consumer branch: `codex/upper-limb-game04-shared-core-r1-20261208`.
- Source commit: `c656f845104b899dc16b0f18a5aeac27fd303259`.
- Base commit: `3c017a62349e8aaf7aa46dedb9d93f3c29a9dd25`.
- Unity: `2022.3.62f3c1`.
- Saved rig: `Assets/VirtualHand/Prefabs/FirstPersonFullBody.prefab` (GUID `a48935113e7af7840b0d62fac438835e`).
- Runtime scene: `Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity`.

## Change

The Demo Hub now starts in an idle selection state and exposes a full-body upper-limb lab button. It opens the saved lab as a single scene, so the hub's hand chain is unloaded before the lab's Host and Router are used. The lab panel has a return button in both expanded and collapsed states. The lab scene is included in Build Settings.

The hub no longer resets the physical-grasp replay chain just to display its initial screen. Existing demo modes still require an explicit selection. Physical profile validation now reports the collider, attached body, and object ID when a body/collider binding is invalid.

## Verification

Unity PlayMode and EditMode results on the source commit above:

- `HubCanEnterAndReturnFromUpperLimbLabWithOneInputChain`: 1 passed, 0 failed. Checked the single-scene transition, one `FullBodyPoseController`, one `VirtualHandHost`, one `HandInputRouter`, and return to the hub's one-chain additive setup.
- `ActualScenePublishesV4FkTraceForBilateralIndependentMotion`: 1 passed, 0 failed. The saved full-body rig accepted independent bilateral commands and published v4 frames.
- `Neuralife.VirtualHand.Tests.UpperLimbCoreTests` EditMode: 42 passed, 0 failed.

The saved-rig motion trace contains 3,934 motion frames spanning both sides. Maximum FK-reference position residual is 0 m and orientation residual is 0 degrees in this run. These are software-internal consistency values from a simulated input path, not headset, BCI, patient, or clinical measurements.

The route and motion test XML, compressed trace, and SHA-256 list are in this folder. Existing Game04 runtime views for the same saved rig are linked below:

![Game04 saved-rig right-arm midline view](../../B7/shared-core-r2/visuals/game04-right-cross-midline.png)

![Game04 saved-rig left-arm midline view](../../B7/shared-core-r2/visuals/game04-left-cross-midline.png)

## Scope limits

This closes a Game04 entry/navigation gap for the existing saved-rig lab. It does not complete the anatomical upper-limb runtime, validate physical XR/BCI tracking, or establish patient effects. The B2–B8 long-term work remains active.

The normal physical-grasp replay path was not part of these tests. An earlier startup attempt that automatically entered a hand mode surfaced a pre-existing invalid collider binding on object 101 (`Visual_Sphere`); this change avoids resetting that chain during initial screen display, but does not repair that replay configuration.
