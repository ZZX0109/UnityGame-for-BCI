# Anatomical Hand Control Evidence

- Tested code SHA: `3fd361577d0e4ea0f63399a0c9b905126493245c`
- Production base SHA: `a0fb6473cadd44de2255b57c502783893540dea2`
- Unity: `2022.3.62f3c1`
- Evidence generated from a clean detached worktree at the tested code SHA on 2026-12-07 (Asia/Shanghai).
- This is a software scene using the Elena hand rig. It is not physical-device, patient, or clinical evidence.
- Capture-file hashes are integrity identifiers for the stored outputs, not independent reference values or pass criteria.

## EditMode

- Assembly: `Neuralife.VirtualHand.Tests`
- Filter: `AnatomicalHandResponseLabTests`
- Result: 4 passed, 0 failed, 0 skipped; exit code 0.
- XML SHA256: `A7103E0064C32589B53A26C072015940C3268E4B954D78CED8400946FD4B1AD7`
- Log SHA256: `E314C89232DF63B3579EA801648E970F1642A6DCF98FB95A2A07E2D921C8A7DF`
- Started: `2026-12-07T03:38:40+08:00`; finished: `2026-12-07T03:39:29+08:00`.

## PlayMode

- Assembly: `Neuralife.VirtualHand.PlayTests`
- Filter: `AnatomicalHandResponseLabPlayModeTests`
- Result: 1 passed, 0 failed, 0 skipped; exit code 0.
- XML SHA256: `32AA05C524CA87A658EC1CD3BEEF12E060D8BC21CCA33B7583D1FFF855B24212`
- Log SHA256: `905CD227FD8EC350AAB0E9F0804A2C9E740BACAAB144A6EF02BD28681DBFC111`
- Started: `2026-12-07T03:40:04+08:00`; finished: `2026-12-07T03:40:22+08:00`.
- Tested behavior: the routed Elena scene captures hand response through the existing single-writer path.

See `test-results/` for NUnit XML, Unity logs, and run metadata; see `captures/` for captured JSON and raw mesh data.
