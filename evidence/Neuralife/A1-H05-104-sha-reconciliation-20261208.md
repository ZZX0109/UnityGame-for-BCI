# A1 Follow-up: GLM-H05-104 Exact SHA Reconciliation

Date: 2026-12-08
Status: H05-104 acceptance and local candidate SHA are reconciled; the public branch pointer is still behind. A1 remains open because GLM-H01-103 is still REVIEW_PENDING.

## Current authoritative status

The current formal board lists `GLM-H05-104` as `ACCEPTED`. The independent review receipt dated 2026-12-07 identifies the accepted candidate as:

```text
c1c86470e6e91a59f5b1160c374549228acde405
```

The review receipt records an independent Unity PlayMode run with 4/4 tests passing and a saved-scene capture showing both hands and reached fingertip targets. Its acceptance scope is the software Elena skeleton and target laboratory; it does not establish optical-device, human, or clinical performance.

## Local and public Git references

| Reference | SHA | Finding |
| --- | --- | --- |
| Fixed task baseline / public `agent/glm-h05-104-target-lab` | `3bf4e7faf08e1a4e32e4f9ce825347ac9e80a713` | Still the current public branch tip at this audit. |
| Local accepted candidate | `c1c86470e6e91a59f5b1160c374549228acde405` | Exact object resolves locally and is the accepted SHA named by the independent review receipt. |
| Candidate relation | `0 9` from `git rev-list --left-right --count origin/agent/glm-h05-104-target-lab...c1c86470e6e91a59f5b1160c374549228acde405` | Candidate descends from the public baseline and is nine commits ahead; the accepted SHA is not the public branch tip. |

The formal task specification still names the clean `3bf4e7f...` baseline and forbids pushing or merging this task branch. This follow-up does not push, merge, cherry-pick, or modify the GLM-owned worktree. Any later reuse must point to the exact accepted SHA above, not infer acceptance from the older public branch tip.

## Evidence identities

SHA256 values below identify the local manager evidence read for this follow-up:

| Evidence | SHA256 |
| --- | --- |
| `ops/virtual-hand-dev/boards/A_BLACKBOARD.md` | `C406D615FE9D1D595BE5B854F67911844F44945CA9F88B50746DC67A11311CFB` |
| `ops/virtual-hand-dev/evidence/reviews/codex-review-20261207-hour2315.md` | `0A499B04F953F74A6EE08F5277E7F451A6CA5EC596F0BBC6427D391B7B471F4F` |
| `ops/virtual-hand-dev/evidence/reviews/codex-h05-104-r13-independent-playmode-20261207.xml` | `966FF243C414D16E7504855764C350734E5ADF08389319413C5626A838C93B35` |
| `ops/virtual-hand-dev/evidence/reviews/codex-h05-104-r13-independent-scene-20261207.png` | `91D74A09BD28D314DCC552D0029691F2B9FEB62CA0B35C1ED38FC51FFA461121` |
| `ops/virtual-hand-dev/state/task_specs/GLM-H05-104.v1.json` | `63F7A197D022F9C1D9CD6DE7FF857A387775D3B296C938EC25016A27926ED12A` |

The XML root reports `Passed`, total 4, passed 4, failed 0, skipped 0. This follow-up re-read persisted evidence; it did not rerun Unity.

## A1 impact and limitations

The earlier A1 report's `GLM-H05-104 = REVIEW_PENDING` entry is superseded by the current board and exact review receipt. The public branch mismatch remains unresolved by publication, as required by the task specification. A1 overall remains open: `GLM-H01-103` is still REVIEW_PENDING, and its source-freeze/independent-rerun gate has not been recorded in the formal board. No H05 code was imported into R20.
