# ASTRA H01-151 recomputability review

Base: `agent/glm-h01-151` at `fb180d5`.

The v1 artifact could not reconstruct `SkinnedMeshRenderer.bones[i]` because a
bone row stored only the first writer's numeric index. Numeric indices are
renderer-local, and equal-matrix bindings from later renderers were discarded.
The v2 artifact retains every renderer/index association with renderer and mesh
identity, while preserving the first-writer per-bone fields for compatibility.

Additional corrections:

- asset dependency hashes and Unity version identify the imported state;
- local and world matrices use explicit row-major layout;
- parent-local translation is no longer mislabeled as metres under scaled FBX
  hierarchy nodes;
- every serialized quaternion is normalized and whole-sign canonicalized;
- renderer bindings are sorted by ordinal renderer path then bone index.

Actual Elena export: two hands, 83 hierarchy rows per hand, 69 renderer
bindings per hand, zero negative canonical quaternion `w` values. Targeted
Unity 2022.3.62f3c1 EditMode tests: **6/6 passed**.

This remains read-only asset evidence. No Elena prefab, mesh, material, or
runtime rig was modified.
