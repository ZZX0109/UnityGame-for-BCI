# GLM-H08-101 rework 3 — Elena skin contact region coverage

Source: ElenaSkinContactSampler/real-skin-weights (dominant imported skin weight on the REAL Elena deform chains; the frozen 20-control array is never used).

Sidecar format (rework 3): full per-candidate records — vertex index, baked-pose world point (metres), world normal, mesh GUID (d408a0916afd87c4ab831e603864d54e), dominant-bone path, weight confidence (0..1), status="classified". Deterministic: sorted by region then vertex index, fixed-culture round-trip floats; repeated generation is byte-identical (test-gated).

## left (4 candidates)

- middle_phalanx: 1 candidates
- palm: 1 candidates
- proximal_phalanx: 1 candidates
- tip: 1 candidates

## right (4 candidates)

- middle_phalanx: 1 candidates
- palm: 1 candidates
- proximal_phalanx: 1 candidates
- tip: 1 candidates

## Honest scope

- pad/side refinements are NOT weight-derived; the exported vocabulary is tip / middle_phalanx / proximal_phalanx / palm. Geometry-driven pad/side remains future work tied to a baked-pose snapshot.
- The sidecars come from the REAL Elena glb skin weights (ElenaHand_L/R.glb via the ElenaFF prefabs); mesh GUID recorded per candidate.


## Rework 4 (2026-12-04): geometric pad/side refinement

Distal-segment vertices are refined by the baked REAL pose: the last 30% of
the joint-to-tip segment is tip; the rest is split by the radial offset
against the palm-ward direction — pad (volar), distal_phalanx (dorsal/nail),
side (lateral band); on-axis/degenerate vertices are unclassified (spec:
无法可靠识别者 UNCLASSIFIED, unknown ratio listed per finger in coverage.txt).
TryBuildRegionMap (weight-only, no snapshot) keeps the pure tip label.
Sidecars: left/right-region-map.json now carry all four distal faces plus
palm/proximal/middle; per-face vertex counts in left/right-coverage.txt.
