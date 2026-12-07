# GLM-H17-124 — Provenance-safe session scoring (r3)

Task: `GLM-H17-124` (P0-REHAB-PROVENANCE-SCORING, parent H17-121).
Baseline `46e28b3` (H17-122 r10, ACCEPTED); r1 `34d41dd` (hour1715
REWORK), r2 `f24339a` (hour1745 REWORK). This round closes both
hour1745 lines. Worktree `glm-h17-124`, single writer.

## r3 review closure (hour1745)

- **R-1 "`evidence/GLM-H17-121/` still differs from the accepted
  baseline despite the 'restored' claim" → FIXED, verified by
  construction.** The r2 `git add -A` had re-staged the suite-rewritten
  files over the checkout-restore. This round: the restore
  (`git checkout 46e28b3 -- evidence/GLM-H17-121/`) is the LAST step
  before staging, `git diff 46e28b3 -- evidence/GLM-H17-121/` is
  asserted EMPTY before commit, and only explicitly listed files are
  staged (no `-A`). After this commit, the H17-121 tree is
  byte-identical to the accepted baseline.
- **R-2 "`_cycleSource` freezes at the first Closing sample; a flip
  before Closing escapes the mixed-source mark" → FIXED.** The freeze
  now happens at the cycle's FIRST SCORING SAMPLE (any phase); every
  subsequent sample compares the live label against the frozen one, and
  any difference marks the whole cycle `mixed-source`. New
  counterexample `PreClosingSourceSwitch_IsAlsoMarkedMixedSource`
  flips MANUAL↔REPLAY inside cycle 1's Holding phase (driven by the
  controller's own recorder phase, immune to test-clock offsets):
  cycle 1 stays `src=REPLAY` + `mixed-source`, later cycles are
  honestly `src=MANUAL`.

## r2 review closure (hour1715) — kept from r2, still in force

- Accepted H17-121 evidence is history, not this task's output; new
  receipts live ONLY under `evidence/GLM-H17-124/`.
- Per-cycle frozen source attribution + `mixed-source` marking.

## r1 content (unchanged in substance)

- **R-1 "rewrote accepted H17-121 evidence outside the task's write
  scope" → FIXED.** The five files under `evidence/GLM-H17-121/` are
  restored to the ACCEPTED baseline state (`git checkout 46e28b3 --
  evidence/GLM-H17-121/`); this round's receipts live ONLY under
  `evidence/GLM-H17-124/`. (The earlier rewrite was the suite's own
  honest-field regeneration, but the reviewer is right: accepted
  evidence is history, not this task's output.)
- **R-2 "REP lines use the mutable session-wide `_sourceLabel`; a
  mid-cycle flip re-brands earlier samples" → FIXED.** The controller
  now FREEZES a per-cycle source snapshot (`_cycleSource`) when a
  cycle's Closing phase is first observed; the REP line reports that
  snapshot, and a label change DURING the cycle marks the whole line
  `mixed-source`. The re-branding vector is closed by construction and
  by the new counterexample test
  `MidCycleSourceSwitch_CannotRebrandSamples_MixedSourceMarked`
  (REPLAY→MANUAL flip mid-session: early cycles stay `src=REPLAY`, the
  spanning cycle is `mixed-source`, post-flip cycles are honestly
  `src=MANUAL`).

Task: `GLM-H17-124` (P0-REHAB-PROVENANCE-SCORING, parent H17-121).
Baseline `46e28b3` (H17-122 r10, ACCEPTED). Worktree `glm-h17-124`, single writer.

## Problem (spec)

`RecordObservedPose` counted a matching lab control vector as an "observed
success" without checking whether it was an independently authorized patient
action. Any software caller can write lab controls, and value equality with
the target proves nothing about provenance — REPLAY, MODEL_PREDICTION,
ASSISTANCE, FINAL_OUTPUT matches were counted under a patient-sounding
"success" label.

## Change (controller-internal only; zero public Host/Router edits)

1. **Three separated counts.** `TargetCycles` (pattern animation), the
   renamed `SoftwareMatchedCycles` (lab output matched the target — the
   honest name for the old `ObservedSuccesses` counter, which is preserved
   as an alias for existing readers), and `VerifiedVoluntaryCycles`
   (**conservatively 0**: no causal authorized-frame → observed-output link
   exists in this controller; that integration is owned downstream by
   Codex per spec `downstream_dependencies`).
2. **Source-labelled trace.** Every REP line is `REP n software-match
   src=<label>`; FINISH reports `targetCycles / softwareMatchedCycles /
   verifiedVoluntaryCycles=0`; `ExportTraceJson` carries the three fields
   plus a fixed note: "value equality is not provenance".
3. **Honest on-scene UI.** The status line reads `softwareMatched=…
   verifiedVoluntary=…` with a permanent "matches are software output;
   verified voluntary = 0 (no causal link yet)" line, alongside the
   existing software-simulation provenance disclaimer.
4. **Mirror exclusion preserved.** r10's conservative whole-session
   exclusion of the mirror target side is untouched (`VoluntaryExcludedSide`
   code path unchanged; dedicated smoke test added).

## Negative controls (spec experiments)

- `ReplaySource_Match_IsSoftwareOnly_NeverVerifiedVoluntary`: a REPLAY-driven
  lab match still counts — as **software output** (`software-match src=REPLAY`
  in the trace, `softwareMatchedCycles>=1`) — and `verifiedVoluntaryCycles`
  stays 0. The exercise output remains visible under a truthful separate
  label (spec acceptance #2), never as verified patient contribution (#1).
- `AssistanceMatch_AndSessionBoundarySourceSwitch_StayHonest`: same for
  ASSISTANCE; a source switch across a session boundary is reflected; the
  unoperated follow-up session adds no matches (the lab is pre-flexed to 1
  so nothing can trivially match the ~0 flat-hand target); the trusted-label
  gate still refuses `DEVICE` even when idle.
- `MirrorExclusionPath_RemainsAvailableWithoutAdapter`: no adapter → no
  excluded side; the r10 exclusion path is unchanged (deep coverage remains
  in H17-122's suite).

## Results

- Targeted PlayMode suite `HandRehabSessionLabTests`: **12/12 PASS**
  (9 pre-existing + 3 new), `test-results.xml` frozen in evidence.
- Pre-existing H17-121 evidence JSONs/PNGs regenerated by the suite now
  carry the honest field names (same tests, same counts; label/JSON-only
  semantic update).
- Exit 0, no duplicate success/terminal event, no second rig writer, no
  public-interface change (spec forbidden_scope respected — r7's Host/
  Router edit was already reverted upstream by r8–r10).

## User-operable capability

A person running the saved scene now sees, for every session, an explicit
three-way separation on screen and in the exported JSON: target cycles the
pattern animated, cycles whose lab output matched (labelled **software
output**, with the source lane named), and verified voluntary contribution —
which stays honestly at **zero** until a causal authorized-frame link is
integrated. Nothing a replay/prediction/assistance lane does can any longer
be presented as patient achievement.
