# Redundancy audit

- Reuses `ElenaNativeRigProfile`, `HandJointRetargeter.ElenaBoneName`, Unity `SkinnedMeshRenderer`, `Mesh` and the accepted `ElenaBindPoseInventoryExporter` evidence lineage.
- Adds no runtime component, manager, FK/IK implementation, bone cache or tracking arbitration.
- Does not modify `HandRigDriver`, `HandInputRouter`, the public 26-joint contract, prefabs, meshes or bindposes.
- Astra grasp geometry is integrated unchanged from its isolated R15 commit; this exporter only supplies future anchor data and does not duplicate its contact sampler.
