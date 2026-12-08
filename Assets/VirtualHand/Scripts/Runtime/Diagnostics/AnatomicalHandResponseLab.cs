using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Neuralife.VirtualHand;
using UnityEngine;

namespace Neuralife.VirtualHand.Diagnostics
{
    /// <summary>
    /// Interactive anatomical controls and response capture for the existing
    /// R20 demo chain. The lab submits source-tagged MANUAL frames through the
    /// existing Host -> Router -> Composer -> single HandRigDriver writer.
    /// Spatial wrist poses are consumed by the existing ControllerHandPair /
    /// FirstPersonWrist path. It never writes a bone or creates a second chain.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class AnatomicalHandResponseLab : MonoBehaviour
    {
        const string Schema = "neuralife.anatomical-hand.response.v3";
        const int RawMeshMagic = 0x48414C4E; // NLAH in little-endian byte order.
        const int RawMeshVersion = 1;
        const string ManualSourceId = "anatomical-hand-lab.manual";
        const int ControlChannelCount = 20;

        [SerializeField] bool showBoneAxes;
        [SerializeField] public bool readOnlyObserver;
        [SerializeField, Min(0.001f)] float boneAxisLengthMetres = 0.012f;
        [SerializeField, Min(1)] int maxDisplayedBones = 6;

        sealed class SideRig
        {
            public HandRigDriver Driver;
            public SkinnedMeshRenderer Renderer;
            public FirstPersonWrist Wrist;
            public Transform WristTrackingSpace;
            public Vector3 NeutralWristPositionM;
            public Quaternion NeutralWristRotation = Quaternion.identity;
            public BoneRef[] Bones;
            public Baseline Baseline;
            public SideCapture LastSample;
        }

        sealed class BoneRef
        {
            public string Path;
            public string Name;
            public Transform Transform;
        }

        sealed class Baseline
        {
            public Vector3[] Vertices;
            public int[] Triangles;
            public Dictionary<string, TransformPose> Bones;
            public string GeometrySha256;
        }

        struct TransformPose
        {
            public Quaternion LocalRotation;
            public Vector3 LocalPosition;
            public Vector3 LocalScale;
        }

        sealed class MeshSnapshot
        {
            public string Name;
            public string GeometrySha256;
            public Vector3[] Vertices;
            public int[] Triangles;
        }

        [Serializable]
        public sealed class CaptureBundle
        {
            public string schema;
            public string evidenceGrade;
            public string interpretationLimit;
            public string sampleId;
            public string role;
            public string capturedUtc;
            public string unityVersion;
            public SideCapture[] sides;
        }

        [Serializable]
        public sealed class SideCapture
        {
            public string side;
            public string modelName;
            public string license;
            public InputCapture input;
            public float[] appliedControls20;
            public bool appliedWristReadbackValid;
            public float[] appliedWristPositionM;
            public float[] appliedWristRotationXyzw;
            public BindingCapture[] channelBindings;
            public BoneCapture[] bones;
            public MeshCapture mesh;
            public string rawMeshFile;
            public string rawMeshSha256;
            [NonSerialized] public Vector3[] rawVertices;
            [NonSerialized] public int[] rawTriangles;
        }

        [Serializable]
        public sealed class InputCapture
        {
            public string selectedSource;
            public string selectedSourceId;
            public string controlMode;
            public bool hasManualSynergyInput;
            public int manualSynergyBasisRank;
            public bool manualSynergyBasisSynthetic;
            public string manualSynergyBasisSha256;
            public float[] manualSynergyCoefficients;
            public long epoch;
            public long revision;
            public long routedEpoch;
            public long routedRevision;
            public double timestampS;
            public long productionWrites;
            public float[] composedControls20;
            public bool hasWrist;
            public float[] wristPositionM;
            public float[] wristRotationXyzw;
            public string wristSource;
            public string wristSourceId;
            public long wristEpoch;
            public long wristRevision;
            public LaneCapture[] lanes;
        }

        [Serializable]
        public sealed class LaneCapture
        {
            public string source;
            public string sourceId;
            public int authority;
            public float sharedControlAuthority;
            public bool active;
            public bool routed;
            public long epoch;
            public long revision;
            public long routedEpoch;
            public long routedRevision;
            public double timestampS;
            public long acceptedFrames;
            public long rejectedFrames;
            public float[] controls20;
            public bool hasWrist;
            public float[] wristPositionM;
            public float[] wristRotationXyzw;
        }

        [Serializable]
        public sealed class BindingCapture
        {
            public int control;
            public string bonePath;
            public bool centered;
            public float influence;
        }

        [Serializable]
        public sealed class BoneCapture
        {
            public string path;
            public string name;
            public float[] localRotationXyzw;
            public float[] localPosition;
            public float[] localScale;
            public float angleFromBaselineDeg;
            public float localPositionDelta;
            public float localScaleDeltaMax;
        }

        [Serializable]
        public sealed class MeshCapture
        {
            public string meshName;
            public string coordinateFrame;
            public string geometrySha256;
            public int vertexCount;
            public int triangleCount;
            public int openBoundaryEdgeCount;
            public int openBoundaryVertexCount;
            public bool metricsValid;
            public string metricsFailure;
            public float displacementRmsM;
            public float displacementP95M;
            public float displacementMaxM;
            public float edgeStrainAbsP95;
            public float edgeStrainAbsMax;
            public float areaStrainAbsP95;
            public float areaStrainAbsMax;
            public float boundaryEdgeStrainAbsP95;
            public float boundaryEdgeStrainAbsMax;
        }

        public sealed class MeshMetricResult
        {
            public bool Valid;
            public string Failure;
            public int OpenBoundaryEdgeCount;
            public int OpenBoundaryVertexCount;
            public float DisplacementRmsM;
            public float DisplacementP95M;
            public float DisplacementMaxM;
            public float EdgeStrainAbsP95;
            public float EdgeStrainAbsMax;
            public float AreaStrainAbsP95;
            public float AreaStrainAbsMax;
            public float BoundaryEdgeStrainAbsP95;
            public float BoundaryEdgeStrainAbsMax;
        }

        readonly SideRig[] _sides = { new SideRig(), new SideRig() };
        readonly float[][] _controls = { new float[ControlChannelCount], new float[ControlChannelCount] };
        readonly float[][] _acceptedControls = new float[2][];
        readonly float[][] _savedControls = { null, null };
        readonly string[,] _controlText = new string[2, ControlChannelCount];
        readonly Vector3[] _wristPositionM = new Vector3[2];
        readonly Quaternion[] _wristRotation = { Quaternion.identity, Quaternion.identity };
        readonly bool[] _hasWristDraft = new bool[2];
        readonly Vector3[] _acceptedWristPositionM = new Vector3[2];
        readonly Quaternion[] _acceptedWristRotation = { Quaternion.identity, Quaternion.identity };
        readonly bool[] _acceptedHasWrist = new bool[2];
        readonly Vector3[] _savedWristPositionM = new Vector3[2];
        readonly Quaternion[] _savedWristRotation = { Quaternion.identity, Quaternion.identity };
        readonly bool[] _savedHasWrist = new bool[2];
        readonly string[,] _wristText = new string[2, 7];
        readonly bool[] _controlsDirty = { true, true };
        readonly long[] _revision = new long[2];
        readonly long[] _acceptedRevision = new long[2];
        readonly double[] _lastTimestampS = { -1d, -1d };
        readonly double[] _nextFrameAttemptS = { -1d, -1d };
        VirtualHandHost _host;
        AuthorizedHandInputGrant _grant;
        bool _ready;
        int _selectedSideIndex;
        double _nextAuthorizationAttemptS;
        string _status = "Waiting for the existing Host and Router...";
        string _lastCapturePath = string.Empty;
        string _lastCaptureSummary = string.Empty;
        Vector2 _scroll;

        public bool IsReady => _ready;
        public string Status => _status;
        public string LastCapturePath => _lastCapturePath;
        public string LastCaptureSummary => _lastCaptureSummary;

        IEnumerator Start()
        {
            float deadline = Time.realtimeSinceStartup + 15f;
            while (!_ready && Time.realtimeSinceStartup < deadline)
            {
                TryBindExistingChain();
                if (!_ready)
                    yield return null;
            }
            if (!_ready)
                _status = "Existing production Host/Router/Elena rigs were not available.";
        }

        void Update()
        {
            if (_motionTraceReplayActive)
            {
                if (readOnlyObserver)
                {
                    StopMotionTraceReplayCore(false,
                        "Replay stopped because this component is a read-only observer.");
                    return;
                }
                TickMotionTraceReplay();
                return;
            }

            if (!_ready)
            {
                TryBindExistingChain();
                return;
            }

            // This mode binds and observes the existing Host/Router/rigs but
            // never requests a MANUAL grant or submits any input frame.
            if (readOnlyObserver)
                return;

            if (_grant == null)
            {
                if (Time.realtimeSinceStartupAsDouble < _nextAuthorizationAttemptS)
                    return;
                _nextAuthorizationAttemptS = Time.realtimeSinceStartupAsDouble + 1d;
                if (!TryAuthorizeManualInput())
                    return;
            }

            if (_host.AttachedTrackedSource != null)
            {
                _host.RevokeAuthorizedInput(_grant);
                _grant = null;
                _epoch++;
                _controlsDirty[0] = _controlsDirty[1] = true;
                _acceptedControls[0] = _acceptedControls[1] = null;
                _acceptedRevision[0] = _acceptedRevision[1] = 0;
                _acceptedHasWrist[0] = _acceptedHasWrist[1] = false;
                ResetAcceptedManualInput();
                _status = "MANUAL input relinquished because a tracked source acquired the Host route.";
                return;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            for (int sideIndex = 0; sideIndex < _controlsDirty.Length; sideIndex++)
                if (_controlsDirty[sideIndex] && now >= _nextFrameAttemptS[sideIndex])
                    SubmitManualFrame(sideIndex);
        }

        void OnDisable()
        {
            if (_motionTraceReplayActive)
                StopMotionTraceReplayCore(false, "Replay stopped because the lab component was disabled.");
            if (_motionTraceRecording)
                TryEndMotionTrace(out _, out _, out _);
            if (_host != null && _grant != null)
            {
                _host.EndAuthorizedInput(_grant, SeatedHandSide.Left);
                _host.EndAuthorizedInput(_grant, SeatedHandSide.Right);
                _host.RevokeAuthorizedInput(_grant);
            }
            if (_grant != null)
                _epoch++;
            _grant = null;
            _revision[0] = _revision[1] = 0;
            _acceptedControls[0] = _acceptedControls[1] = null;
            _acceptedRevision[0] = _acceptedRevision[1] = 0;
            _acceptedHasWrist[0] = _acceptedHasWrist[1] = false;
            ResetAcceptedManualInput();
            _lastTimestampS[0] = _lastTimestampS[1] = -1d;
            _controlsDirty[0] = _controlsDirty[1] = true;
            _nextFrameAttemptS[0] = _nextFrameAttemptS[1] = -1d;
        }

        long _epoch = 1;

        bool TryBindExistingChain()
        {
            if (_ready)
                return true;

            _host = FindObjectOfType<VirtualHandHost>(true);
            if (!_host || !_host.inputRouter)
                return false;

            var left = _host.GetHand(SeatedHandSide.Left);
            var right = _host.GetHand(SeatedHandSide.Right);
            if (!left || !right || left == right)
                return false;

            if (!TryBindSide(0, left, out string leftError))
            {
                _status = "Rig binding failed: " + leftError;
                return false;
            }
            if (!TryBindSide(1, right, out string rightError))
            {
                _status = "Rig binding failed: " + rightError;
                return false;
            }

            _ready = true;
            if (readOnlyObserver)
            {
                bool wristReadbackAvailable = _sides[0].Wrist && _sides[1].Wrist &&
                    _sides[0].WristTrackingSpace && _sides[1].WristTrackingSpace;
                _status = wristReadbackAvailable
                    ? "Ready. Read-only observer is bound to the existing Host/Router and both wrists."
                    : "Ready. Read-only observer is bound to the existing Host/Router; wrist readback is unavailable.";
            }
            else
            {
                _status = "Ready. MANUAL input uses this lab's authorized source through the existing Host/Router.";
            }
            return true;
        }

        bool TryBindSide(int sideIndex, HandRigDriver driver, out string error)
        {
            error = string.Empty;
            var profile = driver.nativeProfile;
            if (profile == null || !profile.IsValid)
            {
                error = driver.name + " has no valid ElenaNativeRigProfile.";
                return false;
            }

            var all = driver.GetComponentsInChildren<Transform>(true);
            var bones = new List<BoneRef>(profile.bones.Length);
            var seen = new HashSet<Transform>();
            for (int i = 0; i < profile.bones.Length; i++)
            {
                var native = profile.bones[i];
                if (native == null)
                    continue;

                Transform resolved = null;
                if (!string.IsNullOrEmpty(native.path))
                {
                    resolved = driver.transform.Find(native.path);
                    if (!resolved && native.path.StartsWith(driver.transform.name + "/", StringComparison.Ordinal))
                        resolved = driver.transform.Find(native.path.Substring(driver.transform.name.Length + 1));
                }

                if (!resolved)
                {
                    for (int j = 0; j < all.Length; j++)
                    {
                        if (all[j] && string.Equals(all[j].name, native.name, StringComparison.Ordinal))
                        {
                            resolved = all[j];
                            break;
                        }
                    }
                }
                if (!resolved)
                {
                    for (int j = 0; j < all.Length; j++)
                    {
                        if (all[j] && ElenaNativeRigProfile.MatchesBone(all[j].name, native.name))
                        {
                            resolved = all[j];
                            break;
                        }
                    }
                }

                if (!resolved || !seen.Add(resolved))
                    continue;
                bones.Add(new BoneRef
                {
                    Path = string.IsNullOrEmpty(native.path) ? BuildPath(driver.transform, resolved) : native.path,
                    Name = native.name,
                    Transform = resolved,
                });
            }

            if (bones.Count != profile.bones.Length)
            {
                error = driver.name + " resolved " + bones.Count.ToString(CultureInfo.InvariantCulture) + "/" +
                        profile.bones.Length.ToString(CultureInfo.InvariantCulture) + " profile bones.";
                return false;
            }

            SkinnedMeshRenderer renderer = null;
            var renderers = driver.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] && renderers[i].sharedMesh != null &&
                    (renderer == null || renderers[i].sharedMesh.vertexCount > renderer.sharedMesh.vertexCount))
                    renderer = renderers[i];

            if (!renderer)
            {
                error = driver.name + " has no skinned mesh to capture.";
                return false;
            }

            ControllerHandPair pair = _host.inputRouter.controllerPair;
            FirstPersonWrist wrist = pair
                ? sideIndex == 0 ? pair.leftWrist : pair.rightWrist
                : null;
            Transform trackingSpace = null;
            if (pair)
            {
                // The lab prefab can be placed at the scene root. In that case
                // its existing pair transform is the only stable tracking frame;
                // the interactive lab configures the existing writer's origin;
                // a read-only observer infers the same frame without mutating it.
                if (!pair.trackingOrigin)
                {
                    trackingSpace = pair.transform.parent
                        ? pair.transform.parent : pair.transform;
                    if (!readOnlyObserver)
                        pair.trackingOrigin = trackingSpace;
                }
                else
                {
                    trackingSpace = pair.trackingOrigin;
                }
            }
            bool hasWristReadback = wrist && trackingSpace &&
                wrist.transform.IsChildOf(trackingSpace);
            if (!hasWristReadback && !readOnlyObserver)
            {
                error = driver.name + " has no existing FirstPersonWrist under the ControllerHandPair tracking origin.";
                return false;
            }

            _sides[sideIndex].Driver = driver;
            _sides[sideIndex].Renderer = renderer;
            _sides[sideIndex].Wrist = hasWristReadback ? wrist : null;
            _sides[sideIndex].WristTrackingSpace = hasWristReadback ? trackingSpace : null;
            _sides[sideIndex].NeutralWristPositionM = hasWristReadback
                ? trackingSpace.InverseTransformPoint(wrist.transform.position)
                : Vector3.zero;
            _sides[sideIndex].NeutralWristRotation = hasWristReadback
                ? Quaternion.Inverse(trackingSpace.rotation) * wrist.transform.rotation
                : Quaternion.identity;
            _sides[sideIndex].Bones = bones.ToArray();
            Array.Copy(profile.openControls, _controls[sideIndex], ControlChannelCount);
            _acceptedControls[sideIndex] = null;
            _acceptedRevision[sideIndex] = 0;
            _savedControls[sideIndex] = Copy(_controls[sideIndex]);
            _wristPositionM[sideIndex] = _sides[sideIndex].NeutralWristPositionM;
            _wristRotation[sideIndex] = _sides[sideIndex].NeutralWristRotation;
            _hasWristDraft[sideIndex] = false;
            _acceptedHasWrist[sideIndex] = false;
            _savedWristPositionM[sideIndex] = _wristPositionM[sideIndex];
            _savedWristRotation[sideIndex] = _wristRotation[sideIndex];
            _savedHasWrist[sideIndex] = false;
            RefreshControlText(sideIndex);
            RefreshWristText(sideIndex);
            return true;
        }

