# B1 current Game03 / Game04 AssetDatabase comparison

- Audit date: 2026-12-07
- Unity: `2022.3.62f3c1` in both projects
- Game03: `codex/upper-limb-game03-r75-posture-matrix@81f7747e03cb898bff902b61f0980fb918fc655a`
- Game04: `codex/virtual-hand@2e317d75709a1d87b862deb0d220ba71c7ee82de`

## Method

The same EditMode audit loads each saved body and first-person hands prefab through `AssetDatabase` and `PrefabUtility`. It records prefab and source-model GUIDs, serialized `FullBodyPoseController` references, source local file IDs, arm/hand transform paths and local transforms, and hand-routing components. The second project compares its snapshot directly to the Game03 snapshot.

The Game04 checkout was clean before the run. The test source was copied in temporarily, then the source and generated `.meta` were removed; the Game04 Git worktree is clean after the audit.

## Asset and transform identity

| Asset | Game03 | Game04 | Result |
|---|---|---|---|
| Full-body prefab GUID | `a48935113e7af7840b0d62fac438835e` | same | Same asset identity; serialized prefab bytes differ |
| Full-body prefab SHA-256 | `C891D5049174726D9404972FAEC8E3F7FA11DE485AC72BE5C3C196ACF51507DC` | `967EDFB563F9FC43F89627F55C4918A522CE74C7A1BC2D3251C20742B8A97121` | Different serialized prefabs |
| Full-body FBX GUID | `bc0657080d058d74da38d7d00f7cb258` | same | Same source model |
| Full-body FBX SHA-256 | `96F985BC1E4597F4437802A3629A4FEEA9511B2035A23AD29E4576743BAB870A` | same | Byte-identical source model |
| `FirstPersonHands.prefab` GUID | `aa867d323980c1349a248d1d48339d3f` | same | Same asset identity |
| `FirstPersonHands.prefab` SHA-256 | `52A339AD6D84186FDE728AB7D48C05848110716C4375BA7A10E444C9AE3A9905` | same | Byte-identical prefab |
| Elena left/right hand prefabs and right-hand GLB | same GUIDs and bytes | same | Byte-identical |

All six serialized arm-bone fields resolve to the same transform path, FBX GUID and local file ID in both projects:

| Controller field | Resolved transform | FBX local file ID |
|---|---|---:|
| `leftUpperArm` | `.../clavicle_l/upperarm_l` | `-6023623456029830540` |
| `rightUpperArm` | `.../clavicle_r/upperarm_r` | `-4916472043040649742` |
| `leftElbow` | `.../upperarm_l/lowerarm_l` | `-3328561438448871966` |
| `rightElbow` | `.../upperarm_r/lowerarm_r` | `3735608337974405338` |
| `leftWrist` | `.../lowerarm_l/hand_l` | `2899180610538216946` |
| `rightWrist` | `.../lowerarm_r/hand_r` | `8376815747328546842` |

The controller's wrist fields bind to the avatar's `hand_l` and `hand_r` bones; the saved body model has no separate wrist transform. The shared body skeleton has 38 arm/hand transforms from the FBX. All 38 paths, source IDs and local transforms matched exactly across projects. The wider selected body hierarchy matched all 206 transform paths; the first-person hand rig matched all 173 paths and source IDs. Transform-space checks stayed within `0.000001` project units for position, `0.05°` for rotation, and `0.00001` for scale. The largest observed rotation difference (`0.0373°`) is on a nested hand-prefab `Light` transform, not a body skeleton bone.

The saved body hierarchy includes `clavicle_l/r` directly above `upperarm_l/r`. Both prefabs have one `FullBodyPoseController`. Game03's optional serialized clavicle fields are null and are discovered from the direct parent at runtime; Game04's older controller does not expose those clavicle channels. This audit proves bone identity, not identical controller behavior.

## Hand route and remaining difference

Both `FirstPersonHands` prefabs have one `VirtualHandHost`, one `HandInputRouter`, two `FirstPersonWrist` anchors and two `HandRigDriver` components at matching paths. There is one serialized hand-control route in each prefab.

The tracking adapters are not equivalent. Game03's `StreetCrossingFullBodyBinding` adds and binds `StreetTrackedHands` at runtime for the PICO/OpenXR path. In Game04, `XRHandsPoseProvider` is an inert stub: `HAS_XR_HANDS` is commented out, the project manifest has no `com.unity.xr.hands` dependency, and the provider is not serialized on the audited hand prefab or `Demo` scene. Therefore this audit does not establish a shared 26-joint optical-hand route across Game03 and Game04.

## Verification and artifacts

- Game03 EditMode audit: **1/1 passed** — `game03-editmode.xml`.
- Game04 EditMode audit and cross-project assertions: **1/1 passed** — `game04-editmode.xml`.
- Machine-readable snapshots: `game03-assetdatabase.json`, `game04-assetdatabase.json`.
- Exact input/output SHA-256 values: `SHA256SUMS.txt`.
- Runtime body-bone response remains evidenced separately by `../../R85/report.md` and `../../R85/visuals/bilateral-cross-midline.png`; those are Game03 software PlayMode results, not a Game04 PlayMode claim.

This closes the static AssetDatabase path/GUID comparison for these two saved prefab snapshots. The combined Game03 synthetic OpenXR callback → bilateral controller → existing hand router path was also revalidated in [R86](../scene-runtime/R86/). B1 remains open for Game04 runtime scene wiring, adapter parity, and first-person player-camera visibility. B2 remains open for independently sourced anatomical landmark or motion data; synthetic fixtures cannot validate anatomy or clinical motion.
