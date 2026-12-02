# R18 Integration Guide

The current branch, task and worktree dispositions are maintained in
`evidence/R18/IntegrationRegistry.md` and its machine-readable JSON companion.
Run `Tools/verify_virtual_hand_integration.ps1` after fetching refs before
admitting another task branch.

## Shared GitHub baseline

Use `codex/virtual-hand-cycle01-r18-integration` for the combined virtual-hand
code. Review it against `codex/virtual-hand-cycle01-r17-integration` at
`fc52eed`. The integration branch applies the six Astra changes after the
equivalent R17 repair, then merges the published R16 capability tail and the
accepted GLM diagnostic consumers.

| Source | Disposition |
| --- | --- |
| Astra R18 `e25cb02` | Six functional commits applied on top of the published R17 repair. |
| Published R16 `b739066` | Merged the released arm reach, keyboard geometry, offline input and intent replay, palm calibration, feedback timing and grasp simulation diagnostics. |
| GLM H09-101 `c0192b4`, H10-101 `cdab25c`, H10-103 `98c3bc4`, H11-101 `2d48292` | Merged as diagnostic consumers. Legacy transfer fixtures keep their existing API. |
| R15 grasp geometry, original R17 palm labs and earlier GLM H09-151/H10-151/H10-152 branches | Their effective implementations are already on the R17 integration base. |
| GLM H10-102 and H12-101 | Deferred pending task review. H10-102 requires consecutive absolute-pose deltas and consumption of the existing drained batch. H12-101 requires accepted per-fingertip input. |

The original H10-101 Unity receipt is on its source branch at `cdab25c`.
The integration snapshot uses its own test summary and leaves machine-specific
receipt paths and internal dispatch metadata with the original branches.

In ContactGraspLab, the driver drains each Host output queue once and passes
the resulting batches to the preview mapper and read-only diagnostics. Palm
transfer consumes accepted pose pairs directly, checking source, target,
revision and time continuity. Grasp shape is display information. H09-102
reports a synthetic diagnostic using a configured aperture and fixture
parameters.

## Astra source series

The original Astra branch contains the replay scene, generated NDJSON and
historical verification receipts. Keep scene, code and data changes together
when moving them to another branch.

Review these production-file intersections carefully:

1. `ElenaSkinContactSampler.cs`: preserve the keyed `(epoch, revision)` snapshot
   cache and the original scalar API.
2. `GraspGeometryExporter.cs`: retain one batch sample per target/hand and five
   record projections from that batch.
3. `VirtualHandHost.cs`: preserve tuple dedupe, fail-closed cancellation, source
   loss synchronization, and the internal-only replay authorization gate.
4. `PalmAcceptedObservationRecorder.cs` pairs read-only observations with the
   exact routed frame. `PalmManipulationRecorder.cs` owns diagnostic replay and
   delegates its legacy accepted APIs to the same pipeline. Both use
   `PalmRelativePoseSample.cs` for rigid palm-frame math.
5. `GraspGeometryTargetAuthoring.cs` handles shared target configuration for
   GraspGeometry, PalmManipulation and ContactGrasp. Each builder still places
   its own hands, targets and visuals.

The new experiment assembly accesses only the internal Host replay seam via
`InternalsVisibleTo`. Do not make that seam public during integration. The
production contact event contract and device authorization rules are unchanged.

After conflict resolution, regenerate the scene with **Neuralife > Virtual Hand
> Build Contact Grasp Lab**, then run the targeted R18 EditMode and PlayMode
fixtures before the full regression. A valid run must contain `Transfer` in
Trace B and `CancelReason=ObjectSwitch` in Trace C, and must contain no
`ExternalTruth`, `DEVICE`, or `Joint`.

