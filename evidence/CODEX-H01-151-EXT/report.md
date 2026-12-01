# CODEX-H01-151-EXT verification report

## Scope

- Base: `8c053ab35a42084256a94043bf806e0ed0a7a2d9` (`codex/virtual-hand-cycle01-r15-joint-demo`).
- Worktree branch: `codex/codex-elena-skeleton-export-r15`.
- Reused accepted GLM exporter lineage: `fb180d566c2a28e0d9cb98948265a1c6a812aec0`.
- Integrated Astra independent H01 review: `1e9a92fef74e7b6c8cd570206edd5a3ca5ecd70b`.
- Integrated Astra R15 grasp-geometry development unchanged: `750b541385759f2f769e7371e4b81a11fa15eb27`.

## Export observations

- Both prefab assets exported independently: left GUID `714ae2fc76729e34b82899778196734d`, right GUID `eb7b1c39537c77148bc2751297aee97d`.
- Each complete hierarchy contains 84 Transform records; each renderer contains 69 paired `bones[i]` / raw `bindposes[i]` records.
- Both prefabs currently share profile GUID `4bb3abbb17fc02447b5fbfb277dc3ce0` and the same mesh subasset sequence. No mirror equivalence is inferred.
- All 26 public joint IDs on each side resolve through the frozen `HandJointRetargeter` table. The mapping CSV also preserves every explicit native-profile control binding, including multiple bones for one control.
- The independent current-transform reference check matches 2/138 bindposes at `1e-5`; 136 are typed `DIVERGED` and remain visible. This is not used to rewrite data: every original Unity `Mesh.bindposes[i]` value is retained and hashed. The result demonstrates why current instantiated transforms must not be substituted for imported bind poses.

## Tests

| Test set | Result | Evidence |
|---|---:|---|
| Elena complete exporter EditMode | 5/5 PASS, exit 0 | `targeted.xml`, `targeted.log` |
| Astra grasp geometry EditMode | 9/9 PASS | `astra-geometry.xml`, `astra-geometry.log` |
| Batch export | PASS, exit 0 | `export.log` |

The exporter tests cover both sides, complete path resolution, contiguous indices, exact raw bind-pose readback, repeated byte-identical output, mapping coverage, and source-asset SHA stability. No full Unity regression was run because this delivery explicitly requests targeted checks only.

The Astra test runner saved a passing 9/9 XML result, then remained alive during shutdown after a Unity Connect request timed out. Only that completed test process was terminated; no output or source asset was removed.

## Boundary audit

- No edits to `HandRigDriver`, `HandInputRouter`, the common 26-joint contract, prefab, mesh, bindpose, package manifest, ProjectSettings, or BCI-Game pointer.
- No third-party export dependency and no new runtime manager.
- Source prefab/profile/mesh SHA-256 values are recorded in `Elena_AssetManifest.json` and remained unchanged across `ExportAll`.
