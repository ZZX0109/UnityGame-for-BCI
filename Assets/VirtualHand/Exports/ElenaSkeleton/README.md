# Elena skeleton export

Run **Tools > Neuralife > Export Elena Skeleton** or batch method `Neuralife.VirtualHand.Editor.ElenaSkeletonExporter.ExportFromCommandLine`. The exporter only reads prefabs, meshes, profiles and imported transforms. It never saves or mutates a source asset.

`Elena_Left_Skeleton.json` and `Elena_Right_Skeleton.json` contain the complete Transform trees. `Elena_SkinningBindings.json` preserves each renderer's original bones, bindposes and legacy four-influence BoneWeight array. `BindPose-Divergence-Review.md` classifies every raw/current-reference pair without treating the current prefab pose as the import bind pose. `Elena_Rig_Mapping.csv` joins the frozen 26-joint table and native 20-control profile without guessed mappings.

A path of `.` denotes the prefab root. Other paths are root-relative and can be resolved with `root.Find(path)`.
