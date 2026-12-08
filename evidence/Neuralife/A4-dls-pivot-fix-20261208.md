# A4 DLS pivot-row correction

## Baseline and scope

- Branch: `codex/neuralife-a4-h05-ik-integration-20261208`
- Base HEAD before this change: `cee2ad3780124a5e197ad37f89aefaabe2999568`
- Production baseline: `a0fb6473cadd44de2255b57c502783893540dea2`
- Scope: correct the existing IK provider's Gaussian elimination pivot handling; no new solver or bone writer.

## Finding and change

`SolveSymmetric` uses partial pivoting and swaps the selected row into the current column. The elimination loop then referenced `m[piv, c]`. After a swap, `piv` still identifies the row that was swapped out, so the loop could eliminate against the wrong equation. It now uses the current pivot row `m[col, c]`.

Added `DlsLinearSolve_UsesTheSwappedPivotRow` with the symmetric positive-definite system `A=[[1,2],[2,10]]`, `b=[-1,-8]`. Its expected solution is `[1,-1]`; the first-column pivot forces the affected path.

## Verification and limits

- Unity EditMode/PlayMode/build: not run. Formal scheduler remains `SAFE_STOP`, and the current Codex mode-integration task spec forbids Unity verification until that gate is lifted.
- XML, runtime IK residuals, and actual Elena Transform readback: not produced.
- The source-level defect and regression input are documented; the regression remains unexecuted until Unity verification is permitted.
