# Elena Skeleton Export Summary

- Tool: `elena-skeleton-export/v2`
- Unity: `2022.3.62f3c1`
- Left prefab GUID: `714ae2fc76729e34b82899778196734d`
- Right prefab GUID: `eb7b1c39537c77148bc2751297aee97d`
- Prefabs are distinct assets: **YES**
- Native rig profile shared by both prefabs: **YES** (`4bb3abbb17fc02447b5fbfb277dc3ce0`)
- Mesh asset/name sequences identical: **YES**
- Left hierarchy records: **84**; renderer bindings: **69**
- Right hierarchy records: **84**; renderer bindings: **69**
- Reference bind-pose divergences (>1e-5): **136**

The left prefab is a separately authored prefab with a mirrored root, but currently references the same native profile and mesh subasset sequence as the right prefab. The exporter records both independently and does not infer mirror equivalence.