        bool TryAuthorizeManualInput()
        {
            if (!_host || !_host.inputRouter)
                return Fail("MANUAL input refused: the existing Host/Router is unavailable.");

            // A tracked route has explicit ownership. The anatomical lab never
            // detaches a device or another producer to make room for software input.
            if (_host.AttachedTrackedSource != null)
                return Fail("MANUAL input refused: a tracked source is attached. Release its route before using this software control panel.");

            if (!_host.TryAuthorizeSoftwareInput(AuthorizedHandInputSource.Manual,
                    ManualSourceId, out var grant, out var decision))
                return Fail("MANUAL authorization refused (" + decision.Refusal + "): " + decision.Detail);

            _grant = grant;
            _epoch++;
            if (_epoch <= 0)
                _epoch = 1;
            _revision[0] = _revision[1] = 0;
            _acceptedControls[0] = _acceptedControls[1] = null;
            _acceptedRevision[0] = _acceptedRevision[1] = 0;
            _acceptedHasWrist[0] = _acceptedHasWrist[1] = false;
            ResetAcceptedManualInput();
            _lastTimestampS[0] = _lastTimestampS[1] = -1d;
            _controlsDirty[0] = _controlsDirty[1] = true;
            _nextFrameAttemptS[0] = _nextFrameAttemptS[1] = -1d;
            _status = "Authorized MANUAL source: " + ManualSourceId + ". Both hands have independent 20-channel controls.";
            return true;
        }

