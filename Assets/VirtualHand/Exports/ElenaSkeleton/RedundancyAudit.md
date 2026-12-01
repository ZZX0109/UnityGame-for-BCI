# Redundancy audit

- Reuses `ElenaNativeRigProfile`, `HandJointRetargeter.ElenaBoneName`, Unity `SkinnedMeshRenderer`, `Mesh` and the accepted `ElenaBindPoseInventoryExporter` evidence lineage.
- Adds no runtime component, manager, FK/IK implementation, bone cache or tracking arbitration.
- Does not modify `HandRigDriver`, `HandInputRouter`, the public 26-joint contract, prefabs, meshes or bindposes.
- The R17 Astra geometry runtime is a separate consumer. This exporter only supplies asset evidence and does not duplicate its contact sampler, surface projector or recorder.
