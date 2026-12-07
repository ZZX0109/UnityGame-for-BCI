# GLM-H17-123 — Pattern semantics correction (r2)

## r2 review closure (hour16 + spec-correction doc)

- **R-1 "HookFist comment calls MCP-extended/IP-flexed 'intrinsic-plus',
  which is the opposite position" → FIXED.** The comment now names the
  gesture the claw/hook position and explicitly states that
  intrinsic-plus is the OPPOSITE (MCPs flexed, IPs extended via the
  interossei/lumbricals) — the table-hand position, whose comment now
  names that correspondence. Comment-only change; targets were already
  correct in r1.
- **R-2 "spec-required saved-session PlayMode smoke not delivered" →
  ADDED.** New
  `Assets/VirtualHand/Tests/PlayMode/HandExercisePatternSessionSmokeTests.cs`:
  parameterized over all four gesture ids, it selects the pattern
  through the user-facing `SelectPatternById`, runs the accepted H17-121
  session lab (real Elena prefabs + HandJointLab + session controller),
  asserts Ring DIP=14 and Little DIP=18 are covered, every per-phase
  target is finite and bounded 0..1, and the session finishes cleanly.
  **PlayMode 4/4 PASS** (one per gesture id).
- Spec v2 (written by Codex) corrected the v1 anatomy error (Ring DIP=14,
  Little DIP=18, sparse 15-channel list) — the r1 code already followed
  the accepted `ControlLabels`; this round only adds the missing smoke
  and the terminology fix.

## Results (r2)

- EditMode `HandExercisePatternSemanticsTests`: **5/5 PASS**
  (`test-results-editmode.xml`).
- PlayMode `HandExercisePatternSessionSmokeTests`: **4/4 PASS**
  (`test-results-playmode.xml`).
- `channel-targets.json`: the per-gesture anatomical target matrix.
- No other task's evidence touched; no Host/Router edits.

## Problem (spec v1, semantics unchanged in v2)
AllFingers covered 0..13, omitting flexion channel 14; HookFist and FullFist
shared the identical closed target (all 1.0); TableHand was a bare scalar 0.5.
The named therapeutic movements were anatomically indistinguishable.

## Frozen channel semantics (from accepted HandJointLab.ControlLabels)
- Thumb MCP/PIP/DIP = 0,1,2; Opposition = 3 (never driven by flexion patterns)
- Index MCP/PIP/DIP = 4,5,6; Spread = 7
- Middle MCP/PIP/DIP = 8,9,10; Spread = 11
- Ring MCP/PIP/DIP = 12,13,14; Spread = 15
- Little MCP/PIP/DIP = 16,17,18; Spread = 19

## Fix (only HandExercisePattern.cs target definitions)
1. Finger groups re-aligned to the accepted labels: Index {4,5,6},
   Middle {8,9,10}, Ring {12,13,14}, Little {16,17,18};
   AllFingers = all 15 flexion channels (index 14 now covered).
2. Gesture targets derived by joint group:
   - flat_hand: all channels 0 (open pose everywhere)
   - hook_fist: MCP 0, PIP/DIP -> 1 (claw/hook; NOT intrinsic-plus)
   - full_fist: every channel -> 1
   - table_hand: MCP -> 0.5, PIP/DIP -> 0
   The four gestures now have pairwise-distinct closed signatures.
3. Pattern IDs, channel order, public session contract and serialization
   unchanged; no public Router/Host edits (forbidden scope respected).

## Tests (EditMode, Neuralife.VirtualHand.Tests.HandExercisePatternSemanticsTests)
- AllFourGestures_CoverFlexionChannel14_LittleDip
- HookFullTable_HaveDistinctClosedSignatures
- KnownAnswer_PhaseInterpolation_IsContinuousAndBounded
- FingerGroupChannels_MatchAcceptedLabLabels
- FlatHand_IsAllZero_StillCoversAllFifteen

Result: 5/5 PASS (test-results.xml). Note: spec Artifacts said
"channel 14 is covered" — channel 14 is Ring DIP per the frozen labels and
the earlier LittleFinger group {12,13,14} was the index-misalignment
root cause; all 15 flexion indices including 14 and 18 are now covered.

## Honest scope
Targets are configuration commands only; no patient success is inferred
from target animation (per spec acceptance).