        void SubmitManualFrame(int sideIndex)
        {
            if (_host == null || _grant == null || sideIndex < 0 || sideIndex > 1)
                return;

            SeatedHandSide side = sideIndex == 0 ? SeatedHandSide.Left : SeatedHandSide.Right;
            long revision = ++_revision[sideIndex];
            double timestamp = Time.realtimeSinceStartupAsDouble;
            if (timestamp <= _lastTimestampS[sideIndex])
                timestamp = _lastTimestampS[sideIndex] + 0.000001d;

            var frame = new AuthorizedHandInputFrame(side,
                AuthorizedHandInputSource.Manual, ManualSourceId, _epoch, revision,
                timestamp, Copy(_controls[sideIndex]),
                hasWrist: _hasWristDraft[sideIndex],
                wristPositionM: _wristPositionM[sideIndex],
                wristRotationXyzw: _wristRotation[sideIndex]);
            bool submitted = _host.TrySubmitAuthorizedInput(_grant, in frame, out var decision);
            if (!submitted || !decision.Accepted)
            {
                _status = "MANUAL frame refused for " + side + " (" + decision.Refusal + "): " + decision.Detail;
                _nextFrameAttemptS[sideIndex] = Time.realtimeSinceStartupAsDouble + 0.25d;
                if (decision.Refusal == AuthorizedHandInputRefusal.GrantRevoked ||
                    decision.Refusal == AuthorizedHandInputRefusal.Unauthorized)
                {
                    _host.RevokeAuthorizedInput(_grant);
                    _grant = null;
                    _epoch++;
                    _revision[0] = _revision[1] = 0;
                    _acceptedControls[0] = _acceptedControls[1] = null;
                    _acceptedRevision[0] = _acceptedRevision[1] = 0;
                    _acceptedHasWrist[0] = _acceptedHasWrist[1] = false;
                    ResetAcceptedManualInput();
                    _nextAuthorizationAttemptS = Time.realtimeSinceStartupAsDouble + 1d;
                }
                return;
            }

            // Admission is the only point at which the lab's accepted cache
            // advances. The applied bone values remain an independent readback.
            _acceptedControls[sideIndex] = Copy(_controls[sideIndex]);
            _acceptedRevision[sideIndex] = revision;
            _acceptedHasWrist[sideIndex] = _hasWristDraft[sideIndex];
            _acceptedWristPositionM[sideIndex] = _wristPositionM[sideIndex];
            _acceptedWristRotation[sideIndex] = _wristRotation[sideIndex];
            OnManualFrameAccepted(sideIndex);
            _lastTimestampS[sideIndex] = timestamp;
            _controlsDirty[sideIndex] = false;
            _nextFrameAttemptS[sideIndex] = -1d;
        }

        public bool TrySetControl(SeatedHandSide side, int controlIndex, float normalizedValue)
        {
            if (!TrySideIndex(side, out int sideIndex))
                return Fail("Control update requires the Left or Right hand.");
            if (!_ready)
                return Fail("Control update refused: the anatomical hand lab is not ready.");
            return TrySetControlCore(sideIndex, controlIndex, normalizedValue, true);
        }

        public bool TryGetControl(SeatedHandSide side, int controlIndex, out float normalizedValue)
        {
            normalizedValue = 0f;
            if (!TrySideIndex(side, out int sideIndex) || controlIndex < 0 || controlIndex >= ControlChannelCount)
                return false;
            normalizedValue = _controls[sideIndex][controlIndex];
            return true;
        }

        public bool TryGetAcceptedControl(SeatedHandSide side, int controlIndex, out float normalizedValue)
        {
            normalizedValue = 0f;
            if (!TrySideIndex(side, out int sideIndex) || controlIndex < 0 || controlIndex >= ControlChannelCount ||
                _acceptedControls[sideIndex] == null || _acceptedControls[sideIndex].Length != ControlChannelCount)
                return false;
            normalizedValue = _acceptedControls[sideIndex][controlIndex];
            return true;
        }

        public bool TryGetAcceptedRevision(SeatedHandSide side, out long revision)
        {
            revision = 0;
            if (!TrySideIndex(side, out int sideIndex) ||
                _acceptedControls[sideIndex] == null || _acceptedRevision[sideIndex] <= 0)
                return false;
            revision = _acceptedRevision[sideIndex];
            return true;
        }

        public bool TryGetAppliedControl(SeatedHandSide side, int controlIndex, out float normalizedValue)
        {
            normalizedValue = 0f;
            if (!TrySideIndex(side, out int sideIndex) || controlIndex < 0 || controlIndex >= ControlChannelCount)
                return false;
            float[] applied = _sides[sideIndex].Driver ? _sides[sideIndex].Driver.LastControls : null;
            if (applied == null || applied.Length != ControlChannelCount)
                return false;
            normalizedValue = applied[controlIndex];
            return true;
        }

        bool TrySetControlCore(int sideIndex, int controlIndex, float normalizedValue, bool formatText)
        {
            if (controlIndex < 0 || controlIndex >= ControlChannelCount)
                return Fail("Control index must be in the 20-channel range [0, 19].");
            if (!IsFinite(normalizedValue) || normalizedValue < 0f || normalizedValue > 1f)
                return Fail("Control values must be finite and normalized to [0, 1].");

            _controls[sideIndex][controlIndex] = normalizedValue;
            _controlsDirty[sideIndex] = true;
            MarkManualJointEdit(sideIndex);
            if (formatText)
                _controlText[sideIndex, controlIndex] = normalizedValue.ToString("0.###", CultureInfo.InvariantCulture);
            return true;
        }

        /// <summary>
        /// Draft a spatial wrist pose in the ControllerHandPair tracking-origin
        /// frame. The pose is admitted with that side's current 20 finger
        /// controls; the existing ControllerHandPair remains the only wrist
        /// transform writer.
        /// </summary>
        public bool TrySetWristPose(SeatedHandSide side, Vector3 positionM, Quaternion rotationXyzw)
        {
            if (!TrySideIndex(side, out int sideIndex) || !_ready)
                return Fail("Wrist update requires a ready Left or Right hand.");
            if (!IsFinite(positionM))
                return Fail("Wrist position must contain finite tracking-origin metres.");
            if (!TryNormalizeQuaternion(rotationXyzw, out Quaternion normalized))
                return Fail("Wrist rotation must be a finite, nonzero XYZW quaternion.");

            _wristPositionM[sideIndex] = positionM;
            _wristRotation[sideIndex] = normalized;
            _hasWristDraft[sideIndex] = true;
            _controlsDirty[sideIndex] = true;
            RefreshWristText(sideIndex);
            _status = side + " wrist pose drafted in tracking-origin metres / XYZW; awaiting Host acceptance.";
            return true;
        }

        /// <summary>Remove this MANUAL lane's wrist pose without changing its finger controls.</summary>
        public bool TryClearWristPose(SeatedHandSide side)
        {
            if (!TrySideIndex(side, out int sideIndex) || !_ready)
                return Fail("Wrist clear requires a ready Left or Right hand.");
            _hasWristDraft[sideIndex] = false;
            _controlsDirty[sideIndex] = true;
            _status = side + " wrist input cleared in the draft; awaiting Host acceptance.";
            return true;
        }

        public bool ResetWristToNeutral(SeatedHandSide side)
        {
            if (!TrySideIndex(side, out int sideIndex) || !_ready || !_sides[sideIndex].Wrist)
                return Fail("Neutral wrist reset requires a ready Left or Right hand.");
            _wristPositionM[sideIndex] = _sides[sideIndex].NeutralWristPositionM;
            _wristRotation[sideIndex] = _sides[sideIndex].NeutralWristRotation;
            _hasWristDraft[sideIndex] = true;
            _controlsDirty[sideIndex] = true;
            RefreshWristText(sideIndex);
            _status = side + " wrist neutral pose drafted from the bound scene pose; awaiting Host acceptance.";
            return true;
        }

