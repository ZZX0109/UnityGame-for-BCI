using System;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    public sealed partial class InHandManipulationLabDriver
    {
        public Material pinchBallMaterial;

        // Measured in the routed Elena palm frame with the thumb and index at 0.54.
        // These dimensions fit between the two distal pads and keep the palm clear.
        const float PinchSphereRadiusM = 0.045f;
        const float PinchApproachClearanceM = 0.14f;
        static readonly Vector3 PinchSphereCenterPalmM = new Vector3(-0.106f, 0.123f, 0.056f);
        const string PackagedTracePath =
            "Assets/VirtualHand/Experiments/InHandManipulation/InHandManipulationTrace.ndjson";

        GraspGeometryTarget _sphere;
        Renderer _sphereRenderer;
        Material _originalSphereMaterial;
        Transform _sphereMarker;
        float _originalSphereRadiusM;
        Vector3 _originalSphereScale;
        Vector3 _originalSphereMarkerPosition;
        readonly int[] _pinchVertices = new int[2];
        Transform _pinchTrackingOrigin;
        string _pinchTaskFailure = string.Empty;
        Renderer[][] _targetRenderers;
        GUIStyle _taskTitleStyle;
        GUIStyle _taskCopyStyle;
        GUIStyle _taskStateStyle;
        GUIStyle _taskMarkerStyle;

        static readonly Color StartMarkerColor = new Color(0.94f, 0.96f, 1f);
        static readonly Color MovingMarkerColor = new Color(0.43f, 0.9f, 0.95f);

        bool IsCalibratedSphereTranslation => useCalibratedSphereTranslation &&
            SelectedScenario == InHandManipulationScenario.SphereTranslation;

        void InitializeTaskPresentation()
        {
            if (useCalibratedSphereTranslation)
            {
                _sphere = Target(GraspGeometryTarget.SurfaceShape.Sphere);
                if (!_sphere || !(_sphere.sceneCollider is SphereCollider))
                    throw new InvalidOperationException("Calibrated sphere translation requires a real SphereCollider.");

                _originalSphereRadiusM = _sphere.sphereRadiusM;
                _originalSphereScale = _sphere.sceneCollider.transform.localScale;
                _sphereRenderer = _sphere.sceneCollider.GetComponent<Renderer>();
                if (_sphereRenderer) _originalSphereMaterial = _sphereRenderer.sharedMaterial;
                _sphereMarker = _sphere.transform.Find("OrientationMarker");
                if (_sphereMarker) _originalSphereMarkerPosition = _sphereMarker.localPosition;
            }

            if (!taskCamera) return;
            if (exportRelativePath == PackagedTracePath)
                exportRelativePath = Path.Combine(Application.persistentDataPath,
                    "Neuralife", "InHandLab", "InHandManipulationTrace.ndjson");

            physicalLab.showOnGui = false;
            SetRenderersVisible(statusText, false);
            SetRenderersVisible(physicalLab.statusText, false);
            SetRenderersVisible(contactDriver.statusText, false);
            foreach (var goal in physicalLab.goalZones)
                if (goal != null) SetRenderersVisible(goal.goalZone, false);
            foreach (var marker in contactDriver.contactPointMarkers)
                SetRenderersVisible(marker, false);
            foreach (var line in contactDriver.contactNormalLines)
                if (line) line.forceRenderingOff = true;
            if (supportSurfaceCollider)
                SetRenderersVisible(supportSurfaceCollider.transform.parent, false);
            SetRenderersVisible(contactDriver.handSamplers[1].skinRenderer, false);

            _targetRenderers = physicalLab.targets
                .Select(target => target.GetComponentsInChildren<Renderer>(true)).ToArray();
            taskCamera.orthographic = true;
            taskCamera.nearClipPlane = 0.02f;
            taskCamera.farClipPlane = 8f;
            taskCamera.clearFlags = CameraClearFlags.SolidColor;
            taskCamera.backgroundColor = new Color(0.076f, 0.11f, 0.16f);
            var fill = taskCamera.gameObject.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.24f;
        }

        static void SetRenderersVisible(Component root, bool visible)
        {
            if (!root) return;
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                renderer.forceRenderingOff = !visible;
        }

        void ConfigureTaskTarget()
        {
            if (!_sphere) return;
            if (_sphereRenderer && pinchBallMaterial)
                _sphereRenderer.sharedMaterial = IsCalibratedSphereTranslation
                    ? pinchBallMaterial : _originalSphereMaterial;
            float radius = IsCalibratedSphereTranslation ? PinchSphereRadiusM : _originalSphereRadiusM;
            if (Mathf.Approximately(_sphere.sphereRadiusM, radius)) return;
            _sphere.sphereRadiusM = radius;
            _sphere.sceneCollider.transform.localScale =
                _originalSphereScale * (radius / _originalSphereRadiusM);
            if (_sphereMarker)
                _sphereMarker.localPosition = IsCalibratedSphereTranslation
                    ? new Vector3(radius + 0.0015f, radius * 0.25f, 0f)
                    : _originalSphereMarkerPosition;
            Rigidbody body = Body(_sphere.objectId).body;
            body.ResetCenterOfMass();
            body.ResetInertiaTensor();
            Physics.SyncTransforms();
        }

        void AlignCalibratedSpherePinch(GraspGeometryTarget target,
            ElenaSkinContactSampler sampler, int contactMask, float desiredSignedDistanceM,
            float stageProgress)
        {
            Transform palm = sampler.PalmReference;
            // Approach along the thumb edge. The extra lateral clearance keeps
            // the object out of the palm during the initial alignment.
            float approach = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.26f, 0.76f, stageProgress));
            Vector3 ballCenterPalm = PinchSphereCenterPalmM + Vector3.left *
                (PinchApproachClearanceM * (1f - approach));
            Vector3 observedCenter = palm.position + palm.rotation * ballCenterPalm;
            Vector3 error = target.transform.position - observedCenter;
            Vector3 correction = Vector3.ClampMagnitude(error * AcquisitionCorrectionGain,
                MaxAcquisitionCorrectionM);
            _trackedWrist[0].position += _pinchTrackingOrigin.InverseTransformVector(correction);

            if (approach < 0.99f || error.sqrMagnitude > 0.000004f)
            {
                _acquisitionSurfaceReadyFrames = 0;
                _acquisitionGateReason = "aligning_calibrated_pinch";
                return;
            }
            bool hasSkin = sampler.TrySampleAllSurfacesNearSignedDistance(target,
                desiredSignedDistanceM, out ElenaSkinContactSampler.SkinSample[] samples);
            UpdateAcquisitionSurfaceReadiness(target, samples, hasSkin, contactMask);
        }

        void PrepareCalibratedSpherePinch()
        {
            var pair = contactDriver.inputRouter.controllerPair;
            if (!pair || !pair.leftWrist)
                throw new InvalidOperationException("Sphere translation requires the routed left wrist.");
            _pinchTrackingOrigin = pair.trackingOrigin ? pair.trackingOrigin : pair.transform.parent;
            if (!_pinchTrackingOrigin)
                throw new InvalidOperationException("Sphere translation requires a tracking origin.");

            Transform wrist = pair.leftWrist.transform;
            Transform palm = contactDriver.handSamplers[0].PalmReference;
            Quaternion wristFromWorld = Quaternion.Inverse(wrist.rotation);
            Quaternion palmFromWrist = wristFromWorld * palm.rotation;
            Vector3 palmOffsetInWristM = wristFromWorld * (palm.position - wrist.position);

            // Away poses may carry the palm rotation from the previous replay.
            // A replay sample specifies the wrist, so solve the desired palm
            // orientation through the actual rig instead of feeding it back.
            Quaternion palmRotation = _pinchTrackingOrigin.rotation;
            Quaternion wristRotation = palmRotation * Quaternion.Inverse(palmFromWrist);
            Vector3 clearCenter = PinchSphereCenterPalmM + Vector3.left * PinchApproachClearanceM;
            Vector3 palmPosition = _sphere.transform.position - palmRotation * clearCenter;
            Vector3 wristPosition = palmPosition - wristRotation * palmOffsetInWristM;
            _trackedWrist[0] = new Pose(_pinchTrackingOrigin.InverseTransformPoint(wristPosition),
                Quaternion.Inverse(_pinchTrackingOrigin.rotation) * wristRotation);
            _awayTrackedWrist[0] = _trackedWrist[0];
            contactDriver.SetReplayContactEligibilityMask(FingerContactHand.Left, 0);
            contactDriver.SetReplayContactEligibilityMask(FingerContactHand.Right, 0);
            contactDriver.SetReplayHandPose(FingerContactHand.Left, _trackedWrist[0]);
            _sourceTimestampS += Mathf.Max(0.001f, replaySourceStepS);
            contactDriver.StepReplay(SelectedScenario.ToString(), "sphere_ready",
                ContactGraspReplayLayout.Separated, _sourceTimestampS, 1, 1, running: true);
        }

        bool CheckSphereStage(Stage stage, bool hasBinding, bool stageEnded)
        {
            bool held = hasBinding && _lastActiveMask == stage.FingerMask;
            if (stage.Action == StageAction.Acquire && stageEnded && !held)
                _pinchTaskFailure = "拇指和食指未能捏住球";
            else if (stage.Action == StageAction.Reference && stageEnded && (!_referenceValid || !held))
                _pinchTaskFailure = "两指捏持还没稳定";
            else if ((stage.Action == StageAction.ManipulateTranslation || stage.Action == StageAction.Settle) && !hasBinding)
                _pinchTaskFailure = "两指捏持中断";
            else if (stage.Action == StageAction.ManipulateTranslation && stageEnded &&
                !_records.Any(record => record.manipulation_counted))
                _pinchTaskFailure = "未记录到有效拨动";

            if (string.IsNullOrEmpty(_pinchTaskFailure)) return true;
            executor.ReleaseAll();
            CompleteScenario();
            return false;
        }

        void FrameTaskCamera()
        {
            if (!taskCamera || _targetRenderers == null || _stages.Length == 0) return;

            var target = Target(_stages[0].Shape);
            for (int i = 0; i < physicalLab.targets.Length; i++)
                foreach (Renderer renderer in _targetRenderers[i])
                    renderer.forceRenderingOff = physicalLab.targets[i] != target ||
                        (IsCalibratedSphereTranslation && renderer.transform == _sphereMarker);

            Vector3 offset = IsCalibratedSphereTranslation
                ? new Vector3(1f, 0.10f, 0.13f)
                : new Vector3(-0.42f, 0.12f, -1f);
            Quaternion orientation = Quaternion.LookRotation(-offset, Vector3.up);
            float cameraSizeM = IsCalibratedSphereTranslation ? 0.21f :
                Mathf.Max(0.25f, target.DimensionsM.magnitude * 0.48f);
            Vector3 center = target.transform.position - Vector3.up * 0.087f
                - orientation * Vector3.right * (cameraSizeM * 0.54f);
            taskCamera.orthographicSize = cameraSizeM;
            taskCamera.transform.SetPositionAndRotation(center + offset, orientation);
        }

        void OnGUI()
        {
            if (!_initialized || !taskCamera) return;
            EnsureTaskStyles();
            TraceRecord last = _records.Count == 0 ? null : _records[_records.Count - 1];
            TraceRecord measurement = last?.phase == "sphere_release"
                ? _records.LastOrDefault(record => record.phase == "sphere_settle" && record.has_owner)
                : last;
            bool measuring = measurement != null && _initialObjectPalmValid && measurement.constraint_active &&
                string.IsNullOrEmpty(_pinchTaskFailure);
            if (IsCalibratedSphereTranslation && measuring)
                DrawSphereGuide(measurement, last == measurement);

            float width = Mathf.Clamp(Screen.width * 0.31f, 225f, 455f);
            bool wide = Screen.width >= Screen.height * 1.6f;
            float left = wide ? Mathf.Max(16f, Screen.width * 0.40f - width) : 16f;
            float top = wide ? Screen.height * 0.24f : 16f;
            GUILayout.BeginArea(new Rect(left, top, width, 306f), GUI.skin.box);
            GUILayout.Label(IsCalibratedSphereTranslation ? "固定手腕拨球" : "掌内操控回放", _taskTitleStyle);
            if (IsCalibratedSphereTranslation)
                GUILayout.Label("用左手拇指和食指捏住橙球。手腕停住，两指把球向右拨离虚线。",
                    _taskCopyStyle);

            GUILayout.Space(8);
            GUILayout.Label(TaskPhaseLabel(last), _taskStateStyle);
            if (measuring)
            {
                float distanceMm = measurement.relative_displacement_norm_m * 1000f;
                float wristMm = measurement.wrist_translation_from_reference_m * 1000f;
                GUILayout.Label($"掌内位移 {distanceMm:F1} mm    手腕位移 {wristMm:F1} mm",
                    _taskCopyStyle);
                if (IsCalibratedSphereTranslation) DrawDisplacementScale(distanceMm);
            }
            else if (last == null)
                GUILayout.Label("按「播放」观察对准、捏住、拨球和保持。", _taskCopyStyle);

            GUILayout.Space(10);
            GUILayout.BeginHorizontal();
            string playLabel = autoRun ? "暂停" : _autoComplete ? "重播" : last == null ? "播放" : "继续";
            if (GUILayout.Button(playLabel, GUILayout.Height(34)))
            {
                if (autoRun) StopAutoDemo();
                else ResumeAutoDemo();
            }
            bool previousEnabled = GUI.enabled;
            GUI.enabled &= !_autoComplete;
            if (GUILayout.Button("单步", GUILayout.Height(34))) StepDemo();
            GUI.enabled = previousEnabled;
            if (GUILayout.Button("重置", GUILayout.Height(34)))
            {
                StopAutoDemo();
                ResetLab();
            }
            GUILayout.EndHorizontal();
            GUILayout.Label("Unity 模拟回放", _taskCopyStyle);
            GUILayout.EndArea();
        }

        string TaskPhaseLabel(TraceRecord last)
        {
            if (last == null) return "准备";
            if (!string.IsNullOrEmpty(_pinchTaskFailure)) return _pinchTaskFailure;
            if (_autoComplete)
            {
                if (IsCalibratedSphereTranslation) return "拨球完成，已松手";
                return _records.Any(record => record.manipulation_counted) ? "回放结束" : "回放结束 · 未记录到有效掌内操控";
            }
            if (!IsCalibratedSphereTranslation) return last.phase;
            switch (last.phase)
            {
                case "sphere_acquire": return last.has_owner ? "建立拇指与食指接触" : "对准小球";
                case "sphere_reference":
                case "sphere_zero_finger_motion": return last.has_owner ? "捏住小球，固定手腕" : "等待有效捏持";
                case "sphere_finger_translation": return "食指弯曲，拇指配合拨球";
                case "sphere_settle": return "保持小球的新位置";
                case "sphere_release": return "松开两指";
                default: return "准备";
            }
        }

        void EnsureTaskStyles()
        {
            if (_taskTitleStyle != null) return;
            _taskTitleStyle = new GUIStyle(GUI.skin.label) { fontSize = 27, fontStyle = FontStyle.Bold };
            _taskCopyStyle = new GUIStyle(GUI.skin.label) { fontSize = 17, wordWrap = true };
            _taskStateStyle = new GUIStyle(_taskCopyStyle) { fontSize = 20, fontStyle = FontStyle.Bold };
            _taskMarkerStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
        }

        void DrawDisplacementScale(float distanceMm)
        {
            Rect area = GUILayoutUtility.GetRect(160f, 36f);
            if (Event.current.type != EventType.Repaint) return;
            const float maxMm = 10f;
            float left = area.x + 6f;
            float right = area.xMax - 42f;
            float y = area.y + 9f;
            DrawLine(new Vector2(left, y), new Vector2(right, y),
                new Color(0.30f, 0.36f, 0.42f), 3f);
            float current = Mathf.Lerp(left, right, Mathf.Clamp01(distanceMm / maxMm));
            DrawLine(new Vector2(left, y), new Vector2(current, y), MovingMarkerColor, 4f);
            DrawLine(new Vector2(left, y - 5f), new Vector2(left, y + 5f), StartMarkerColor, 2f);
            DrawLine(new Vector2(current, y - 5f), new Vector2(current, y + 5f), MovingMarkerColor, 3f);
            GUI.Label(new Rect(left - 4f, y + 4f, 55f, 24f), "起点", _taskCopyStyle);
            GUI.Label(new Rect(right - 10f, y + 4f, 65f, 24f), "10 mm", _taskCopyStyle);
        }

        void DrawSphereGuide(TraceRecord row, bool showFingers)
        {
            if (Event.current.type != EventType.Repaint) return;
            Vector3 startWorld = row.palm_world_position_m +
                row.palm_world_rotation_xyzw * row.initial_palm_relative_position_m;
            if (!ProjectOnGameView(startWorld, out Vector2 start) ||
                !ProjectOnGameView(row.object_world_position_m, out Vector2 current))
                return;

            float radiusPx = _sphere.sphereRadiusM * taskCamera.pixelHeight / (2f * taskCamera.orthographicSize);
            DrawStartOutline(start, radiusPx);
            Vector2 offset = Vector2.down * (radiusPx + 22f);
            // GUI uses a top-left origin. Put the guide above the sphere, clear
            // of the lower contact point and the forearm.
            Vector2 anchor = start + offset;
            Vector2 marker = current + offset;
            DrawLine(anchor - Vector2.up * 7f, anchor + Vector2.up * 7f, StartMarkerColor, 3f);
            DrawMarkerLabel(new Rect(anchor.x - 40f, anchor.y - 37f, 96f, 26f),
                "起点轮廓", StartMarkerColor);
            Vector2 delta = marker - anchor;
            if (delta.sqrMagnitude > 9f)
            {
                DrawLine(anchor, marker, MovingMarkerColor, 3f);
                Vector2 back = -delta.normalized;
                Vector2 tangent = new Vector2(-back.y, back.x);
                DrawLine(marker, marker + 7f * back + 4f * tangent, MovingMarkerColor, 3f);
                DrawLine(marker, marker + 7f * back - 4f * tangent, MovingMarkerColor, 3f);
                DrawMarkerLabel(new Rect(marker.x + 12f, marker.y - 12f, 92f, 26f),
                    "拨动方向", MovingMarkerColor);
            }

            if (!showFingers || !row.geometry_validity || row.active_hand_surface_world_positions_m.Length != 2)
                return;
            float labelX = current.x + radiusPx + 22f;
            DrawFingerMarker(row.active_hand_surface_world_positions_m[0], "拇指", labelX, 26f);
            DrawFingerMarker(row.active_hand_surface_world_positions_m[1], "食指", labelX, -14f);
        }

        static void DrawStartOutline(Vector2 center, float radius)
        {
            const int dashCount = 24;
            float sweep = 2f * Mathf.PI / dashCount;
            Color border = new Color(0.07f, 0.12f, 0.15f, 0.9f);
            for (int i = 0; i < dashCount; i++)
            {
                float start = i * sweep;
                float end = start + sweep * 0.62f;
                Vector2 from = center + radius * new Vector2(Mathf.Cos(start), Mathf.Sin(start));
                Vector2 to = center + radius * new Vector2(Mathf.Cos(end), Mathf.Sin(end));
                DrawLine(from, to, border, 5f);
                DrawLine(from, to, StartMarkerColor, 2.5f);
            }
        }

        void DrawFingerMarker(Vector3 world, string label, float labelX, float verticalOffset)
        {
            if (!ProjectOnGameView(world, out Vector2 point)) return;
            Vector2 labelStart = new Vector2(labelX, point.y + verticalOffset);
            DrawLine(point, labelStart, new Color(0.07f, 0.12f, 0.15f, 0.9f), 4f);
            DrawLine(point, labelStart, MovingMarkerColor, 2f);
            DrawLine(point - Vector2.right * 3f, point + Vector2.right * 3f, MovingMarkerColor, 3f);
            DrawMarkerLabel(new Rect(labelStart.x + 3f, labelStart.y - 12f, 65f, 25f),
                label, MovingMarkerColor);
        }

        void DrawMarkerLabel(Rect bounds, string label, Color color)
        {
            Color previous = GUI.contentColor;
            GUI.contentColor = color;
            GUI.Label(bounds, label, _taskMarkerStyle);
            GUI.contentColor = previous;
        }

        bool ProjectOnGameView(Vector3 world, out Vector2 point)
        {
            Vector3 projected = taskCamera.WorldToScreenPoint(world);
            point = new Vector2(projected.x, Screen.height - projected.y);
            return projected.z > 0f && taskCamera.pixelRect.Contains(new Vector2(projected.x, projected.y));
        }

        static void DrawLine(Vector2 start, Vector2 end, Color color, float thickness)
        {
            Vector2 offset = end - start;
            if (offset.sqrMagnitude < 0.01f) return;
            Matrix4x4 matrix = GUI.matrix;
            Color previous = GUI.color;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg, start);
            GUI.color = color;
            GUI.DrawTexture(new Rect(start.x, start.y - thickness * 0.5f, offset.magnitude, thickness),
                Texture2D.whiteTexture);
            GUI.color = previous;
            GUI.matrix = matrix;
        }
    }
}
