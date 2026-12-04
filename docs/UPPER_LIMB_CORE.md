# Neuralife bilateral upper-limb lab

## Open and run

Open the Unity project at this branch, then select **VirtualHand → Upper Limb → Build Upper Limb Lab**. The builder creates `Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity` additively when the current scene is saved. If the current scene is untitled, it uses a new single scene; dirty content triggers Unity's save prompt first. Open the generated scene and press Play.

The runtime panel has four modes:

1. **Joint control** — independent seven-channel sliders for each arm.
2. **End-effector IK** — move and orient either wrist target in body-space metres.
3. **Bimanual coordination** — set paired height, forward reach, and hand separation.
4. **Replay** — play, pause, step, or loop the bundled bilateral JSONL example.

The view toggle switches between third-person orbit and the avatar head anchor. In third-person view, hold the right mouse button to orbit and use the wheel to zoom. The diagnostics toggle shows the arm chains, joint axes, reachable envelopes, targets, and recent wrist paths in Unity's Scene view; the two target spheres remain visible in the Game view.

## Runtime ownership and input path

`BilateralUpperLimbController` owns independent left/right targets, ROM clamping, speed limiting, end-effector IK requests, and frame provenance. It does not write hand bones. `FullBodyPoseController` remains the only upper-limb skeleton writer and applies the accepted pose to the existing upper-arm, forearm, and wrist transforms. The accepted 20-channel hand frame and wrist pose go through an authorized `VirtualHandHost` grant and the existing `HandInputRouter`; `HandRigDriver` stays downstream of that route.

The software adapter only grants `PRESET`, `SIMULATED`, and `REPLAY` lanes. It refuses `DEVICE_ESTIMATE` and `SENSOR_MEASURED` claims. Replay stores the current transport provenance as `REPLAY` and preserves the original source/provenance in separate fields. The demo recording is simulated data and is not patient or sensor data.

`UpperLimbPhysicalGraspPort` is the narrow object-task seam. Assign the already-owned `PhysicalGraspExecutor` from the physical-grasp scene; the port copies `TryGetBinding` snapshots and never registers objects, updates anchors, writes object transforms, or changes ownership. Arm motion continues through the authorized Host/Router path, while the existing `ContactGraspLabDriver` and executor remain the only contact, handoff, and physics authorities. The standalone upper-limb scene deliberately leaves the executor unbound. The current `EXT-FREE-HAND-SANDBOX` gate is still `BLOCKED` (spec v5), with its integration, stage-two, bilateral-wrist and unified one-SHA acceptance gates not all accepted. Object pickup, transport under a physical binding, left/right handoff, and fixed-object/other-hand manipulation are therefore explicitly gated and are not claimed by this scene. See `evidence/upper-limb-object-task-blocker.json`.

The scene uses a unit-scale tracking origin and the body's existing pelvis transform as its body-space frame. Positions and segment lengths are in metres; rotations and joint channels are in degrees. The seven channels are shoulder flexion, shoulder abduction, shoulder axial rotation, elbow flexion, forearm pronation/supination, wrist flexion/extension, and wrist deviation. Positive signs are defined by the calibrated axes captured from the bound neutral rig: flexion about body-space −X, abduction about side-oriented +Z, axial rotation about the upper-arm axis, elbow flexion about the measured bend axis, forearm rotation about its local long axis, and wrist channels about body-left and side-oriented body-forward axes.

## Geometry and ROM

Arm lengths, shoulder position, neutral directions, and bone rotations are captured from the bound avatar. The model uses one upper-arm bone, one forearm bone, and one wrist/hand bone per side. The shoulder's three channels are rotations applied to the upper-arm bone; there is no separate clavicle/scapula articulation in this rig. `SeatedArmSolver` remains the reach clamp and elbow-pole continuity authority; a damped-least-squares solver adds joint limits and wrist orientation.

`LabDefault` is a deliberately broad engineering envelope for simulation. It is not normal ROM, a diagnosis, or an individual prescription. `FeedingTaskReference` is a separate task-specific example based on three feeding activities in the reported study, not a population limit: shoulder flexion 5–45°, abduction 5–35°, rotation 5–25°, elbow flexion 70–130°, forearm rotation −60–40°, wrist flexion −25–10°, and wrist deviation −20–5°. The study's coordinate signs may differ from this rig and must be remapped before comparison. See [the task kinematics study](https://pubmed.ncbi.nlm.nih.gov/2350221/) and the [healthy upper-extremity ROM study](https://pubmed.ncbi.nlm.nih.gov/23826904/).

Use patient-specific limits only after a qualified clinician has assessed the person and the target task. The sample feeding values must not be reused as patient limits without that clinical step.

## Evidence captured

- Unity 2022.3.62f3c1 built the lab scene successfully; the build log confirms the left and right Elena hand drivers are present, with one skeleton writer and the Host/Router input route.
- `UpperLimbCoreTests`: 8 EditMode tests passed, covering segment-length invariants, ROM clamping, reachable IK convergence, unreachable-target clamping, replay asset validation, provenance refusal, bilateral scene bindings, physical-binding snapshot mapping, and fail-closed behavior when the existing executor is absent.
- The 107.9 MB Windows player built successfully and ran the explicit `-upper-limb-motion-smoke -upper-limb-screenshot` check. Both sides were accepted by Host, reached different targets, retained `SIMULATED` provenance, and reported `hasMeasuredInput=false`.
- The test result XML, player smoke JSON, runtime screenshot, and Unity logs are saved in `evidence/upper-limb-tests.xml`, `evidence/upper-limb-motion-smoke.json`, `evidence/upper-limb-lab-runtime.png`, `evidence/upper-limb-tests.log`, `evidence/upper-limb-scene-build.log`, `evidence/upper-limb-player-build.log`, and `evidence/upper-limb-player-final.log`.
- The screenshot and smoke JSON are produced under `Application.persistentDataPath/NeuralifeUpperLimb` only when those command-line flags are supplied. Without either flag the helper remains inert.

## Blackboard handoff

The prepared H06 task specification is `docs/BLACKBOARD/CODEX-H06-130.v1.json`. The controlled `blackboardctl.py add-task` operation was attempted but refused before mutation because the current Codex process has no `NEURALIFE_CODEX_TOKEN`; the task remains unregistered. `evidence/upper-limb-blackboard-auth-blocker.json` records the exact failure without storing a credential. After the approved secret adapter supplies that environment variable, register the same spec with `codex-h06-130-register-20261204-v1`, then transition the new task to `IN_PROGRESS` and `REVIEW_PENDING`. The formal automation cycle remains `SAFE_STOP`.