        public bool TryGetWristDraftState(SeatedHandSide side, out bool hasWrist,
                                          out Vector3 positionM, out Quaternion rotationXyzw)
        {
            hasWrist = false;
            positionM = default;
            rotationXyzw = Quaternion.identity;
            if (!TrySideIndex(side, out int sideIndex) || !_ready)
                return false;
            hasWrist = _hasWristDraft[sideIndex];
            positionM = _wristPositionM[sideIndex];
            rotationXyzw = _wristRotation[sideIndex];
            return true;
        }

        public bool TryGetAcceptedWristState(SeatedHandSide side, out bool hasWrist,
                                             out Vector3 positionM, out Quaternion rotationXyzw,
                                             out long revision)
        {
            hasWrist = false;
            positionM = default;
            rotationXyzw = Quaternion.identity;
            revision = 0;
            if (!TrySideIndex(side, out int sideIndex) ||
                _acceptedControls[sideIndex] == null ||
                _acceptedRevision[sideIndex] <= 0)
                return false;
            hasWrist = _acceptedHasWrist[sideIndex];
            positionM = _acceptedWristPositionM[sideIndex];
            rotationXyzw = _acceptedWristRotation[sideIndex];
            revision = _acceptedRevision[sideIndex];
            return true;
        }

        /// <summary>Read the actual FirstPersonWrist transform in tracking-origin coordinates.</summary>
        public bool TryGetAppliedWristPose(SeatedHandSide side, out Vector3 positionM,
                                           out Quaternion rotationXyzw)
        {
            positionM = default;
            rotationXyzw = Quaternion.identity;
            if (!TrySideIndex(side, out int sideIndex))
                return false;
            SideRig rig = _sides[sideIndex];
            if (rig.Wrist == null || rig.WristTrackingSpace == null)
                return false;

            positionM = rig.WristTrackingSpace.InverseTransformPoint(rig.Wrist.transform.position);
            Quaternion rawRotation = Quaternion.Inverse(rig.WristTrackingSpace.rotation) *
                                     rig.Wrist.transform.rotation;
            if (!IsFinite(positionM) || !TryNormalizeQuaternion(rawRotation, out rotationXyzw))
            {
                positionM = default;
                rotationXyzw = Quaternion.identity;
                return false;
            }
            return true;
        }

        public bool SaveCurrentPose(SeatedHandSide side)
        {
            if (!TrySideIndex(side, out int sideIndex) || !_ready)
                return Fail("Save pose requires a ready Left or Right hand.");
            if (_acceptedControls[sideIndex] == null || _acceptedControls[sideIndex].Length != ControlChannelCount)
                return Fail("Save pose requires a MANUAL pose accepted by the Host for " + side + ".");
            _savedControls[sideIndex] = Copy(_acceptedControls[sideIndex]);
            _savedHasWrist[sideIndex] = _acceptedHasWrist[sideIndex];
            _savedWristPositionM[sideIndex] = _acceptedWristPositionM[sideIndex];
            _savedWristRotation[sideIndex] = _acceptedWristRotation[sideIndex];
            SaveAcceptedManualInput(sideIndex);
            _status = side + " last Host-accepted finger and spatial wrist pose saved.";
            return true;
        }

        public bool RestoreSavedPose(SeatedHandSide side)
        {
            if (!TrySideIndex(side, out int sideIndex) || !_ready)
                return Fail("Restore pose requires a ready Left or Right hand.");
            if (_savedControls[sideIndex] == null || _savedControls[sideIndex].Length != ControlChannelCount)
                return Fail("No valid saved pose exists for " + side + ".");
            Array.Copy(_savedControls[sideIndex], _controls[sideIndex], ControlChannelCount);
            _hasWristDraft[sideIndex] = _savedHasWrist[sideIndex];
            _wristPositionM[sideIndex] = _savedWristPositionM[sideIndex];
            _wristRotation[sideIndex] = _savedWristRotation[sideIndex];
            _controlsDirty[sideIndex] = true;
            MarkManualJointEdit(sideIndex);
            RestoreSavedManualInput(sideIndex);
            RefreshControlText(sideIndex);
            RefreshWristText(sideIndex);
            _status = side + " saved finger and spatial wrist pose restored to the draft; awaiting Host acceptance.";
            return true;
        }

        public bool ResetToOpenPose(SeatedHandSide side)
        {
            if (!TrySideIndex(side, out int sideIndex) || !_ready || !_sides[sideIndex].Driver)
                return Fail("Open-pose reset requires a ready Left or Right hand.");
            float[] open = _sides[sideIndex].Driver.nativeProfile.openControls;
            if (open == null || open.Length != ControlChannelCount)
                return Fail("The native rig profile does not define 20 open-pose controls.");
            Array.Copy(open, _controls[sideIndex], ControlChannelCount);
            _wristPositionM[sideIndex] = _sides[sideIndex].NeutralWristPositionM;
            _wristRotation[sideIndex] = _sides[sideIndex].NeutralWristRotation;
            _hasWristDraft[sideIndex] = true;
            _controlsDirty[sideIndex] = true;
            MarkManualJointEdit(sideIndex);
            RefreshControlText(sideIndex);
            RefreshWristText(sideIndex);
            _status = side + " open fingers and bound neutral wrist loaded as a draft; awaiting Host acceptance.";
            return true;
        }

        static bool TrySideIndex(SeatedHandSide side, out int sideIndex)
        {
            sideIndex = side == SeatedHandSide.Left ? 0 : side == SeatedHandSide.Right ? 1 : -1;
            return sideIndex >= 0;
        }

        void RefreshControlText(int sideIndex)
        {
            for (int control = 0; control < ControlChannelCount; control++)
                _controlText[sideIndex, control] = _controls[sideIndex][control].ToString("0.###", CultureInfo.InvariantCulture);
        }

        void RefreshWristText(int sideIndex)
        {
            Vector3 position = _wristPositionM[sideIndex];
            Quaternion rotation = _wristRotation[sideIndex];
            _wristText[sideIndex, 0] = position.x.ToString("0.###", CultureInfo.InvariantCulture);
            _wristText[sideIndex, 1] = position.y.ToString("0.###", CultureInfo.InvariantCulture);
            _wristText[sideIndex, 2] = position.z.ToString("0.###", CultureInfo.InvariantCulture);
            _wristText[sideIndex, 3] = rotation.x.ToString("0.######", CultureInfo.InvariantCulture);
            _wristText[sideIndex, 4] = rotation.y.ToString("0.######", CultureInfo.InvariantCulture);
            _wristText[sideIndex, 5] = rotation.z.ToString("0.######", CultureInfo.InvariantCulture);
            _wristText[sideIndex, 6] = rotation.w.ToString("0.######", CultureInfo.InvariantCulture);
        }

        static string WristSummary(Vector3 position, Quaternion rotation)
        {
            return "p=(" + position.x.ToString("0.000", CultureInfo.InvariantCulture) + "," +
                   position.y.ToString("0.000", CultureInfo.InvariantCulture) + "," +
                   position.z.ToString("0.000", CultureInfo.InvariantCulture) + ")m q=(" +
                   rotation.x.ToString("0.0000", CultureInfo.InvariantCulture) + "," +
                   rotation.y.ToString("0.0000", CultureInfo.InvariantCulture) + "," +
                   rotation.z.ToString("0.0000", CultureInfo.InvariantCulture) + "," +
                   rotation.w.ToString("0.0000", CultureInfo.InvariantCulture) + ")";
        }

        public bool TryCaptureBaseline(out string capturePath)
        {
            capturePath = string.Empty;
            if (!TryEnsureReady(out string error))
                return Fail(error);

            var bundle = NewBundle("baseline");
            var captures = new SideCapture[2];
            for (int i = 0; i < _sides.Length; i++)
            {
                if (!TryCaptureSide(i, null, out captures[i], out MeshSnapshot mesh, out error))
                    return Fail(error);
                _sides[i].Baseline = BuildBaseline(i, mesh);
                _sides[i].LastSample = null;
            }
            bundle.sides = captures;
            if (!TryWriteBundle(bundle, out capturePath, out error))
                return Fail(error);

            _lastCapturePath = capturePath;
            _lastCaptureSummary = "Baseline captured: L " + MeshSummary(captures[0].mesh) +
                                  " | R " + MeshSummary(captures[1].mesh);
            _status = _lastCaptureSummary + " Raw vertices and topology saved.";
            return true;
        }

