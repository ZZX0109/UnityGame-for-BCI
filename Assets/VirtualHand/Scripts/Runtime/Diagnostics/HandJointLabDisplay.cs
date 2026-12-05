using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Diagnostics
{
    /// <summary>
    /// Immediate-mode presentation layer for the joint freedom lab. It exposes
    /// the accepted 20-control contract for both hands without introducing a
    /// second driver or control mapping. Every slider and preset delegates to
    /// <see cref="HandJointLab"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HandJointLabDisplay : MonoBehaviour
    {
        public HandJointLab lab;
        public HandJointLabOrbitCamera orbitCamera;
        public bool autoSweep;
        public float sweepSecondsPerChannel = 0.8f;

        // GLM-H02-108: user-authored pose sequence capture and replay.
        HandJointPoseSequence _sequence = new HandJointPoseSequence();
        HandJointPoseSequenceRunner _sequenceRunner;
        float _captureClock;
        bool _capturing;
        string _lastLoadedPath;

        private string _status = "Initializing joint lab...";
        private int _selectedControl;
        private HandSide _selectedSide = HandSide.Left;
        private float _sweepClock;
        private int _sweepChannel;
        private GUIStyle _titleStyle;
        private GUIStyle _sectionStyle;
        private GUIStyle _statusStyle;
        private GUIStyle _controlStyle;
        private GUIStyle _valueStyle;

        public string Status => _status;

        private void Start()
        {
            if (lab == null) lab = GetComponent<HandJointLab>();
            if (lab == null)
            {
                _status = "HandJointLab reference is missing.";
                enabled = false;
                return;
            }

            try
            {
                if (!lab.IsBound) lab.Bind();
                ApplyPreset(JointDemoPreset.Rest);
                _status = "Ready - 20 controls per hand / 40 total";
            }
            catch (Exception exception)
            {
                _status = "Bind failed: " + exception.Message;
                Debug.LogException(exception, this);
                enabled = false;
            }
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.Alpha1)) ApplyPreset(JointDemoPreset.Rest);
            if (Input.GetKeyDown(KeyCode.Alpha2)) ApplyPreset(JointDemoPreset.Fist);
            if (Input.GetKeyDown(KeyCode.Alpha3)) ApplyPreset(JointDemoPreset.Pinch);
            if (Input.GetKeyDown(KeyCode.Alpha4)) ApplyPreset(JointDemoPreset.Point);
            if (Input.GetKeyDown(KeyCode.Alpha5)) ApplyPreset(JointDemoPreset.Keyboard);
            if (Input.GetKeyDown(KeyCode.S)) autoSweep = !autoSweep;

            // GLM-H02-108: MANUAL capture clock — while capturing, the
            // elapsed unscaled time drives keyframe timestamps.
            if (_capturing) _captureClock += Time.unscaledDeltaTime;

            if (!autoSweep || lab == null || !lab.IsBound) return;
            _sweepClock += Time.unscaledDeltaTime;
            float duration = Mathf.Max(0.2f, sweepSecondsPerChannel);
            int next = Mathf.FloorToInt(_sweepClock / duration) % HandJointLab.FlexionChannelCount;
            float phase = (_sweepClock % duration) / duration;
            float value = 0.5f - 0.5f * Mathf.Cos(phase * Mathf.PI * 2f);
            if (next != _sweepChannel)
            {
                lab.SetFlexionControl(HandSide.Left, _sweepChannel, 0f);
                lab.SetFlexionControl(HandSide.Right, _sweepChannel, 0f);
                _sweepChannel = next;
            }
            lab.SetFlexionControl(HandSide.Left, _sweepChannel, value);
            lab.SetFlexionControl(HandSide.Right, _sweepChannel, value);
            _selectedSide = HandSide.Left;
            _selectedControl = HandJointLab.FlexionControlIndices[_sweepChannel];
            _status = $"Auto sweep {HandJointLab.ControlLabels[_selectedControl]}  {value:0.00}";
        }

        public void ApplyPreset(JointDemoPreset preset)
        {
            if (lab == null || !lab.IsBound) return;
            float[] pose = JointDemoPoses.Build(preset);
            lab.ApplyPose(HandSide.Left, pose);
            lab.ApplyPose(HandSide.Right, pose);
            autoSweep = false;
            _status = $"Preset: {preset} / manual synthetic pose";
        }

        // ---- GLM-H02-108: sequence capture / save / load / replay --------

        /// <summary>Starts the MANUAL capture clock (keyframes are appended
        /// through <see cref="CaptureKeyframeNow"/>).</summary>
        public void StartCapture()
        {
            if (lab == null || !lab.IsBound) return;
            _sequence = new HandJointPoseSequence();
            _sequence.SetSource(PoseSequenceSource.Manual);
            _captureClock = 0f;
            _capturing = true;
            autoSweep = false;
            _status = "MANUAL capture started - pose the hands and add keyframes";
        }

        /// <summary>Appends the lab's CURRENT bilateral pose as a keyframe at
        /// the capture clock's current time.</summary>
        public void CaptureKeyframeNow()
        {
            if (lab == null || !lab.IsBound || !_capturing) return;
            EnsureRunner().CaptureCurrentPose(_sequence, _captureClock, lab);
        }

        /// <summary>Stops the capture clock (frames captured so far stay).</summary>
        public void StopCapture()
        {
            if (!_capturing) return;
            _capturing = false;
            _status = "MANUAL capture stopped - " + _sequence.keyframes.Count + " keyframe(s)";
        }

        /// <summary>Saves the sequence JSON next to the evidence folder.</summary>
        public string SaveSequence()
        {
            try
            {
                string path = DefaultSequencePath();
                System.IO.File.WriteAllText(path, _sequence.SaveJson());
                _lastLoadedPath = path;
                _status = "saved " + System.IO.Path.GetFileName(path) +
                    " (" + _sequence.keyframes.Count + " keyframes)";
                return path;
            }
            catch (Exception exception)
            {
                _status = "Save failed: " + exception.Message;
                return null;
            }
        }

        /// <summary>Loads the last saved/loaded path (or the default) and
        /// validates it — malformed sequences are typed refusals.</summary>
        public void LoadSequence()
        {
            try
            {
                string path = _lastLoadedPath ?? DefaultSequencePath();
                string json = System.IO.File.ReadAllText(path);
                _sequence = HandJointPoseSequence.LoadJson(json);
                _sequence.SetSource(PoseSequenceSource.Replay);
                _status = "loaded " + System.IO.Path.GetFileName(path) +
                    " (" + _sequence.keyframes.Count + " keyframes, source " + _sequence.source + ")";
            }
            catch (Exception exception)
            {
                _status = "Load failed: " + exception.Message;
            }
        }

        /// <summary>Starts continuous replay through the lab's ApplyPose.</summary>
        public void PlaySequence()
        {
            if (lab == null || !lab.IsBound || _sequence.keyframes.Count == 0)
            {
                _status = "nothing to replay - capture or load a sequence first";
                return;
            }
            autoSweep = false;
            _capturing = false;
            EnsureRunner().Play(_sequence, lab);
            _status = "REPLAY running (" + _sequence.Source + ")";
        }

        /// <summary>Stops replay; the lab holds the last valid frame.</summary>
        public void StopSequence()
        {
            if (_sequenceRunner != null) _sequenceRunner.Stop();
            _status = _sequenceRunner != null ? _sequenceRunner.Status : "stopped";
        }

        string DefaultSequencePath()
        {
            return System.IO.Path.Combine(
                Application.dataPath, "..", "evidence", "GLM-H02-108",
                "user-pose-sequence.json");
        }

        HandJointPoseSequenceRunner EnsureRunner()
        {
            if (_sequenceRunner == null)
                _sequenceRunner = GetComponent<HandJointPoseSequenceRunner>()
                    ?? gameObject.AddComponent<HandJointPoseSequenceRunner>();
            return _sequenceRunner;
        }

        private void OnGUI()
        {
            EnsureStyles();
            const float margin = 12f;
            float headerHeight = 88f;
            float panelGap = 10f;
            float panelWidth = Mathf.Max(360f, (Screen.width - margin * 2f - panelGap) * 0.5f);
            float panelHeight = Mathf.Max(450f, Screen.height - headerHeight - margin * 2f);

            GUI.Box(new Rect(margin, margin, Screen.width - margin * 2f, headerHeight), GUIContent.none);
            GUILayout.BeginArea(new Rect(margin + 12f, margin + 8f, Screen.width - 2f * margin - 24f, headerHeight - 12f));
            GUILayout.BeginHorizontal();
            GUILayout.Label("NEURALIFE  |  Bimanual Joint Freedom Lab", _titleStyle, GUILayout.Width(360f));
            DrawPresetButton("1 Rest", JointDemoPreset.Rest);
            DrawPresetButton("2 Fist", JointDemoPreset.Fist);
            DrawPresetButton("3 Pinch", JointDemoPreset.Pinch);
            DrawPresetButton("4 Point", JointDemoPreset.Point);
            DrawPresetButton("5 Keyboard", JointDemoPreset.Keyboard);
            bool nextSweep = GUILayout.Toggle(autoSweep, "S Auto Sweep", GUILayout.Width(110f));
            if (nextSweep != autoSweep)
            {
                autoSweep = nextSweep;
                _sweepClock = 0f;
                _status = autoSweep ? "Auto sweep started" : "Auto sweep stopped";
            }
            // GLM-H02-108: user pose sequence controls (record/save/load/
            // play/stop) — every action delegates to the lab or the runner,
            // never to a second writer.
            if (GUILayout.Button("Rec", GUILayout.Width(40f))) StartCapture();
            if (GUILayout.Button("+Key", GUILayout.Width(46f))) CaptureKeyframeNow();
            if (GUILayout.Button("Save", GUILayout.Width(46f))) SaveSequence();
            if (GUILayout.Button("Load", GUILayout.Width(46f))) LoadSequence();
            if (GUILayout.Button("Play", GUILayout.Width(46f))) PlaySequence();
            if (GUILayout.Button("Stop", GUILayout.Width(46f))) StopSequence();
            if (orbitCamera != null)
                orbitCamera.autoOrbit = GUILayout.Toggle(orbitCamera.autoOrbit, "Auto Orbit", GUILayout.Width(95f));
            GUILayout.EndHorizontal();
            GUILayout.Label(_status + "    |    drag: orbit  wheel: zoom  R: reset camera", _statusStyle);
            GUILayout.EndArea();

            DrawHandPanel(HandSide.Left,
                new Rect(margin, margin + headerHeight + panelGap, panelWidth, panelHeight));
            DrawHandPanel(HandSide.Right,
                new Rect(margin + panelWidth + panelGap, margin + headerHeight + panelGap, panelWidth, panelHeight));
        }

        private void DrawPresetButton(string label, JointDemoPreset preset)
        {
            if (GUILayout.Button(label, GUILayout.Width(78f))) ApplyPreset(preset);
        }

        private void DrawHandPanel(HandSide side, Rect rect)
        {
            GUI.Box(rect, GUIContent.none);
            GUILayout.BeginArea(new Rect(rect.x + 10f, rect.y + 8f, rect.width - 20f, rect.height - 16f));
            GUILayout.Label(side == HandSide.Left ? "LEFT HAND - 20 channels" : "RIGHT HAND - 20 channels", _sectionStyle);
            GUILayout.BeginHorizontal();
            float columnWidth = (rect.width - 28f) * 0.5f;
            DrawControlColumn(side, 0, 10, columnWidth);
            DrawControlColumn(side, 10, 20, columnWidth);
            GUILayout.EndHorizontal();

            if (_selectedSide == side)
            {
                // GLM-H02-107: signed axis-angle readout for observation
                // channels; the flexion API readout is unchanged.
                if (HandJointLab.TryGetFlexionChannel(_selectedControl, out int flexion))
                {
                    DrivenJointReading reading = lab.ReadDrivenJoint(side, flexion);
                    GUILayout.Space(4f);
                    GUILayout.Label(reading.Valid
                        ? $"Observed: {reading.BonePath}   {reading.DeltaDeg:0.0} deg"
                        : "Observed bone unavailable", _statusStyle);
                    GUILayout.Label($"Coupled movers: {lab.GetCoupledPaths(side, flexion).Count}", _statusStyle);
                }
                else
                {
                    int obsChannel = ObservationSlotOf(_selectedControl);
                    if (obsChannel >= 0)
                    {
                        var signed = lab.ReadSignedJoint(side, obsChannel, SignedReferenceAxis(side, obsChannel));
                        GUILayout.Space(4f);
                        GUILayout.Label(signed.Valid
                            ? $"Observed (signed): {signed.BonePath}   {signed.SignedDeltaDeg:0.0} deg"
                            : "Observed bone unavailable", _statusStyle);
                        GUILayout.Label(signed.SignResolvable
                            ? $"axis ({signed.DeltaAxis.x:F2},{signed.DeltaAxis.y:F2},{signed.DeltaAxis.z:F2})"
                            : $"no direction: {signed.SignNote}", _statusStyle);
                        GUILayout.Label($"Coupled movers: {lab.GetObservationCoupledPaths(side, obsChannel).Count}", _statusStyle);
                    }
                }
            }
            GUILayout.EndArea();
        }

        /// <summary>
        /// GLM-H02-107: the bone-local reference axis for the signed angle —
        /// the display convention pins flexion-plane bones on their local X
        /// (the anatomical flexion axis) so positive/negative directions are
        /// stable across runs.
        /// </summary>
        private static Vector3 SignedReferenceAxis(HandSide side, int obsChannel)
        {
            return Vector3.right; // bone-local X in the rest frame
        }

        private static int ObservationSlotOf(int controlIndex)
        {
            for (int i = 0; i < HandJointLab.ObservationControlIndices.Length; i++)
                if (HandJointLab.ObservationControlIndices[i] == controlIndex)
                    return i;
            return -1;
        }

        private void DrawControlColumn(HandSide side, int start, int end, float width)
        {
            GUILayout.BeginVertical(GUILayout.Width(width));
            for (int control = start; control < end; control++)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(HandJointLab.ControlLabels[control], _controlStyle,
                    GUILayout.Width(132f), GUILayout.Height(24f)))
                {
                    _selectedSide = side;
                    _selectedControl = control;
                }
                float current = lab.GetControl(side, control);
                float next = GUILayout.HorizontalSlider(current, 0f, 1f, GUILayout.MinWidth(90f));
                GUILayout.Label(current.ToString("0.00"), _valueStyle, GUILayout.Width(42f));
                if (!Mathf.Approximately(current, next))
                {
                    lab.SetControl(side, control, next);
                    _selectedSide = side;
                    _selectedControl = control;
                    autoSweep = false;
                    _status = $"Manual: {side} / {HandJointLab.ControlLabels[control]}";
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
        }

        private void EnsureStyles()
        {
            if (_titleStyle != null) return;
            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.72f, 0.9f, 1f) },
            };
            _sectionStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                normal = { textColor = Color.white },
            };
            _statusStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                wordWrap = false,
                normal = { textColor = new Color(0.82f, 0.86f, 0.92f) },
            };
            _controlStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                alignment = TextAnchor.MiddleLeft,
            };
            _valueStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                alignment = TextAnchor.MiddleRight,
            };
        }
    }

    public enum JointDemoPreset
    {
        Rest,
        Fist,
        Pinch,
        Point,
        Keyboard,
    }

    /// <summary>Deterministic, synthetic display poses over the frozen 20 controls.</summary>
    public static class JointDemoPoses
    {
        public static float[] Build(JointDemoPreset preset)
        {
            var pose = new float[HandJointLab.ControlChannelCount];
            pose[3] = pose[7] = pose[11] = pose[15] = pose[19] = HandJointLab.NeutralSpread;
            switch (preset)
            {
                case JointDemoPreset.Fist:
                    SetFingerFlexion(pose, 0, 1f, 1f, 1f);
                    for (int finger = 1; finger < 5; finger++) SetFingerFlexion(pose, finger, 1f, 1f, 1f);
                    pose[3] = 0.75f;
                    break;
                case JointDemoPreset.Pinch:
                    SetFingerFlexion(pose, 0, 0.75f, 0.65f, 0.45f);
                    SetFingerFlexion(pose, 1, 0.65f, 0.55f, 0.35f);
                    for (int finger = 2; finger < 5; finger++) SetFingerFlexion(pose, finger, 0.15f, 0.1f, 0.05f);
                    pose[3] = 0.9f;
                    break;
                case JointDemoPreset.Point:
                    SetFingerFlexion(pose, 0, 0.45f, 0.35f, 0.25f);
                    SetFingerFlexion(pose, 1, 0f, 0f, 0f);
                    for (int finger = 2; finger < 5; finger++) SetFingerFlexion(pose, finger, 1f, 1f, 1f);
                    pose[3] = 0.65f;
                    break;
                case JointDemoPreset.Keyboard:
                    SetFingerFlexion(pose, 0, 0.25f, 0.35f, 0.2f);
                    for (int finger = 1; finger < 5; finger++) SetFingerFlexion(pose, finger, 0.2f, 0.35f, 0.15f);
                    pose[3] = 0.7f;
                    pose[7] = 0.35f;
                    pose[11] = 0.47f;
                    pose[15] = 0.58f;
                    pose[19] = 0.72f;
                    break;
            }
            return pose;
        }

        private static void SetFingerFlexion(float[] pose, int finger, float mcp, float pip, float dip)
        {
            int offset = finger == 0 ? 0 : finger * 4;
            pose[offset] = mcp;
            pose[offset + 1] = pip;
            pose[offset + 2] = dip;
        }
    }
}
