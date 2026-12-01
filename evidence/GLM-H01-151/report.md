# GLM-H01-151 — Elena hands bind-pose inventory export

Task: `GLM-H01-151` (H01, P2-ISOLATED-CAPABILITY, P1) · Owner: glm · Route: `new-provider/glm-5.3-flash`, reasoning effort max, ZCode CLI session (recorded on the blackboard task entry at submission).

## What was built

- **`Assets/VirtualHand/Scripts/Editor/ElenaBindPoseInventoryExporter.cs`** — read-only export of the two real Elena hand prefabs into `evidence/GLM-H01-151/bind-pose-inventory.json` (schema `bind-pose-inventory/v1`):
  - Resolves each prefab through `AssetDatabase` (GUIDs recorded per hand: left `714ae2fc76729e34b82899778196734d`, right `eb7b1c39537c77148bc2751297aee97d`), instantiates a temporary copy for reading, and destroys it afterwards — **no asset is modified**.
  - Walks the actual `Transform` hierarchy and captures `local_position_m`, `local_rotation_xyzw`, `local_scale` per bone, keyed by root-relative path, `parent_path` null for direct children of the side root, records sorted ordinally by path.
  - Matches each `SkinnedMeshRenderer.bones[i]` with `sharedMesh.bindposes[i]` **by actual transform reference** (the per-renderer binding Astra recommended is preserved: matrices are only ever folded to a per-bone value from the renderer that owns the index, and a second renderer disagreeing on the same bone emits a typed `CONFLICT` diagnostic naming both renderers — never a silent overwrite). Bind matrices are exported as explicit `bind_pose_row_major` 16-float arrays plus the source `bind_pose_renderer_index`. A Transform without a renderer reference keeps `bind_pose_row_major: null` (allowed only for that case).
  - Writes dependency-free deterministic JSON (invariant-culture round-trip floats, fixed key order). Zero new packages; the exporter deliberately avoids Newtonsoft (not in the project manifest and package installs are out of scope).
- **`Assets/VirtualHand/Scripts/Editor/Tests/ElenaBindPoseInventoryExporterTests.cs`** — 5 targeted EditMode tests (real-prefab accounting + GUID distinctness + path sorting, 100% traceability to renderer indices, repeated-export SHA-256 identity, missing-bone fixture, altered-bind + renderer-conflict fixture). Placed in the existing `Neuralife.VirtualHand.Editor.Tests` asmdef so `Neuralife.VirtualHand.Editor` is referenced without modifying any existing file.
- **`evidence/GLM-H01-151/bind-pose-inventory.json`** — the exported inventory: 83 bones per hand, 69 with resolvable bind matrices each (144/166 total; the remainder are control/null transforms without renderer references, exactly as the contract permits).
- **`evidence/GLM-H01-151-results.json`** — machine-readable results from the actual NUnit XML (counts, per-case outcomes, inventory JSON SHA-256).

## Commands and results

- Export: `Unity.exe -batchmode -nographics -projectPath <worktree> -executeMethod Neuralife.VirtualHand.Editor.ElenaBindPoseInventoryExporter.ExportInventory` (log: `Logs/glm-h01-151-export.log`; the run's non-zero exit code is a Unity-batchmode Curl-callback abort after the export wrote successfully — the JSON, its SHA-256 and the test run below confirm the artifact).
- Tests: `Unity.exe -batchmode -projectPath <worktree> -runTests -testPlatform EditMode -testFilter Neuralife.VirtualHand.Tests.ElenaBindPoseInventoryExporterTests` → **5/5 passed, exit 0** (`Logs/glm-h01-151-editmode-results.xml`).

## Metrics (spec acceptance)

- Both real hand prefab assets accounted for (one inventory hand each, distinct GUIDs) and **100% of resolvable bind poses traced to renderer indices** (asserted against the live renderer bone arrays, index-for-index).
- No asset modification (prefabs only read; temp instance destroyed) and deterministic output (two repeated exports byte-identical, SHA-256 asserted).

## Edge cases covered

Missing prefab (typed exception), null sharedMesh / null bone entries (typed diagnostics, skipped), bones/bindposes count mismatch (diagnostic), duplicate shared-bone matrices across renderers (typed CONFLICT with both renderer names), singular/identity matrices round-trip exactly (16-element row-major assertion), duplicate hierarchy paths prevented by path-keyed maps and ordinal sort.

## Limitations / honest notes

- This is asset evidence only (`source: asset-derived`), separate from sensor data and live anatomy; no physical, clinical or live-device claim is made.
- `bind_pose_renderer_index` is the first writer when several renderers agree on a bone's matrix; disagreements are never folded silently — they surface as CONFLICT diagnostics (none for the current assets).
- The exporter depends on the imported GLB's `SkinnedMeshRenderer` arrays as imported by the existing pipeline; re-imports that change Unity's versioning would be reflected, and the JSON hash makes any drift auditable.
- Grouped full EditMode regression deferred to the integration checkpoint per spec; this task adds isolated new files only.
- ASTRA-DEV-GLM-H01-151-V1 was reviewed and adopted (read-only prefab contents, per-renderer binding with conflict reporting, explicit row-major, dependency-vs-raw hash discipline: the results file records the raw SHA-256 of the artifact).

## Astra review increment

Schema `bind-pose-inventory/v2` retains all 138 live renderer bindings rather
than folding them into 138 ambiguous indices without renderer identity. Each
binding now records renderer path, mesh asset path/GUID/name, bone index/path,
and row-major bind pose. Each hand records Unity's asset dependency hash and
Unity version. Bone rows add local/world row-major matrices; local translation
is correctly labeled `local_position_parent_units` because scaled FBX parents
make it invalid to call every local coordinate metres. Quaternions are
normalized and canonicalized by whole-quaternion sign selection (`w >= 0`),
never by per-component sign matching.

Unity targeted EditMode: 6/6 passed. Regenerated inventory SHA-256:
`5c5a30f6b01349614a9ce2c77a1e06da6c9ec45b40d280034dc834c2c4cab9e9`.
