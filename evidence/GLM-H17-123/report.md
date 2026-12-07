# GLM-H17-123 — Pattern semantics correction (r1)

## Problem (spec)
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
   - hook_fist: MCP 0, PIP/DIP -> 1 (intrinsic-plus)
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
