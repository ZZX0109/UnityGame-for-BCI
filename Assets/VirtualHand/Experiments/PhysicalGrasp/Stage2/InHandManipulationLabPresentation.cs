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
        // Measured in the routed Elena palm frame with the thumb and index at 0.54.
        // These dimensions fit between the two distal pads and keep the palm clear.
        const float PinchSphereRadiusM = 0.045f;
        const float PinchApproachClearanceM = 0.14f;
        static readonly Vector3 PinchSphereCenterPalmM = new Vector3(-0.106f, 0.123f, 0.056f);
        const string PackagedTracePath =
            "Assets/VirtualHand/Experiments/InHandManipulation/InHandManipulationTrace.ndjson";

        GraspGeometryTarget _sphere;
        Transform _sphereMarker;
        float _originalSphereRadiusM;
        Vector3 _originalSphereScale;
        Vector3 _originalSphereMarkerPosition;
        readonly int[] _pinchVertices = new int[2];
        Renderer[][] _targetRenderers;
        GUIStyle _taskTitleStyle;
        GUIStyle _taskCopyStyle;
        GUIStyle _taskStateStyle;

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
            _trackedWrist[0].position += Vector3.ClampMagnitude(
                error * AcquisitionCorrectionGain, MaxAcquisitionCorrectionM);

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
            Transform palm = contactDriver.handSamplers[0].PalmReference;
            Vector3 clearCenter = PinchSphereCenterPalmM + Vector3.left * PinchApproachClearanceM;
            _trackedWrist[0].position += _sphere.transform.position - (palm.position + palm.rotation * clearCenter);
            _awayTrackedWrist[0] = _trackedWrist[0];
            contactDriver.SetReplayContactEligibilityMask(FingerContactHand.Left, 0);
            contactDriver.SetReplayContactEligibilityMask(FingerContactHand.Right, 0);
            contactDriver.SetReplayHandPose(FingerContactHand.Left, _trackedWrist[0]);
            _sourceTimestampS += Mathf.Max(0.001f, replaySourceStepS);
            contactDriver.StepReplay(SelectedScenario.ToString(), "sphere_ready",
                ContactGraspReplayLayout.Separated, _sourceTimestampS, 1, 1, running: true);
        }

        void FrameTaskCamera()
        {
            if (!taskCamera || _targetRenderers == null || _stages.Length == 0) return;

            var target = Target(_stages[0].Shape);
            for (int i = 0; i < physicalLab.targets.Length; i++)
                foreach (Renderer renderer in _targetRenderers[i])
                    renderer.forceRenderingOff = physicalLab.targets[i] != target;

            Vector3 offset = new Vector3(-0.42f, 0.12f, -1f);
            Quaternion orientation = Quaternion.LookRotation(-offset, Vector3.up);
            float cameraSizeM = Mathf.Max(0.25f, target.DimensionsM.magnitude * 0.48f);
            Vector3 center = target.transform.position - Vector3.up * 0.1f
                - orientation * Vector3.right * (cameraSizeM * 0.54f);
            taskCamera.orthographicSize = cameraSizeM;
            taskCamera.transform.SetPositionAndRotation(center + offset, orientation);
        }

        void OnGUI()
        {
            if (!_initialized || !taskCamera) return;
            EnsureTaskStyles();
            float width = Mathf.Clamp(Screen.width * 0.36f, 225f, 390f);
            GUILayout.BeginArea(new Rect(16f, 16f, width, 251f), GUI.skin.box);
            GUILayout.Label(IsCalibratedSphereTranslation ? "单手掌内平移" : "掌内操控回放", _taskTitleStyle);
            if (IsCalibratedSphereTranslation)
                GUILayout.Label("观察左手拇指和食指怎样移动小球。回放把手腕保持在同一位置。",
                    _taskCopyStyle);

            TraceRecord last = _records.Count == 0 ? null : _records[_records.Count - 1];
            GUILayout.Space(8);
            GUILayout.Label(TaskPhaseLabel(last), _taskStateStyle);
            TraceRecord measurement = last?.phase == "sphere_release"
                ? _records.LastOrDefault(record => record.phase == "sphere_settle" && record.has_owner)
                : last;
            if (measurement != null && _initialObjectPalmValid && measurement.constraint_active)
            {
                string targetName = IsCalibratedSphereTranslation ? "小球" : "物体";
                GUILayout.Label($"{targetName}相对掌心位移  {measurement.relative_displacement_norm_m * 1000f:F1} mm",
                    _taskCopyStyle);
                GUILayout.Label($"手腕位移  {measurement.wrist_translation_from_reference_m * 1000f:F1} mm",
                    _taskCopyStyle);
            }
            else if (last == null)
                GUILayout.Label("按「播放」，从对准小球开始。", _taskCopyStyle);

            GUILayout.Space(10);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(autoRun ? "暂停" : _autoComplete ? "重播" : "播放", GUILayout.Height(34)))
            {
                if (autoRun) StopAutoDemo();
                else ResumeAutoDemo();
            }
            if (GUILayout.Button("单步", GUILayout.Height(34))) StepDemo();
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
            if (_autoComplete)
                return _records.Any(record => record.manipulation_counted) ? "回放结束" : "回放结束 · 未记录到有效掌内操控";
            if (!IsCalibratedSphereTranslation) return last.phase;
            switch (last.phase)
            {
                case "sphere_acquire": return last.has_owner ? "建立拇指与食指接触" : "对准小球";
                case "sphere_reference":
                case "sphere_zero_finger_motion": return last.has_owner ? "捏住小球，固定手腕" : "等待有效捏持";
                case "sphere_finger_translation": return last.has_owner ? "手指移动小球" : "捏持已中断";
                case "sphere_settle": return last.has_owner ? "保持" : "捏持已中断";
                case "sphere_release": return "松手";
                default: return "准备";
            }
        }

        void EnsureTaskStyles()
        {
            if (_taskTitleStyle != null) return;
            _taskTitleStyle = new GUIStyle(GUI.skin.label) { fontSize = 23, fontStyle = FontStyle.Bold };
            _taskCopyStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
            _taskStateStyle = new GUIStyle(_taskCopyStyle) { fontSize = 17, fontStyle = FontStyle.Bold };
        }
    }
}
