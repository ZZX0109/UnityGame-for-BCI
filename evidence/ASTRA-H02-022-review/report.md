# ASTRA H02-022 review patch

Base: `agent/glm-h02-022` at `31d8770` (clean GLM worktree).

This increment fixes two bounded defects without changing the frozen 20-channel
mapping or adding another composer:

1. `ProjectLimits` is public but previously skipped the positive-finite `dt`
   gate used by `Compose`, and accepted non-finite target elements. A NaN in a
   late channel could partially advance earlier channels before poisoning the
   remaining state. The method now validates the complete input frame before
   mutating any channel and shares one time-validation function with `Compose`.
2. Duplicate identity discovery correctly used `(authority,name)`, but removal
   retained only `name`. Therefore two duplicated authority-5 layers named
   `shared-name` also removed a legal authority-10 layer with that name. Both
   discovery and removal now use the complete tuple key.

Targeted Unity 2022.3.62f3c1 EditMode result: **23/23 passed**, zero failures.
The new public-input test proves rejected calls leave the next legal projection
bit-identical to a fresh composer. The duplicate-key test proves only the two
truly ambiguous layers are refused and the distinct-authority layer still wins.

This is software-only deterministic control validation. It is not human,
device, biomechanical, or clinical evidence.
