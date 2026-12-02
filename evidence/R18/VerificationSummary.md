# R18 Verification Summary

Unity: 2022.3.62f3c1, Windows batch mode, `-nographics`.

| Gate | Result | Evidence SHA-256 |
| --- | --- | --- |
| R18 targeted EditMode | PASS, 2/2 | `349C365251A7859769234D7348FADE6A1EE592C9369696933027E12FC54BD112` |
| R18 ContactGrasp PlayMode | PASS, 1/1 | `CFC38C48817E605ED328EE43FE64DB730F08276CEAFB5CB2AB49A9D519ABFEE8` |
| Full PlayMode | PASS, 84/84 | `07AA5B41E2DADEF3F4272BBDB238D490BECDED2BB3E8D81030277AFC67AB17A5` |
| Full EditMode | FAIL, 509/510 | `E26CD9E0FDAC04125C1EB2E43887C15A97F158F7234228093420797043B24D73` |
| Failed render test retry | FAIL, 0/1 | `3F995C7F74B93C0803BEFF0D359536F51D919A0E08A5FCE6E64315C5CCC84A0D` |

The sole full-EditMode failure is the existing
`AvatarBlueOutlineRenderTests.BlueStyleRendersSceneOcclusionAndRestoresOriginalMaterial`:
the NullGfx baseline read gray (`RGBA(0.804,0.804,0.804,0.804)`) where the test
expects magenta. Its isolated retry failed identically. R18 changes no avatar,
outline, shader, camera, render-test, or material file, so this is recorded as a
stable environment/baseline defect rather than reported as a pass.

The end-to-end scene gate additionally proves:

- no `Joint`, `DEVICE`, or `ExternalTruth` is present;
- Trace B emits `Transfer` while sphere 101 is still at the right receiver and
  uses the receiver's accepted observation identity;
- Trace C cancels 101 with `ObjectSwitch`, confirms a new pinch on 202, then
  ends 202 with real `Up` events;
- disabling the lab revokes replay contact capability;
- contact rows with a causal sample contain epoch/revision/source time, while
  source-loss terminals serialize the unavailable identity as typed `null`;
- 48 accepted palm observations are exact hand/object timestamp pairs.

Raw Unity logs were intentionally not committed because Unity prints local
user paths, machine/network identifiers, and licensing-channel data. The XML
files were path-sanitized to `WORKTREE` and reparsed successfully before commit.

