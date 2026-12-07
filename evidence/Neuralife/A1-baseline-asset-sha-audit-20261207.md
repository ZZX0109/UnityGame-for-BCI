# Neuralife A1 — baseline, code and asset SHA audit

Audit date: 2026-12-07. This is a read-only source/identity audit. It does not claim runtime acceptance or human measurement.

## Fixed baselines

| Role | Required SHA | Current remote | Result |
| --- | --- | --- | --- |
| R20 production | `a0fb6473cadd44de2255b57c502783893540dea2` | `codex/virtual-hand-r20-demo-integration` = `a0fb6473cadd44de2255b57c502783893540dea2` | Exact match; production branch unchanged. |
| Game03 tracking reference | `50a69610f9e31c1f588e11db49360a1c883a38ef` | `codex/game03-integrated-repair` = `50a69610f9e31c1f588e11db49360a1c883a38ef` | Exact match. `StreetTrackedHands.cs` exists there; it is absent from R20. |
| BCI-Game management reference | `1cb689992dc5201bf4270dc0ecc9c94c66c58833` | `codex/virtual-hand` = `48850c28ff882834813a39d68083aded2d74f996` | Required SHA is an ancestor of the live remote. Management has advanced; the local management worktree is dirty and was not modified. |

## R20 Elena asset identities

SHA256 values below were computed from the exact R20 commit. GUIDs come from the corresponding Unity `.meta` files. Git blob IDs identify the exact files in the R20 tree.

| R20 path | GUID | SHA256 | Git blob |
| --- | --- | --- | --- |
| `Assets/VirtualHand/Models/ElenaFF/ElenaHand_R.glb` | `d408a0916afd87c4ab831e603864d54e` | `3eb51d0b612fb4b5f3b63c9e32ac145be191abcfd38ca7d3c5cf4fe0a7ee2d58` | `0847a240524bf97e11ae9ff532d6109817229413` |
| `Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab` | `714ae2fc76729e34b82899778196734d` | `5fc52c133b72ec7695ef59c9d4166f39d152a9cf84b0a6615eb94aaa172351e6` | `a0f47ee84465221cf2999b58e8b9767983a22f52` |
| `Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab` | `eb7b1c39537c77148bc2751297aee97d` | `7f68d05e21cc7328574f220de51426c69f6e9be1340da19d6758cceaf36f7dbb` | `f5d40d4e9fc2931cf0756fc57b5bf63a4ca6b0a7` |
| `Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset` | `4bb3abbb17fc02447b5fbfb277dc3ce0` | `b4613801530dffa5517289bd058e979f6b8ef5109b26bda4bb15ff3af9606ef9` | `049a45866c08af30d5ebc2960c0022fe26110007` |
| `Assets/VirtualHand/Exports/ElenaSkeleton/Elena_AssetManifest.json` | — | `a6f342aa81f7504fa86f780e1faa89d15c32fc0d304ed071f212fde8ad0066cc` | `ffea9e99c67f341e39b40a1dca70c26b10e15a5b` |
| `Assets/VirtualHand/Exports/ElenaSkeleton/Elena_Left_Skeleton.json` | — | `389b3ab44648d5131cd6f8834992a308d8775127ce5ec8a056f2e81ccff48e07` | `80c252445c3dd7d7aaee30088c075e6f8f2be7b1` |
| `Assets/VirtualHand/Exports/ElenaSkeleton/Elena_Right_Skeleton.json` | — | `e890efa3d6c0b9ed3ba7b3784fe5c07e9ade2fc3499164f9ae07dc7016c523e9` | `9b5baec0c34838c639362ce763262708605bc0f5` |
| `Assets/VirtualHand/Exports/ElenaSkeleton/Elena_Rig_Mapping.csv` | — | `c10d21ed42710d5a0d6e53264aa7ac034a26b82dbbc606bce6165dbffca4cbd5` | `4ce1e1e982a9d0f3a888fc194a80d8c35df68aa9` |
| `Assets/VirtualHand/Exports/ElenaSkeleton/Elena_SkinningBindings.json` | — | `88f6f556c58a1b1b2007a32fe51aa8a2474932b390cc24b5274b80e8448343e3` | `2019f152714a86fd18f6f6d1b7d1bae8fc9847d4` |

The left and right prefabs reference the same `ElenaHand_R.glb` GUID. Each skeleton export contains 84 transform records. The left root scale is `[-0.104390092, 0.104390092, 0.104390092]`; the right root scale is `[0.104390092, 0.104390092, 0.104390092]`. The skinning export records 69 renderer bones and 16,330 vertices per side. These counts have different denominators and must not be reported interchangeably.

