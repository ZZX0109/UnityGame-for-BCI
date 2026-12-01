# K12 Redundancy Audit

A bone with multiple control consumers is listed explicitly. Shared bones can be valid multi-axis anatomy; duplicated Ctrl/skin chains are redundancy in representation, not extra anatomical degrees of freedom.

| Side | Bone | Consumer controls | Association categories |
|---|---|---|---|
| left | `hand.R.001_011` | 4:Index.MCP.flexion, 8:Middle.MCP.flexion, 12:Ring.MCP.flexion, 16:Little.MCP.flexion | driver-declared-shared-palm-flexion |
| left | `index_01.R_017` | 4:Index.MCP.flexion, 7:Index.spread | direct-profile-binding |
| left | `middle_01.R_025` | 8:Middle.MCP.flexion, 11:Middle.spread | direct-profile-binding |
| left | `pinky_01.R_041` | 16:Little.MCP.flexion, 19:Little.spread | direct-profile-binding |
| left | `ring_01.R_033` | 12:Ring.MCP.flexion, 15:Ring.spread | direct-profile-binding |
| left | `thumb_base.R_03` | 0:Thumb.CMC.flexion, 3:Thumb.opposition | direct-profile-binding |
| right | `hand.R.001_011` | 4:Index.MCP.flexion, 8:Middle.MCP.flexion, 12:Ring.MCP.flexion, 16:Little.MCP.flexion | driver-declared-shared-palm-flexion |
| right | `index_01.R_017` | 4:Index.MCP.flexion, 7:Index.spread | direct-profile-binding |
| right | `middle_01.R_025` | 8:Middle.MCP.flexion, 11:Middle.spread | direct-profile-binding |
| right | `pinky_01.R_041` | 16:Little.MCP.flexion, 19:Little.spread | direct-profile-binding |
| right | `ring_01.R_033` | 12:Ring.MCP.flexion, 15:Ring.spread | direct-profile-binding |
| right | `thumb_base.R_03` | 0:Thumb.CMC.flexion, 3:Thumb.opposition | direct-profile-binding |

**Bones with more than one control consumer:** 12 per both-side table (side-separated count).

Expected multi-axis consumers include thumb CMC/opposition on `thumb_base`, MCP flexion/spread on each `_01`, and four MCP controls on shared palm closure. Any consumer outside the categories documented in `ChannelMappingReport.md` is also surfaced as unlisted coupling.

Zero-response channels, if any, are identified in `Coverage.json`; none are hidden by removing zero columns from the CSV matrices.
