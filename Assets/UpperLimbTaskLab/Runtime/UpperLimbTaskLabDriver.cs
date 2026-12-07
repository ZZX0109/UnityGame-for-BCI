using System.Collections;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using StreetCrossing.Integration;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Neuralife.UpperLimbTaskLab
{
    /// <summary>
    /// User-operated target-reaching lab layered over the existing Game03 body,
    /// single upper-limb controller, and single Game04 Host/Router pair.
    /// This component never writes a body or hand bone.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UpperLimbTaskLabDriver : MonoBehaviour
    {
        const float MaximumTargetOffsetM = 0.85f;

        [SerializeField, Min(0.005f)] float translationStepM = 0.02f;
        [SerializeField, Min(1f)] float rotationStepDeg = 10f;
        [SerializeField, Range(0, 19)] int handChannelIndex;
        [SerializeField, Range(0f, 1f)] float handChannelValue = 0.5f;

        StreetCrossingFullBodyBinding _binding;
        BilateralUpperLimbController _controller;
        UpperLimbTraceRecorder _traceRecorder;
        Transform _leftTarget;
        Transform _rightTarget;
        UpperLimbTaskLabSelection _selection = UpperLimbTaskLabSelection.Left;
        string _status = "Waiting for the existing Game03 body and hand route.";
        string _tracePath = string.Empty;
        string _initializationError = string.Empty;
        bool _bound;
        Transform _dragTarget;
        Plane _dragPlane;
        Vector3 _dragOffset;
        Camera _dragCamera;

        public bool IsReady => _bound && _controller && _controller.IsReady &&
                                _leftTarget && _rightTarget && _traceRecorder;
        public string Status => _status;
        public BilateralUpperLimbController Controller => _controller;
        public Transform LeftTarget => _leftTarget;
        public Transform RightTarget => _rightTarget;
        public UpperLimbTraceRecorder TraceRecorder => _traceRecorder;
        public bool IsRecording => _traceRecorder && _traceRecorder.IsRecording;
        public UpperLimbTaskLabSelection Selection => _selection;

        IEnumerator Start()
        {
            for (int frame = 0; frame < 300; frame++)
            {
                _binding = FindObjectOfType<StreetCrossingFullBodyBinding>();
                if (_binding && _binding.IsWired && _binding.IsUpperLimbRuntimeReady)
                    break;
                yield return null;
            }

            if (!_binding || !_binding.IsUpperLimbRuntimeReady)
            {
                _initializationError = "The existing StreetCrossing body/hand binding did not become ready.";
                _status = _initializationError;
                Debug.LogError("[UpperLimbTaskLab] " + _initializationError, this);
                yield break;
            }

            _controller = _binding.UpperLimbController;
            _leftTarget = CreateTargetMarker("Left wrist target", new Color(0.22f, 0.72f, 1f, 1f));
            _rightTarget = CreateTargetMarker("Right wrist target", new Color(1f, 0.58f, 0.18f, 1f));
            _controller.leftSpatialTarget = _leftTarget;
            _controller.rightSpatialTarget = _rightTarget;

            // Let the controller capture its fixed reference frame and seeded
            // neutral goals before placing the movable experiment targets.
            yield return null;
            _controller.RefreshSpatialTargets();
            _traceRecorder = _binding.BodyInstance.GetComponent<UpperLimbTraceRecorder>();
            if (!_traceRecorder)
                _traceRecorder = _binding.BodyInstance.AddComponent<UpperLimbTraceRecorder>();
            _traceRecorder.controller = _controller;
            _traceRecorder.recordOnStart = false;
            _traceRecorder.folderName = "R72-UpperLimbTaskLab";
            _bound = true;
            _status = "Ready. Inputs are software simulated; choose a target, move it, then reach.";
        }

        Transform CreateTargetMarker(string markerName, Color color)
        {
            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = markerName;
            marker.transform.SetParent(transform, false);
            marker.transform.localScale = Vector3.one * 0.075f;
            Renderer renderer = marker.GetComponent<Renderer>();
            if (renderer)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                if (!shader) shader = Shader.Find("Standard");
                if (shader)
                {
                    renderer.material = new Material(shader) { color = color };
                }
            }

            return marker.transform;
        }

        void Update()
        {
            Mouse mouse = Mouse.current;
            if (!IsReady || mouse == null) return;

            Vector2 pointer = mouse.position.ReadValue();
            float pointerFromTop = Screen.height - pointer.y;
            if (mouse.leftButton.wasPressedThisFrame && !(pointer.x <= 420f && pointerFromTop <= 730f))
                BeginTargetDrag(pointer);
            if (_dragTarget && mouse.leftButton.isPressed)
                ContinueTargetDrag(pointer);
            if (mouse.leftButton.wasReleasedThisFrame)
                _dragTarget = null;
        }

        void BeginTargetDrag(Vector2 pointer)
        {
            _dragCamera = Camera.main;
            if (!_dragCamera) return;
            Ray ray = _dragCamera.ScreenPointToRay(pointer);
            RaycastHit[] hits = Physics.RaycastAll(ray, 20f);
            float nearest = float.PositiveInfinity;
            Transform selected = null;
            for (int i = 0; i < hits.Length; i++)
            {
                Transform hit = hits[i].transform;
                if ((hit == _leftTarget || hit == _rightTarget) && hits[i].distance < nearest)
                {
                    nearest = hits[i].distance;
                    selected = hit;
                }
            }
            if (!selected) return;
            _dragTarget = selected;
            _selection = selected == _leftTarget ? UpperLimbTaskLabSelection.Left : UpperLimbTaskLabSelection.Right;
            _dragPlane = new Plane(_dragCamera.transform.forward, selected.position);
            if (_dragPlane.Raycast(ray, out float enter))
                _dragOffset = selected.position - ray.GetPoint(enter);
        }

        void ContinueTargetDrag(Vector2 pointer)
        {
            if (!_dragCamera || !_dragTarget) return;
            Ray ray = _dragCamera.ScreenPointToRay(pointer);
            if (!_dragPlane.Raycast(ray, out float enter)) return;
            Vector3 position = ray.GetPoint(enter) + _dragOffset;
            SeatedHandSide side = _dragTarget == _leftTarget ? SeatedHandSide.Left : SeatedHandSide.Right;
            TryMoveTargetWorld(side, position);
        }

        public bool TryMoveSelectedTarget(Vector3 bodyLocalDeltaM)
        {
            if (!IsReady || !IsFinite(bodyLocalDeltaM))
                return SetFailure("Target movement needs a ready lab and a finite displacement.");

            Vector3 worldDelta = _controller.bodySpace.TransformVector(bodyLocalDeltaM);
            bool moved = true;
            if (_selection == UpperLimbTaskLabSelection.Left || _selection == UpperLimbTaskLabSelection.Both)
                moved &= TryMoveTargetWorld(SeatedHandSide.Left, _leftTarget.position + worldDelta);
            if (_selection == UpperLimbTaskLabSelection.Right || _selection == UpperLimbTaskLabSelection.Both)
                moved &= TryMoveTargetWorld(SeatedHandSide.Right, _rightTarget.position + worldDelta);
            if (moved) _status = "Target position updated in body-space metres.";
            return moved;
        }

        public bool TryMoveTargetWorld(SeatedHandSide side, Vector3 worldPosition)
        {
            if (!IsReady || !IsFinite(worldPosition) ||
                (side != SeatedHandSide.Left && side != SeatedHandSide.Right))
                return SetFailure("Target pose was rejected: invalid side, position, or lab state.");

            Vector3 bodyOrigin = _controller.bodySpace.position;
            Vector3 offset = worldPosition - bodyOrigin;
            if (offset.sqrMagnitude > MaximumTargetOffsetM * MaximumTargetOffsetM)
                worldPosition = bodyOrigin + offset.normalized * MaximumTargetOffsetM;
            Transform target = side == SeatedHandSide.Left ? _leftTarget : _rightTarget;
            target.position = worldPosition;
            _status = side + " target moved. Press Reach to activate spatial IK follow.";
            return true;
        }

        public bool TryRotateSelectedTarget(Vector3 bodyLocalAxis, float degrees)
        {
            if (!IsReady || !IsFinite(bodyLocalAxis) || !IsFinite(degrees) ||
                bodyLocalAxis.sqrMagnitude < 0.5f)
                return SetFailure("Target rotation was rejected: invalid axis, angle, or lab state.");

            Vector3 worldAxis = _controller.bodySpace.TransformDirection(bodyLocalAxis.normalized);
            Quaternion delta = Quaternion.AngleAxis(degrees, worldAxis);
            if (_selection == UpperLimbTaskLabSelection.Left || _selection == UpperLimbTaskLabSelection.Both)
                _leftTarget.rotation = delta * _leftTarget.rotation;
            if (_selection == UpperLimbTaskLabSelection.Right || _selection == UpperLimbTaskLabSelection.Both)
                _rightTarget.rotation = delta * _rightTarget.rotation;
            _status = "Target wrist orientation updated.";
            return true;
        }

        public bool TryReachSelectedTarget()
        {
            if (!IsReady) return SetFailure("The body and hand route are not ready.");
            if (_selection == UpperLimbTaskLabSelection.Left) return TryReach(SeatedHandSide.Left);
            if (_selection == UpperLimbTaskLabSelection.Right) return TryReach(SeatedHandSide.Right);
            bool leftAccepted = TryReach(SeatedHandSide.Left);
            string leftStatus = _status;
            bool rightAccepted = TryReach(SeatedHandSide.Right);
            string rightStatus = _status;
            _status = "Bilateral independent target commands: " + leftStatus + " " + rightStatus;
            return leftAccepted && rightAccepted;
        }

        bool TryReach(SeatedHandSide side)
        {
            bool accepted = _controller.TryReachSpatialTarget(side, out UpperLimbIkResult result);
            _status = accepted
                ? side + " spatial IK accepted: " + result.status + "."
                : side + " spatial IK rejected: " + _controller.LastAdmissionError;
            return accepted;
        }

        public bool TrySetSelectedHandChannel(int channel, float value)
        {
            if (!IsReady) return SetFailure("The body and hand route are not ready.");
            bool accepted = true;
            if (_selection == UpperLimbTaskLabSelection.Left || _selection == UpperLimbTaskLabSelection.Both)
                accepted &= _controller.TrySetHandControl(SeatedHandSide.Left, channel, value);
            if (_selection == UpperLimbTaskLabSelection.Right || _selection == UpperLimbTaskLabSelection.Both)
                accepted &= _controller.TrySetHandControl(SeatedHandSide.Right, channel, value);
            _status = accepted
                ? "Existing HandInputRouter accepted channel " + channel + " = " + value.ToString("F2") + "."
                : "Hand-channel input was rejected: " + _controller.LastAdmissionError;
            return accepted;
        }

        public bool RelaxSelectedHands()
        {
            if (!IsReady) return SetFailure("The body and hand route are not ready.");
            bool accepted = true;
            if (_selection == UpperLimbTaskLabSelection.Left || _selection == UpperLimbTaskLabSelection.Both)
                accepted &= _controller.CancelHandControls(SeatedHandSide.Left);
            if (_selection == UpperLimbTaskLabSelection.Right || _selection == UpperLimbTaskLabSelection.Both)
                accepted &= _controller.CancelHandControls(SeatedHandSide.Right);
            _status = accepted ? "Selected hand-control episode cancelled to the existing neutral pose." :
                "Hand release was rejected: " + _controller.LastAdmissionError;
            return accepted;
        }

        public bool TogglePosture()
        {
            if (!IsReady) return SetFailure("The body and hand route are not ready.");
            _controller.CancelMotion();
            if (!_controller.SetTrunkMode(UpperLimbTrunkMode.FreeReference))
                return SetFailure("The controller could not enter body-following reference mode.");
            _controller.bodyController.Seated = !_controller.bodyController.Seated;
            _controller.RefreshSpatialTargets();
            _status = _controller.bodyController.Seated
                ? "Seated posture applied; target markers reset to the seated neutral goals."
                : "Standing posture applied; target markers reset to the standing neutral goals.";
            return true;
        }

        public void ToggleView()
        {
            if (!_binding) return;
            _binding.ToggleFirstPerson();
            _status = "View toggled through the existing Game03 binding.";
        }

        public void ResetExperiment()
        {
            if (!IsReady) { SetFailure("The body and hand route are not ready."); return; }
            _controller.CancelMotion();
            _controller.ResetToNeutral();
            _controller.RefreshSpatialTargets();
            _status = "Bilateral arm targets and hand channels reset through the existing controller.";
        }

        public bool StartTrace()
        {
            if (!IsReady) return SetFailure("The body and hand route are not ready.");
            if (!_traceRecorder.StartRecording(out string error))
                return SetFailure("Trace start failed: " + error);
            _tracePath = _traceRecorder.FilePath;
            _status = "Recording accepted motion frames, source receipts, and control events.";
            return true;
        }

        public void StopTrace()
        {
            if (!_traceRecorder) return;
            _traceRecorder.StopRecording();
            _tracePath = _traceRecorder.FilePath;
            _status = "Trace finalized: " + _tracePath;
        }

        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(16f, 16f, 392f, 710f), "UPPER LIMB TASK LAB", GUI.skin.window);
            GUILayout.Label("Game03 body + existing Game04 hand route | software-simulated input");
            if (!IsReady)
            {
                GUILayout.Label(string.IsNullOrEmpty(_initializationError)
                    ? "Connecting to the saved full-body prefab..."
                    : _initializationError);
                GUILayout.EndArea();
                return;
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(_selection == UpperLimbTaskLabSelection.Left, "Left", GUI.skin.button))
                TrySetSelection(UpperLimbTaskLabSelection.Left);
            if (GUILayout.Toggle(_selection == UpperLimbTaskLabSelection.Right, "Right", GUI.skin.button))
                TrySetSelection(UpperLimbTaskLabSelection.Right);
            if (GUILayout.Toggle(_selection == UpperLimbTaskLabSelection.Both, "Both", GUI.skin.button))
                TrySetSelection(UpperLimbTaskLabSelection.Both);
            GUILayout.EndHorizontal();
            GUILayout.Label("Selected: " + _selection + " | Move step: " + translationStepM.ToString("F3") + " m");
            translationStepM = GUILayout.HorizontalSlider(translationStepM, 0.005f, 0.08f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("X− Left")) TryMoveSelectedTarget(Vector3.left * translationStepM);
            if (GUILayout.Button("X+ Right")) TryMoveSelectedTarget(Vector3.right * translationStepM);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Y− Down")) TryMoveSelectedTarget(Vector3.down * translationStepM);
            if (GUILayout.Button("Y+ Up")) TryMoveSelectedTarget(Vector3.up * translationStepM);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Z− Near")) TryMoveSelectedTarget(Vector3.back * translationStepM);
            if (GUILayout.Button("Z+ Forward")) TryMoveSelectedTarget(Vector3.forward * translationStepM);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Reach selected")) TryReachSelectedTarget();
            if (GUILayout.Button("Cancel arm motion"))
            {
                _controller.CancelMotion();
                _status = "Arm target-follow episodes cancelled.";
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Wrist yaw −")) TryRotateSelectedTarget(Vector3.up, -rotationStepDeg);
            if (GUILayout.Button("Wrist yaw +")) TryRotateSelectedTarget(Vector3.up, rotationStepDeg);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Wrist pitch −")) TryRotateSelectedTarget(Vector3.right, -rotationStepDeg);
            if (GUILayout.Button("Wrist pitch +")) TryRotateSelectedTarget(Vector3.right, rotationStepDeg);
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            GUILayout.Label("Existing 20-channel hand provider (index only; anatomical channel labels are not inferred)");
            handChannelIndex = Mathf.RoundToInt(GUILayout.HorizontalSlider(handChannelIndex, 0f, 19f));
            GUILayout.Label("Channel " + handChannelIndex + " = " + handChannelValue.ToString("F2"));
            handChannelValue = GUILayout.HorizontalSlider(handChannelValue, 0f, 1f);
            if (GUILayout.Button("Apply selected hand channel"))
                TrySetSelectedHandChannel(handChannelIndex, handChannelValue);
            if (GUILayout.Button("Relax selected hands")) RelaxSelectedHands();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_controller.bodyController.Seated ? "Switch to standing" : "Switch to seated"))
                TogglePosture();
            if (GUILayout.Button("Toggle first / external view")) ToggleView();
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Reset arms and hands")) ResetExperiment();

            GUILayout.BeginHorizontal();
            if (!IsRecording && GUILayout.Button("Start trace")) StartTrace();
            if (IsRecording && GUILayout.Button("Stop trace")) StopTrace();
            GUILayout.Label(IsRecording ? "● RECORDING" : "Trace idle");
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Capture runtime screenshot")) CaptureRuntimeScreenshot();
            if (!string.IsNullOrEmpty(_tracePath)) GUILayout.Label(_tracePath);

            GUILayout.Space(6f);
            GUILayout.Label("L IK: " + _controller.LeftFrame.ikStatus + " | R IK: " + _controller.RightFrame.ikStatus);
            GUILayout.Label("Provenance: " + _controller.inputProvenance + " | Collision motion limited: " + _controller.CollisionMotionLimited);
            GUILayout.Label(_status, GUI.skin.box);
            if (!string.IsNullOrEmpty(_controller.LastAdmissionError))
                GUILayout.Label("Last rejected input: " + _controller.LastAdmissionError);
            GUILayout.EndArea();
        }

        void CaptureRuntimeScreenshot()
        {
#if UNITY_EDITOR
            string outputDirectory = System.IO.Path.GetFullPath(
                System.IO.Path.Combine(Application.dataPath, "..", "evidence", "R72"));
#else
            string outputDirectory = System.IO.Path.Combine(Application.persistentDataPath, "R72");
#endif
            System.IO.Directory.CreateDirectory(outputDirectory);
            string outputPath = System.IO.Path.Combine(outputDirectory, "upper-limb-task-lab.png");
            ScreenCapture.CaptureScreenshot(outputPath, 1);
            _status = "Runtime screenshot queued: " + outputPath;
        }

        bool SetFailure(string message)
        {
            _status = message;
            return false;
        }

        public bool TrySetSelection(UpperLimbTaskLabSelection selection)
        {
            if (selection != UpperLimbTaskLabSelection.Left &&
                selection != UpperLimbTaskLabSelection.Right &&
                selection != UpperLimbTaskLabSelection.Both)
                return SetFailure("Target selection was rejected: unknown side.");
            _selection = selection;
            _status = "Selected " + selection + " target control.";
            return true;
        }

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

    }

    public enum UpperLimbTaskLabSelection
    {
        Left,
        Right,
        Both
    }

}
