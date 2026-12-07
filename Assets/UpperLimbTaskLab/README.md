# Upper Limb Task Lab

Run **Neuralife → Upper Limb → Build R72 Task Lab Scene** once in the Unity Editor, then use **Neuralife → Upper Limb → Open R72 Task Lab Scene** to load the isolated scene. It can also be opened directly from `Assets/UpperLimbTaskLab/Scenes/UpperLimbTaskLab.unity`.

The scene is a separate copy of the saved Game03 `StreetCrossingScene`, with one task-lab UI driver added. It consumes the scene's existing `StreetCrossingFullBodyBinding`, saved Game03 body prefab, Elena hands prefab, `BilateralUpperLimbController`, `VirtualHandHost`, and `HandInputRouter`.

- Select Left, Right, or Both; move targets in body-space metres with the six direction buttons or drag a visible target marker; press **Reach selected** to engage the existing spatial IK target-follow path.
- Rotate the selected wrist target with the yaw and pitch buttons.
- Choose a seated or standing posture and first-person or external view.
- Adjust one existing normalized hand channel at a time. The UI deliberately labels channels by index because this lab does not assign unverified anatomical names to the existing 20-channel contract.
- Start and stop the existing `UpperLimbTraceRecorder` to save motion frames, input receipts, and controller events as JSONL.
- Use **Capture runtime screenshot** to save a visual runtime artifact under `evidence/R72` in the Editor or the app's persistent data folder in a build.

All inputs in this increment are software simulated. The lab makes no claim of live tracking, device, human-subject, or clinical validation.