        public bool TryCapturePose(out string capturePath)
        {
            capturePath = string.Empty;
            if (!TryEnsureReady(out string error))
                return Fail(error);
            if (_sides[0].Baseline == null || _sides[1].Baseline == null)
                return Fail("Capture a routed left/right baseline before pose samples.");

            var bundle = NewBundle("pose");
            var captures = new SideCapture[2];
            for (int i = 0; i < _sides.Length; i++)
            {
                if (!TryCaptureSide(i, _sides[i].Baseline, out captures[i], out _, out error))
                    return Fail(error);
                _sides[i].LastSample = captures[i];
            }
            bundle.sides = captures;
            if (!TryWriteBundle(bundle, out capturePath, out error))
                return Fail(error);

            _lastCapturePath = capturePath;
            _lastCaptureSummary = "Pose captured: L " + BoneSummary(captures[0]) + " / " +
                                  MeshSummary(captures[0].mesh) + " | R " + BoneSummary(captures[1]) +
                                  " / " + MeshSummary(captures[1].mesh);
            _status = _lastCaptureSummary + " Evidence: software Unity scene; no device/patient claim.";
            return true;
        }

        bool TryEnsureReady(out string error)
        {
            error = string.Empty;
            if (TryBindExistingChain())
                return true;
            error = string.IsNullOrEmpty(_status) ? "Existing Host/Router/Elena rigs are unavailable." : _status;
            return false;
        }

        bool TryCaptureSide(int sideIndex, Baseline baseline, out SideCapture capture,
                            out MeshSnapshot mesh, out string error)
        {
            capture = null;
            mesh = null;
            error = string.Empty;
            SeatedHandSide side = sideIndex == 0 ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!_host.TryGetAuthorizedInputSnapshot(side, out var snapshot) || !snapshot.Active ||
                snapshot.Epoch != snapshot.RoutedEpoch || snapshot.Revision != snapshot.RoutedRevision)
            {
                error = side + " has no currently routed authorized input frame.";
                return false;
            }

            SideRig rig = _sides[sideIndex];
            var boneCaptures = new BoneCapture[rig.Bones.Length];
            for (int i = 0; i < rig.Bones.Length; i++)
            {
                BoneRef bone = rig.Bones[i];
                Transform transform = bone.Transform;
                TransformPose pose = new TransformPose
                {
                    LocalRotation = transform.localRotation,
                    LocalPosition = transform.localPosition,
                    LocalScale = transform.localScale,
                };
                TransformPose before = default;
                bool hasBefore = baseline != null && baseline.Bones.TryGetValue(bone.Path, out before);
                boneCaptures[i] = new BoneCapture
                {
                    path = bone.Path,
                    name = bone.Name,
                    localRotationXyzw = QuaternionArray(pose.LocalRotation),
                    localPosition = VectorArray(pose.LocalPosition),
                    localScale = VectorArray(pose.LocalScale),
                    angleFromBaselineDeg = hasBefore ? Quaternion.Angle(before.LocalRotation, pose.LocalRotation) : 0f,
                    localPositionDelta = hasBefore ? Vector3.Distance(before.LocalPosition, pose.LocalPosition) : 0f,
                    localScaleDeltaMax = hasBefore ? MaxAbs(pose.LocalScale - before.LocalScale) : 0f,
                };
            }

            if (!TryBakeMesh(rig, out mesh, out error))
                return false;
            MeshMetricResult metrics = baseline == null
                ? CompareMeshPoints(mesh.Vertices, mesh.Vertices, mesh.Triangles)
                : CompareMeshPoints(baseline.Vertices, mesh.Vertices, baseline.Triangles);

            var laneCaptures = new LaneCapture[snapshot.Lanes != null ? snapshot.Lanes.Length : 0];
            for (int i = 0; i < laneCaptures.Length; i++)
            {
                var lane = snapshot.Lanes[i];
                laneCaptures[i] = new LaneCapture
                {
                    source = lane.Source.ToString(),
                    sourceId = lane.SourceId,
                    authority = lane.Authority,
                    sharedControlAuthority = lane.SharedControlAuthority,
                    active = lane.Active,
                    routed = lane.Routed,
                    epoch = lane.Epoch,
                    revision = lane.Revision,
                    routedEpoch = lane.RoutedEpoch,
                    routedRevision = lane.RoutedRevision,
                    timestampS = lane.TimestampS,
                    acceptedFrames = lane.AcceptedFrames,
                    rejectedFrames = lane.RejectedFrames,
                    controls20 = Copy(lane.Controls20),
                    hasWrist = lane.HasWrist,
                    wristPositionM = VectorArray(lane.WristPositionM),
                    wristRotationXyzw = QuaternionArray(lane.WristRotationXyzw),
                };
            }

            float[] composed = Copy(snapshot.ComposedControls20);
            float[] applied = Copy(rig.Driver.LastControls);
            var bindings = rig.Driver.nativeProfile.bindings;
            var bindingCaptures = new BindingCapture[bindings.Length];
            for (int i = 0; i < bindings.Length; i++)
            {
                bindingCaptures[i] = new BindingCapture
                {
                    control = bindings[i].control,
                    bonePath = bindings[i].bonePath,
                    centered = bindings[i].centered,
                    influence = bindings[i].influence,
                };
            }

            string wristSourceId = string.Empty;
            if (snapshot.HasWrist && snapshot.Lanes != null)
                for (int i = 0; i < snapshot.Lanes.Length; i++)
                    if (snapshot.Lanes[i].Source == snapshot.WristSource &&
                        snapshot.Lanes[i].HasWrist)
                    {
                        wristSourceId = snapshot.Lanes[i].SourceId;
                        break;
                    }
            bool hasAppliedWristReadback =
                TryGetAppliedWristPose(side, out Vector3 appliedWristPosition,
                    out Quaternion appliedWristRotation);

