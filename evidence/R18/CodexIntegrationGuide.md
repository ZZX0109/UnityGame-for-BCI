# R18 Integration Guide

Integrate this branch as a contiguous series after the published R17 repair
commit already present in its ancestry. Do not cherry-pick generated NDJSON
without the corresponding runtime/scene commit.

Review these production-file intersections carefully:

1. `ElenaSkinContactSampler.cs`: preserve the keyed `(epoch, revision)` snapshot
   cache and the original scalar API.
2. `GraspGeometryExporter.cs`: retain one batch sample per target/hand and five
   record projections from that batch.
3. `VirtualHandHost.cs`: preserve tuple dedupe, fail-closed cancellation, source
   loss synchronization, and the internal-only replay authorization gate.
4. `PalmManipulationRecorder.cs` / `PalmRelativePoseSample.cs`: preserve both
   modes. `DiagnosticReplay` may drive Transforms; `AcceptedRuntimeObservation`
   is read-only and exact-time paired.

The new experiment assembly accesses only the internal Host replay seam via
`InternalsVisibleTo`. Do not make that seam public during integration. The
production contact event contract and device authorization rules are unchanged.

After conflict resolution, regenerate the scene with **Neuralife > Virtual Hand
> Build Contact Grasp Lab**, then run the targeted R18 EditMode and PlayMode
fixtures before the full regression. A valid run must contain `Transfer` in
Trace B and `CancelReason=ObjectSwitch` in Trace C, and must contain no
`ExternalTruth`, `DEVICE`, or `Joint`.