`Elena_Rig_Mapping.csv` records 21 joint/channel associations per side and all 20 channel IDs (0–19); it includes shared and multi-axis mappings. This is an export/profile mapping, not proof that 20 channels are 20 independent anatomical DOFs. The A2 routed response evidence remains the source for observed software bone-response behavior.

The R20 asset manifest records `Elena_SkinningBindings.json` at SHA256 `88f6f556…`. The separate H01 reviewer source-lock record lists an independent-export value `5d91c97f…` for a file with the same name. Their input/export lineage has not been reconciled; do not use those hashes as interchangeable evidence.

## Code present in the exact R20 tree

Present: `HandRigDriver`, `VirtualHandHost`, `HandInputRouter`, `JointCommandComposer`, `HandJointRetargeter`, `SeatedArmSolver`, `HandSynergyDecoder`, `HandSynergyInputProvider`, `HandSynergyBasis`, `FingerContactStateMachine`, and `BimanualGraspCoordinator`.

Not present in R20: `FingertipIkPoseProvider`, `AnatomicalWristMotionMapper`, and `StreetTrackedHands` (the last is in the pinned Game03 tracking reference). They must be consumed from exact candidate sources through the existing authorized input path; none justifies a second bone writer.

## Accepted candidate source ledger

| Scope | Exact accepted SHA | Public source status | Integration note |
| --- | --- | --- | --- |
| H05-101 mapping gate | `4216d349e944c1494c13c92e75dc3933956a15e9` | Reachable through `origin/agent/glm-h05-104-target-lab` at `3bf4e7faf08e1a4e32e4f9ce825347ac9e80a713` | H05-104 remains `REVIEW_PENDING`; do not import the whole branch. H05-101/102/103 commits do not descend from R20, so restore exact task files only. |
| H05-102 IK proposal | `38bc5f3e06b62b4af554964ee7b26510db33c0be` | Same public H05-104 branch ancestry | The active H02 worktree’s `FingertipIkPoseProvider.cs` Git blob is exactly `65f3f0715a94aaf47d06a363617949378834829d`, matching this accepted source blob. |
| H05-103 retarget proposal | `63d1a6b31663b74a2c8958a624061f282d444c9d` | Same public H05-104 branch ancestry | Accepted scope is a rig-profile retarget proposal, not device tracking. |
| H06-110 bilateral wrist | `b454bd60ea0d13323f372c9654fc060ba555802b` | Reachable through `origin/agent/glm-h06-110-bilateral-wrist` at `a32dd4afdf7f5999c5ab4ad8cc5252ac1f86e3fe` | R20 is an ancestor of this candidate. |
| H06-111 anatomical mapper | `681bc06dfa2c37c940b2ae8c7591e00cfaf15ab9` | Reachable as an ancestor of public H06-122 branch `agent/glm-h06-122-anatomical-wrist-lab-20261206` at `388d041128765b27f35d47ac33fcbdbd5b3bd6be` | H02 task spec v4 explicitly excludes H06-111. Keep that task’s frozen scope intact; integrate through a separately scoped review. |
| H06-122 wrist lab | `388d041128765b27f35d47ac33fcbdbd5b3bd6be` | Published to the isolated branch above; remote verified at the same SHA | Accepted evidence is software PlayMode/Editor testing and virtual-rig readback, not a human wrist measurement. |
| H15-102 synergy provenance | `39163c72dc3299781920c00b2b3119908021b205` | Exact object exists locally; no advertised origin branch contains it | H02’s provider/frame files differ from accepted blobs as part of its integration work. Review preservation of source/basis/epoch/sequence/timestamp validation after SAFE_STOP; no Unity run was performed here. |

## A1 disposition and open items

The fixed R20 and Game03 refs are verified. R20 code inventory, Elena asset GUIDs and file SHA256 values are frozen above. Exact H05 and H06 accepted sources are identified; H06-122 and its H06-111 ancestor are now retrievable from GitHub without changing production R20.

A1 remains partial: H15-102 has no public ref; the H01 independent skinning-export hash needs lineage reconciliation; the left/right mirrored prefab setup needs an explicit anatomical mapping review; and candidate-source integration must be independently reviewed after the formal gate permits execution. The management baseline SHA remains an ancestor of the live management branch, whose worktree was left untouched.

Scheduler was `SAFE_STOP` during this audit. No Unity/EditMode/PlayMode/build command was run. No production asset, public Host/Router/Driver, H02 owner worktree, or management Blackboard file was modified.