            capture = new SideCapture
            {
                side = side.ToString(),
                modelName = rig.Driver.nativeProfile.modelName,
                license = rig.Driver.nativeProfile.license,
                input = new InputCapture
                {
                    selectedSource = snapshot.Source.ToString(),
                    selectedSourceId = snapshot.SourceId,
                    controlMode = _acceptedControlModeProvenance[sideIndex],
                    hasManualSynergyInput = _acceptedManualSynergyInput[sideIndex] != null,
                    manualSynergyBasisRank = _acceptedManualSynergyInput[sideIndex] != null
                        ? _acceptedManualSynergyInput[sideIndex].Rank : 0,
                    manualSynergyBasisSynthetic = _acceptedManualSynergyInput[sideIndex] != null &&
                        _acceptedManualSynergyInput[sideIndex].IsSynthetic,
                    manualSynergyBasisSha256 = _acceptedManualSynergyInput[sideIndex] != null
                        ? _acceptedManualSynergyInput[sideIndex].BasisSha256 : string.Empty,
                    manualSynergyCoefficients = _acceptedManualSynergyInput[sideIndex] != null
                        ? Copy(_acceptedManualSynergyInput[sideIndex].Coefficients) : Array.Empty<float>(),
                    epoch = snapshot.Epoch,
                    revision = snapshot.Revision,
                    routedEpoch = snapshot.RoutedEpoch,
                    routedRevision = snapshot.RoutedRevision,
                    timestampS = snapshot.TimestampS,
                    productionWrites = snapshot.ProductionWrites,
                    composedControls20 = composed,
                    hasWrist = snapshot.HasWrist,
                    wristPositionM = VectorArray(snapshot.WristPositionM),
                    wristRotationXyzw = QuaternionArray(snapshot.WristRotationXyzw),
                    wristSource = snapshot.WristSource.ToString(),
                    wristSourceId = wristSourceId,
                    wristEpoch = snapshot.WristEpoch,
                    wristRevision = snapshot.WristRevision,
                    lanes = laneCaptures,
                },
                appliedControls20 = applied,
                appliedWristReadbackValid = hasAppliedWristReadback,
                appliedWristPositionM = hasAppliedWristReadback
                    ? VectorArray(appliedWristPosition) : Array.Empty<float>(),
                appliedWristRotationXyzw = hasAppliedWristReadback
                    ? QuaternionArray(appliedWristRotation) : Array.Empty<float>(),
                channelBindings = bindingCaptures,
                bones = boneCaptures,
                mesh = MakeMeshCapture(mesh, metrics),
                rawVertices = mesh.Vertices,
                rawTriangles = mesh.Triangles,
            };
            return true;
        }

        Baseline BuildBaseline(int sideIndex, MeshSnapshot mesh)
        {
            var map = new Dictionary<string, TransformPose>(_sides[sideIndex].Bones.Length, StringComparer.Ordinal);
            foreach (var bone in _sides[sideIndex].Bones)
                map[bone.Path] = new TransformPose
                {
                    LocalRotation = bone.Transform.localRotation,
                    LocalPosition = bone.Transform.localPosition,
                    LocalScale = bone.Transform.localScale,
                };
            return new Baseline
            {
                Vertices = mesh.Vertices,
                Triangles = mesh.Triangles,
                Bones = map,
                GeometrySha256 = mesh.GeometrySha256,
            };
        }

        CaptureBundle NewBundle(string role)
        {
            return new CaptureBundle
            {
                schema = Schema,
                evidenceGrade = "SOFTWARE_REAL_ELENA_SCENE",
                interpretationLimit = "Unity software scene only; not a device measurement, patient result, or clinical claim.",
                sampleId = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N"),
                role = role,
                capturedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
            };
        }

        bool TryWriteBundle(CaptureBundle bundle, out string jsonPath, out string error)
        {
            jsonPath = string.Empty;
            error = string.Empty;
            try
            {
                string root = Path.Combine(Application.persistentDataPath, "Neuralife", "AnatomicalHandLab");
                Directory.CreateDirectory(root);
                string stem = bundle.sampleId;
                for (int i = 0; i < bundle.sides.Length; i++)
                {
                    SideCapture side = bundle.sides[i];
                    SideRig rig = _sides[i];
                    if (side.rawVertices == null || side.rawTriangles == null)
                    {
                        error = "Capture did not retain raw mesh data for " + side.side + ".";
                        return false;
                    }
                    string rawName = stem + "-" + side.side + ".meshbin";
                    string rawPath = Path.Combine(root, rawName);
                    WriteRawMesh(rawPath, side.rawVertices, side.rawTriangles);
                    side.rawMeshFile = rawName;
                    side.rawMeshSha256 = FileSha256(rawPath);
                }

                jsonPath = Path.Combine(root, stem + ".json");
                File.WriteAllText(jsonPath, JsonUtility.ToJson(bundle, true), new UTF8Encoding(false));
                _status = "Saved " + jsonPath;
                return true;
            }
            catch (Exception exception)
            {
                error = "Could not save capture: " + exception.Message;
                return false;
            }
        }

        static void WriteRawMesh(string path, Vector3[] vertices, int[] triangles)
        {
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, false))
            {
                writer.Write(RawMeshMagic);
                writer.Write(RawMeshVersion);
                writer.Write(vertices.Length);
                writer.Write(triangles.Length);
                for (int i = 0; i < vertices.Length; i++)
                {
                    writer.Write(vertices[i].x);
                    writer.Write(vertices[i].y);
                    writer.Write(vertices[i].z);
                }
                for (int i = 0; i < triangles.Length; i++)
                    writer.Write(triangles[i]);
            }
        }

        public static MeshMetricResult CompareMeshPoints(Vector3[] baseline, Vector3[] current, int[] triangles)
        {
            var result = new MeshMetricResult();
            if (baseline == null || current == null || baseline.Length == 0 || baseline.Length != current.Length)
            {
                result.Failure = "Vertex counts must match and be non-zero.";
                return result;
            }
            if (triangles == null || triangles.Length == 0 || triangles.Length % 3 != 0)
            {
                result.Failure = "Triangle topology must be present and divisible by three.";
                return result;
            }
            for (int i = 0; i < triangles.Length; i++)
                if (triangles[i] < 0 || triangles[i] >= baseline.Length)
                {
                    result.Failure = "Triangle index is outside the captured vertex array.";
                    return result;
                }

            var displacement = new float[baseline.Length];
            double displacementSquareSum = 0d;
            float displacementMax = 0f;
            for (int i = 0; i < baseline.Length; i++)
            {
                float distance = Vector3.Distance(baseline[i], current[i]);
                if (!IsFinite(distance))
                {
                    result.Failure = "A vertex displacement is not finite.";
                    return result;
                }
                displacement[i] = distance;
                displacementSquareSum += distance * distance;
                displacementMax = Mathf.Max(displacementMax, distance);
            }
            Array.Sort(displacement);
            result.DisplacementRmsM = (float)Math.Sqrt(displacementSquareSum / baseline.Length);
            result.DisplacementP95M = Percentile95(displacement);
            result.DisplacementMaxM = displacementMax;

            var edgeCounts = new Dictionary<ulong, int>();
            var edgeEndpoints = new List<Edge>();
            var triangleAreas = new float[triangles.Length / 3];
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                AddEdge(edgeCounts, edgeEndpoints, a, b);
                AddEdge(edgeCounts, edgeEndpoints, b, c);
                AddEdge(edgeCounts, edgeEndpoints, c, a);
                triangleAreas[i / 3] = TriangleArea(baseline[a], baseline[b], baseline[c]);
            }

            var edgeStrain = new List<float>(edgeEndpoints.Count);
            var boundaryStrain = new List<float>();
            var boundaryVertices = new HashSet<int>();
            float edgeMax = 0f, boundaryMax = 0f;
            foreach (var edge in edgeEndpoints)
            {
                float rest = Vector3.Distance(baseline[edge.A], baseline[edge.B]);
                if (rest <= 1e-8f)
                    continue;
                float strain = Mathf.Abs(Vector3.Distance(current[edge.A], current[edge.B]) - rest) / rest;
                if (!IsFinite(strain))
                {
                    result.Failure = "An edge strain is not finite.";
                    return result;
                }
                edgeStrain.Add(strain);
                edgeMax = Mathf.Max(edgeMax, strain);
                if (edgeCounts[EdgeKey(edge.A, edge.B)] == 1)
                {
                    boundaryStrain.Add(strain);
                    boundaryVertices.Add(edge.A);
                    boundaryVertices.Add(edge.B);
                    boundaryMax = Mathf.Max(boundaryMax, strain);
                    result.OpenBoundaryEdgeCount++;
                }
            }

            var areaStrain = new List<float>(triangleAreas.Length);
            float areaMax = 0f;
            for (int i = 0; i < triangleAreas.Length; i++)
            {
                float rest = triangleAreas[i];
                if (rest <= 1e-10f)
                    continue;
                int offset = i * 3;
                float currentArea = TriangleArea(current[triangles[offset]], current[triangles[offset + 1]], current[triangles[offset + 2]]);
                float strain = Mathf.Abs(currentArea - rest) / rest;
                if (!IsFinite(strain))
                {
                    result.Failure = "A triangle area strain is not finite.";
                    return result;
                }
                areaStrain.Add(strain);
                areaMax = Mathf.Max(areaMax, strain);
            }

            if (edgeStrain.Count == 0 || areaStrain.Count == 0)
            {
                result.Failure = "Mesh topology has no measurable non-degenerate edges or triangles.";
                return result;
            }

            result.Valid = true;
            result.OpenBoundaryVertexCount = boundaryVertices.Count;
            result.EdgeStrainAbsP95 = Percentile95(edgeStrain);
            result.EdgeStrainAbsMax = edgeMax;
            result.AreaStrainAbsP95 = Percentile95(areaStrain);
            result.AreaStrainAbsMax = areaMax;
            result.BoundaryEdgeStrainAbsP95 = Percentile95(boundaryStrain);
            result.BoundaryEdgeStrainAbsMax = boundaryMax;
            return result;
        }

        struct Edge
        {
            public int A;
            public int B;
        }

        static void AddEdge(Dictionary<ulong, int> counts, List<Edge> edges, int a, int b)
        {
            ulong key = EdgeKey(a, b);
            if (counts.TryGetValue(key, out int count))
            {
                counts[key] = count + 1;
                return;
            }
            counts.Add(key, 1);
            edges.Add(new Edge { A = Math.Min(a, b), B = Math.Max(a, b) });
        }

        static ulong EdgeKey(int a, int b)
        {
            uint lo = (uint)Math.Min(a, b);
            uint hi = (uint)Math.Max(a, b);
            return ((ulong)lo << 32) | hi;
        }

        static float TriangleArea(Vector3 a, Vector3 b, Vector3 c) => Vector3.Cross(b - a, c - a).magnitude * 0.5f;

        static float Percentile95(float[] sorted)
        {
            if (sorted == null || sorted.Length == 0) return 0f;
            int index = Mathf.Clamp(Mathf.CeilToInt(sorted.Length * 0.95f) - 1, 0, sorted.Length - 1);
            return sorted[index];
        }

        static float Percentile95(List<float> values)
        {
            if (values == null || values.Count == 0) return 0f;
            values.Sort();
            int index = Mathf.Clamp(Mathf.CeilToInt(values.Count * 0.95f) - 1, 0, values.Count - 1);
            return values[index];
        }

        MeshCapture MakeMeshCapture(MeshSnapshot mesh, MeshMetricResult metrics)
        {
            return new MeshCapture
            {
                meshName = mesh.Name,
                coordinateFrame = "HandRigDriver-root-relative world axes; Unity world units (metres); BakeMesh(useScale:false) then renderer.TransformPoint.",
                geometrySha256 = mesh.GeometrySha256,
                vertexCount = mesh.Vertices.Length,
                triangleCount = mesh.Triangles.Length / 3,
                openBoundaryEdgeCount = metrics.OpenBoundaryEdgeCount,
                openBoundaryVertexCount = metrics.OpenBoundaryVertexCount,
                metricsValid = metrics.Valid,
                metricsFailure = metrics.Failure,
                displacementRmsM = metrics.DisplacementRmsM,
                displacementP95M = metrics.DisplacementP95M,
                displacementMaxM = metrics.DisplacementMaxM,
                edgeStrainAbsP95 = metrics.EdgeStrainAbsP95,
                edgeStrainAbsMax = metrics.EdgeStrainAbsMax,
                areaStrainAbsP95 = metrics.AreaStrainAbsP95,
                areaStrainAbsMax = metrics.AreaStrainAbsMax,
                boundaryEdgeStrainAbsP95 = metrics.BoundaryEdgeStrainAbsP95,
                boundaryEdgeStrainAbsMax = metrics.BoundaryEdgeStrainAbsMax,
            };
        }

        bool Fail(string error)
        {
            _status = error;
            return false;
        }

        void OnGUI()
        {
            if (!isActiveAndEnabled)
                return;
            float width = Mathf.Min(580f, Mathf.Max(400f, Screen.width * 0.44f));
            float height = Mathf.Max(120f, Mathf.Min(Screen.height - 16f, 760f));
            Rect area = new Rect(Mathf.Max(8f, Screen.width - width - 8f), 8f, width, height);
            GUILayout.BeginArea(area, GUI.skin.box);
            GUILayout.Label("ANATOMICAL HAND RESPONSE  |  software scene", GUI.skin.box);
            GUILayout.Label("20 normalized channels per hand; frames use the existing Host / Router / single-writer path.");
            GUILayout.Label(_ready ? "Host / Router / Elena rigs: ready" : "Host / Router / Elena rigs: waiting");
            if (readOnlyObserver)
            {
                GUILayout.Label("READ-ONLY OBSERVER: no input grant, control submission, or replay.", GUI.skin.box);
                DrawRoutedSideStatus(0, SeatedHandSide.Left);
                DrawRoutedSideStatus(1, SeatedHandSide.Right);
                DrawReadOnlyMotionTraceControls();
                GUILayout.EndArea();
                return;
            }
            DrawRoutedSideStatus(0, SeatedHandSide.Left);
            DrawRoutedSideStatus(1, SeatedHandSide.Right);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Capture L/R baseline"))
                TryCaptureBaseline(out _);
            if (GUILayout.Button("Capture L/R pose"))
                TryCapturePose(out _);
            showBoneAxes = GUILayout.Toggle(showBoneAxes, "Bone axes", "Button", GUILayout.Width(100f));
            GUILayout.EndHorizontal();
            DrawMotionTraceControls();
            if (_motionTraceReplayActive)
            {
                GUILayout.Label("Manual sliders and wrist controls are paused during replay.", GUI.skin.box);
                GUILayout.EndArea();
                return;
            }
            _selectedSideIndex = GUILayout.Toolbar(_selectedSideIndex, new[] { "LEFT HAND", "RIGHT HAND" });
            SeatedHandSide selectedSide = _selectedSideIndex == 0 ? SeatedHandSide.Left : SeatedHandSide.Right;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Save pose"))
                SaveCurrentPose(selectedSide);
            if (GUILayout.Button("Restore pose"))
                RestoreSavedPose(selectedSide);
            if (GUILayout.Button("Reset to open"))
                ResetToOpenPose(selectedSide);
            GUILayout.EndHorizontal();
            GUILayout.Label("Joint values are normalized [0, 1]; spread channels use the profile's centered value.");
            GUILayout.Label("Per channel: draft / Host accepted / applied to rig");
            DrawSpatialWristControls(_selectedSideIndex);
            GUILayout.Label(_status, GUI.skin.box);
            if (!string.IsNullOrEmpty(_lastCapturePath))
                GUILayout.Label("Saved: " + _lastCapturePath);
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(Mathf.Max(80f, height - 340f)));
            int controlMode = GUILayout.Toolbar(_controlViewIndex,
                new[] { "JOINT CONTROL", "SYNERGY CONTROL" });
            if (controlMode != _controlViewIndex)
                SelectControlView(controlMode, _selectedSideIndex);
            if (_controlViewIndex == 0)
            {
                for (int control = 0; control < ControlChannelCount; control++)
                    DrawControlChannel(_selectedSideIndex, control);
            }
            else
            {
                DrawManualSynergyControls(_selectedSideIndex);
            }
            DrawSampleDetails(0, "LEFT");
            DrawSampleDetails(1, "RIGHT");
            GUILayout.EndScrollView();
            GUILayout.Label("Metrics describe Unity output; they are not clinical tolerances or device evidence.");
            GUILayout.EndArea();
        }

        void DrawSpatialWristControls(int sideIndex)
        {
            SeatedHandSide side = sideIndex == 0 ? SeatedHandSide.Left : SeatedHandSide.Right;
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(side + " spatial wrist pose: tracking-origin metres + XYZW quaternion.");
            GUILayout.Label("Rigid wrist pose is independent from anatomical wrist angles.");

            GUILayout.BeginHorizontal();
            GUILayout.Label("Position XYZ (m)", GUILayout.Width(112f));
            for (int component = 0; component < 3; component++)
                _wristText[sideIndex, component] =
                    GUILayout.TextField(_wristText[sideIndex, component], 12, GUILayout.Width(62f));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Rotation XYZW", GUILayout.Width(112f));
            for (int component = 3; component < 7; component++)
                _wristText[sideIndex, component] =
                    GUILayout.TextField(_wristText[sideIndex, component], 12, GUILayout.Width(62f));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Apply wrist pose"))
                TryApplyWristText(sideIndex);
            if (GUILayout.Button("Neutral wrist"))
                ResetWristToNeutral(side);
            if (GUILayout.Button("Release wrist input"))
                TryClearWristPose(side);
            GUILayout.EndHorizontal();

            string draft = _hasWristDraft[sideIndex]
                ? WristSummary(_wristPositionM[sideIndex], _wristRotation[sideIndex])
                : "released";
            GUILayout.Label("Draft: " + draft);
            if (TryGetAcceptedWristState(side, out bool acceptedHasWrist,
                    out Vector3 acceptedPosition, out Quaternion acceptedRotation, out long acceptedRevision))
                GUILayout.Label("Host accepted r" + acceptedRevision + ": " +
                    (acceptedHasWrist ? WristSummary(acceptedPosition, acceptedRotation) : "released"));
            else
                GUILayout.Label("Host accepted: --");
            if (TryGetAppliedWristPose(side, out Vector3 appliedPosition, out Quaternion appliedRotation))
                GUILayout.Label("Applied wrist root: " + WristSummary(appliedPosition, appliedRotation));
            else
                GUILayout.Label("Applied wrist root: unavailable");
            GUILayout.EndVertical();
        }

        void TryApplyWristText(int sideIndex)
        {
            var values = new float[7];
            for (int component = 0; component < values.Length; component++)
            {
                if (!float.TryParse(_wristText[sideIndex, component],
                        NumberStyles.Float, CultureInfo.InvariantCulture, out values[component]))
                {
                    Fail("Wrist pose needs seven finite numeric values (XYZ metres followed by XYZW).");
                    return;
                }
            }

            var position = new Vector3(values[0], values[1], values[2]);
            var rotation = new Quaternion(values[3], values[4], values[5], values[6]);
            TrySetWristPose(sideIndex == 0 ? SeatedHandSide.Left : SeatedHandSide.Right,
                            position, rotation);
        }

        void DrawControlChannel(int sideIndex, int controlIndex)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label((controlIndex + 1).ToString("00", CultureInfo.InvariantCulture), GUILayout.Width(24f));
            GUILayout.Label(HandJointLab.ControlLabels[controlIndex], GUILayout.Width(132f));

            float current = _controls[sideIndex][controlIndex];
            string accepted = _acceptedControls[sideIndex] != null
                ? _acceptedControls[sideIndex][controlIndex].ToString("0.00", CultureInfo.InvariantCulture)
                : "--";
            float[] appliedControls = _sides[sideIndex].Driver ? _sides[sideIndex].Driver.LastControls : null;
            string applied = appliedControls != null && appliedControls.Length == ControlChannelCount
                ? appliedControls[controlIndex].ToString("0.00", CultureInfo.InvariantCulture)
                : "--";
            GUILayout.Label("D " + current.ToString("0.00", CultureInfo.InvariantCulture), GUILayout.Width(42f));
            GUILayout.Label("A " + accepted, GUILayout.Width(40f));
            GUILayout.Label("R " + applied, GUILayout.Width(40f));
            float slider = GUILayout.HorizontalSlider(current, 0f, 1f, GUILayout.Width(168f));
            if (!Mathf.Approximately(slider, current))
                TrySetControlCore(sideIndex, controlIndex, slider, true);

            string edited = GUILayout.TextField(_controlText[sideIndex, controlIndex], 12, GUILayout.Width(64f));
            if (!string.Equals(edited, _controlText[sideIndex, controlIndex], StringComparison.Ordinal))
            {
                _controlText[sideIndex, controlIndex] = edited;
                if (float.TryParse(edited, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
                    TrySetControlCore(sideIndex, controlIndex, value, false);
            }
            GUILayout.EndHorizontal();
        }

        void DrawRoutedSideStatus(int index, SeatedHandSide side)
        {
            if (!_ready || !_host.TryGetAuthorizedInputSnapshot(side, out var snapshot) || !snapshot.Active)
            {
                GUILayout.Label(side + ": no routed input frame");
                return;
            }
            bool routed = snapshot.Epoch == snapshot.RoutedEpoch && snapshot.Revision == snapshot.RoutedRevision;
            GUILayout.Label(side + ": " + snapshot.Source + " / " + snapshot.SourceId +
                            "  epoch " + snapshot.Epoch + " revision " + snapshot.Revision +
                            "  routed=" + routed + " writes=" + snapshot.ProductionWrites +
                            "  wrist=" + snapshot.WristSource + ":" + snapshot.WristEpoch + "/" +
                            snapshot.WristRevision + "  bones=" +
                            (_sides[index].Bones != null ? _sides[index].Bones.Length : 0));
        }

        void DrawSampleDetails(int index, string label)
        {
            SideCapture sample = _sides[index].LastSample;
            if (sample == null)
                return;
            GUILayout.Label(label + " moved bones from baseline:");
            int shown = 0;
            for (int i = 0; i < sample.bones.Length && shown < maxDisplayedBones; i++)
            {
                BoneCapture bone = sample.bones[i];
                if (bone.angleFromBaselineDeg < 0.05f && bone.localPositionDelta < 0.00001f && bone.localScaleDeltaMax < 0.00001f)
                    continue;
                GUILayout.Label("  " + bone.path + "  Δrot=" + bone.angleFromBaselineDeg.ToString("0.00", CultureInfo.InvariantCulture) +
                                "°  local Δpos=" + bone.localPositionDelta.ToString("0.000000", CultureInfo.InvariantCulture) +
                                " units  Δscale=" + bone.localScaleDeltaMax.ToString("0.000000", CultureInfo.InvariantCulture));
                shown++;
            }
            if (shown == 0)
                GUILayout.Label("  No bone changes exceed display thresholds.");
            if (sample.mesh != null)
                GUILayout.Label("  Mesh ΔRMS=" + (sample.mesh.displacementRmsM * 1000f).ToString("0.000", CultureInfo.InvariantCulture) +
                                "mm  edge strain p95/max=" + sample.mesh.edgeStrainAbsP95.ToString("0.0000", CultureInfo.InvariantCulture) +
                                "/" + sample.mesh.edgeStrainAbsMax.ToString("0.0000", CultureInfo.InvariantCulture) +
                                "  open-boundary edges=" + sample.mesh.openBoundaryEdgeCount);
        }

        void OnDrawGizmos()
        {
            if (!showBoneAxes || !_ready)
                return;
            float length = Mathf.Max(0.001f, boneAxisLengthMetres);
            foreach (var side in _sides)
            {
                if (side.Bones == null) continue;
                foreach (var bone in side.Bones)
                {
                    Transform t = bone.Transform;
                    if (!t) continue;
                    Debug.DrawRay(t.position, t.right * length, Color.red);
                    Debug.DrawRay(t.position, t.up * length, Color.green);
                    Debug.DrawRay(t.position, t.forward * length, Color.blue);
                }
            }
        }

        bool TryBakeMesh(SideRig rig, out MeshSnapshot snapshot, out string error)
        {
            snapshot = null;
            error = string.Empty;
            var baked = new Mesh { name = rig.Renderer.sharedMesh.name + "_AnatomicalCapture" };
            try
            {
                // false keeps the baked vertices in renderer-local coordinates;
                // explicitly map them into a root-relative world-axis frame so
                // hand wrist translation/rotation does not masquerade as skin strain.
                rig.Renderer.BakeMesh(baked, false);
                Vector3[] localVertices = baked.vertices;
                var rootRelative = new Vector3[localVertices.Length];
                Quaternion inverseRoot = Quaternion.Inverse(rig.Driver.transform.rotation);
                Vector3 rootWorld = rig.Driver.transform.position;
                for (int i = 0; i < localVertices.Length; i++)
                {
                    Vector3 world = rig.Renderer.transform.TransformPoint(localVertices[i]);
                    rootRelative[i] = inverseRoot * (world - rootWorld);
                }

                int[] triangles = rig.Renderer.sharedMesh.triangles;
                snapshot = new MeshSnapshot
                {
                    Name = rig.Renderer.sharedMesh.name,
                    GeometrySha256 = GeometrySha256(rig.Renderer.sharedMesh),
                    Vertices = rootRelative,
                    Triangles = triangles,
                };
                return true;
            }
            catch (Exception exception)
            {
                error = "Mesh bake failed for " + rig.Driver.name + ": " + exception.Message;
                return false;
            }
            finally
            {
                if (Application.isPlaying) Destroy(baked);
                else DestroyImmediate(baked);
            }
        }

        static string GeometrySha256(Mesh mesh)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                Vector3[] vertices = mesh.vertices;
                int[] triangles = mesh.triangles;
                Matrix4x4[] bindposes = mesh.bindposes;
                BoneWeight[] weights = mesh.boneWeights;
                writer.Write(vertices.Length);
                foreach (var v in vertices) { writer.Write(v.x); writer.Write(v.y); writer.Write(v.z); }
                writer.Write(triangles.Length);
                foreach (int index in triangles) writer.Write(index);
                writer.Write(bindposes.Length);
                foreach (var bindpose in bindposes)
                    for (int row = 0; row < 4; row++)
                        for (int column = 0; column < 4; column++) writer.Write(bindpose[row, column]);
                writer.Write(weights.Length);
                foreach (var weight in weights)
                {
                    writer.Write(weight.boneIndex0); writer.Write(weight.weight0);
                    writer.Write(weight.boneIndex1); writer.Write(weight.weight1);
                    writer.Write(weight.boneIndex2); writer.Write(weight.weight2);
                    writer.Write(weight.boneIndex3); writer.Write(weight.weight3);
                }
                writer.Flush();
                using (var sha = SHA256.Create())
                    return ToHex(sha.ComputeHash(stream.ToArray()));
            }
        }

        static string FileSha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return ToHex(sha.ComputeHash(stream));
        }

        static string ToHex(byte[] bytes)
        {
            var builder = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++) builder.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            return builder.ToString();
        }

        static string BuildPath(Transform root, Transform bone)
        {
            var names = new List<string>();
            for (Transform current = bone; current != null && current != root; current = current.parent)
                names.Add(current.name);
            names.Reverse();
            return string.Join("/", names.ToArray());
        }

        static float[] Copy(float[] values) => values == null ? Array.Empty<float>() : (float[])values.Clone();
        static float[] VectorArray(Vector3 value) => new[] { value.x, value.y, value.z };
        static float[] QuaternionArray(Quaternion value) => new[] { value.x, value.y, value.z, value.w };
        static float MaxAbs(Vector3 v) => Mathf.Max(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool TryNormalizeQuaternion(Quaternion value, out Quaternion normalized)
        {
            normalized = Quaternion.identity;
            if (!IsFinite(value.x) || !IsFinite(value.y) ||
                !IsFinite(value.z) || !IsFinite(value.w))
                return false;

            float max = Mathf.Max(Mathf.Max(Mathf.Abs(value.x), Mathf.Abs(value.y)),
                                  Mathf.Max(Mathf.Abs(value.z), Mathf.Abs(value.w)));
            if (max <= 0f)
                return false;

            float x = value.x / max;
            float y = value.y / max;
            float z = value.z / max;
            float w = value.w / max;
            float magnitude = Mathf.Sqrt(x * x + y * y + z * z + w * w);
            if (!IsFinite(magnitude) || magnitude <= 1e-8f)
                return false;

            normalized = new Quaternion(x / magnitude, y / magnitude,
                                        z / magnitude, w / magnitude);
            return true;
        }

        static string BoneSummary(SideCapture capture)
        {
            int moved = 0;
            float max = 0f;
            string path = string.Empty;
            for (int i = 0; i < capture.bones.Length; i++)
            {
                var bone = capture.bones[i];
                if (bone.angleFromBaselineDeg >= 0.05f) moved++;
                if (bone.angleFromBaselineDeg > max) { max = bone.angleFromBaselineDeg; path = bone.path; }
            }
            return moved.ToString(CultureInfo.InvariantCulture) + "/" + capture.bones.Length +
                   " bones; max " + max.ToString("0.00", CultureInfo.InvariantCulture) + "° @ " + path;
        }

        static string MeshSummary(MeshCapture mesh)
        {
            if (mesh == null || !mesh.metricsValid) return "mesh metrics unavailable";
            return mesh.vertexCount.ToString(CultureInfo.InvariantCulture) + " verts; ΔRMS " +
                   (mesh.displacementRmsM * 1000f).ToString("0.000", CultureInfo.InvariantCulture) +
                   " mm; edge strain p95 " + mesh.edgeStrainAbsP95.ToString("0.0000", CultureInfo.InvariantCulture) +
                   "; boundary edges " + mesh.openBoundaryEdgeCount.ToString(CultureInfo.InvariantCulture);
        }

    }
}
