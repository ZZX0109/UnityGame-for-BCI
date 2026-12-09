# Shared runtime and arm-writer ownership audit

Audit timestamp: 2026-12-09. Scope is the arms and hands only. bodySpace and the torso proxy are fixed references; this audit does not add torso or whole-body motion.

The hashes below cover current worktree file bytes, including uncommitted prototype changes. They are not commit-tree hashes.

| Project | Worktree HEAD | Adapter SHA-256 | Shared UpperLimbRuntime SHA-256 | Shared collision-policy SHA-256 | Existing FullBodyPoseController SHA-256 |
| --- | --- | --- | --- | --- | --- |
| Game03 | 3066e1d52f2a983b8c293f1adbae4f990add3b85 | 8a275e65dd8fb6b809bee5213e2c16b9f3b62124e506705da00d52771491b0c2 | 0067809cef0e6ea878894dfbb0895ba39099df84d294f7b2d02817ee01ce9031 | 5423e46072dd56f5c34a45714e2f6a72e15d9986d6ed2d5a3dad87230fc73f8b | a248c8ef59f9aec3227aa9b5fbba0fa11fdfe21c320c56ba218c627515897537 |
| Game04 | 1369549cc5722f6937110519369be06ede48e3c8 | 8080a3f628262fb634094cf1d7ce28fefb6b6f3b1c4b73a68bdbc4c655fd645c | 0067809cef0e6ea878894dfbb0895ba39099df84d294f7b2d02817ee01ce9031 | 5423e46072dd56f5c34a45714e2f6a72e15d9986d6ed2d5a3dad87230fc73f8b | 9465de19af69d3e4eb53d1593e7c1f4bca4a898836be1a7f2a691bcf20d29725 |

Both adapters own one UpperLimbRuntime instance (Game03 line 93; Game04 line 88). They use it for bilateral motion planning, input-frame admission, wrist-target IK, per-side stream state, velocity/acceleration, stale-frame detection, and stream termination.

The adapters still submit arm targets to their own FullBodyPoseController bone writer (Game03 call at line 2011; Game04 at line 1623). The shared package contains no skeleton-writer component or transform mutator. The shared collision-policy helper only evaluates sampled geometric-proxy results; it does not move bodySpace, proxy landmarks, or rig transforms.

This is a source-ownership audit, not a runtime test. Actual-bone route, collision-recovery, and residual evidence is listed in the parent R11 report. Both prototype worktrees remain uncommitted; the Game03 Repair and Game04 production reference worktrees were not edited.
